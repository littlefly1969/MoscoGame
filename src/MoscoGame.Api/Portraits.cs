using System.Security.Cryptography;
using System.Text.Json;
using MoscoGame.Core;
using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    internal sealed record PortraitUpload(string Name, string[] Aliases, bool Mask, string Scope,
        string RoomId, string Category, string Era, string Nationality, int Difficulty, string Source,
        string License, bool Active, int[][] Points, byte[] Rgb, bool Consent);
    internal sealed record PortraitStatus(bool Active);
    private sealed record PortraitInfo(string Name, string[] Aliases, string Category, string Era,
        string Nationality, int Difficulty, string Source, string License, int[][] Points);
    private sealed record Portrait(string Id, string PersonId, string Scope, string RoomId, bool Mask,
        bool Active, bool Mine, PortraitInfo Info)
    {
        public object Summary() => new { Id,PersonId,Scope,RoomId,Mask,Active,Mine,Info.Name,Info.Aliases,
            Info.Category,Info.Era,Info.Nationality,Info.Difficulty,Info.Source,Info.License,Info.Points };
        public Card AsCard() => new() { Id="face-"+PersonId, Game="morph", Prompt="Chi si nasconde dietro la maschera?",
            Answer=Info.Name, Variants=[.. Info.Aliases], Explanation=string.Join(" · ",
                new[]{Info.Source,Info.License}.Where(s=>s.Length>0)) };
    }

    private static void MapPortraits(WebApplication app)
    {
        app.MapGet("/api/portraits", async (string? roomId, HttpContext ctx, Identity auth, Rooms rooms) =>
            await rooms.ListPortraits(await auth.Authenticate(ctx),roomId ?? ""));
        app.MapPost("/api/portraits", async (PortraitUpload input, HttpContext ctx, Identity auth, Rooms rooms) =>
            await rooms.AddPortrait(await auth.Authenticate(ctx),input));
        app.MapPost("/api/portraits/{id}/status", async (string id, PortraitStatus input, HttpContext ctx,
            Identity auth, Rooms rooms) => await rooms.ChangePortrait(await auth.Authenticate(ctx),id,input));
        app.MapDelete("/api/portraits/{id}", async (string id, HttpContext ctx, Identity auth, Rooms rooms) =>
            await rooms.ChangePortrait(await auth.Authenticate(ctx),id,null));
    }

    private static async Task<List<Portrait>> VisiblePortraits(NpgsqlConnection db,Actor actor,string room)
    {
        if (actor.Role!="user") throw Fault.Denied();
        if (room!="") await Identity.RequireOwner(db,room,actor);
        return await db.Rows("""
            SELECT id,person_id,scope,coalesce(room_id,''),mask,active,owner_id=$1,metadata::text
            FROM portraits WHERE (scope='global' AND active)
                OR (owner_id=$1 AND (room_id IS NULL OR room_id=$2))
            ORDER BY metadata->>'name',id
            """, r=>new Portrait(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),
            r.GetBoolean(4),r.GetBoolean(5),r.GetBoolean(6),
            JsonSerializer.Deserialize<PortraitInfo>(r.GetString(7),Db.Json)!),actor.Id,room);
    }

    private async Task<object> ListPortraits(Actor actor,string room)
    {
        await using var db=await pool.OpenConnectionAsync();
        return new { canPublish=actor.CanInvite,items=(await VisiblePortraits(db,actor,room)).Select(p=>p.Summary()) };
    }

    private static bool ValidPoints(int[][]? pts) => pts is { Length:5 } &&
        pts.All(p=>p is {Length:2} && p.All(n=>n is >=0 and <480)) &&
        pts[1][0]-pts[0][0]>=30 && Math.Max(pts[0][1],pts[1][1])<pts[2][1] &&
        pts[2][1]<pts[3][1] && pts[3][1]<pts[4][1];

    private async Task<object> AddPortrait(Actor actor,PortraitUpload input)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        var result=await InsertPortrait(db,actor,input);
        await tx.CommitAsync();
        return new {result.Id};
    }

    private static async Task<(string Id,string Person)> InsertPortrait(NpgsqlConnection db,Actor actor,PortraitUpload input)
    {
        if (actor.Role!="user" || (input.Scope=="global" && !actor.CanInvite)) throw Fault.Denied();
        static bool Label(string? s,int max=80) => s!=null && s.Length<=max && !s.Any(char.IsControl);
        if (!input.Consent || input.Rgb is not {Length:480*480*3} || !ValidPoints(input.Points))
            throw Fault.Invalid("Controlla autorizzazione, immagine e posizione di occhi, naso, bocca e mento.");
        if (input.Scope is not ("private" or "global" or "room") || !Label(input.RoomId) ||
            (input.Scope=="room")!=(input.RoomId!="") || !Label(input.Name) || !input.Name.Any(char.IsLetterOrDigit) ||
            input.Aliases is not {Length: <=8} || input.Aliases.Any(s=>!Label(s) || !s.Any(char.IsLetterOrDigit)) ||
            !Label(input.Category) || !Label(input.Era) || !Label(input.Nationality) ||
            input.Difficulty is <1 or >5 || !Label(input.Source,300) || !Label(input.License,300) ||
            (input.Scope=="global" && (string.IsNullOrWhiteSpace(input.Source) || string.IsNullOrWhiteSpace(input.License))))
            throw Fault.Invalid("Dati dell’immagine non validi. Per il catalogo globale indica fonte e licenza.");
        var name=string.Join(' ',input.Name.Normalize().Split(' ',StringSplitOptions.RemoveEmptyEntries));
        var metadata=new PortraitInfo(name,input.Aliases.Select(a=>a.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            input.Category.Trim(),input.Era.Trim(),input.Nationality.Trim(),input.Difficulty,
            input.Source.Trim(),input.License.Trim(),input.Points);
        var fingerprint=Convert.ToHexString(SHA256.HashData(input.Rgb));
        var person=Identity.Hash($"{actor.Id}:{input.Scope}:{input.RoomId}:{input.Mask}:{name.ToUpperInvariant()}");
        var id=Identity.Id();
        await db.Exec("SELECT id FROM accounts WHERE id=$1 FOR UPDATE",actor.Id);
        if (input.Scope=="room") await Identity.RequireOwner(db,input.RoomId,actor);
        if (await db.Exec("""
            INSERT INTO portraits(id,owner_id,scope,room_id,person_id,mask,active,metadata,fingerprint,pixels)
            SELECT $1,$2,$3,NULLIF($4,''),$5,$6,$7,$8::jsonb,$9,$10
            WHERE (SELECT count(*) FROM portraits WHERE owner_id=$2)<3000
            ON CONFLICT DO NOTHING
            """,id,actor.Id,input.Scope,input.RoomId,person,input.Mask,input.Active,
            JsonSerializer.Serialize(metadata,Db.Json),fingerprint,input.Rgb)!=1)
            throw new Fault(409,"Foto già presente in questo archivio o limite di 3000 immagini raggiunto.");
        return (id,person);
    }

    private async Task<object> ChangePortrait(Actor actor,string id,PortraitStatus? status)
    {
        await using var db=await pool.OpenConnectionAsync();
        if (status==null)
        {
            if (await db.Exec("DELETE FROM portraits WHERE id=$1 AND owner_id=$2",id,actor.Id)!=1)
                throw Fault.Denied();
            return new {deleted=true};
        }
        if (await db.Exec("""
            UPDATE portraits SET active=$3 WHERE id=$1 AND owner_id=$2 AND (scope<>'global' OR $4)
            """,id,actor.Id,status.Active,actor.CanInvite)!=1) throw Fault.Denied();
        return new {status.Active};
    }
}
