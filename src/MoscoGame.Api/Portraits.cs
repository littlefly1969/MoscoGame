using System.Security.Cryptography;
using System.IO.Compression;
using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    internal sealed record PortraitUpload(int[][] Points,byte[] Rgb,string Source,string License,bool Consent,int Revision=0);
    internal sealed record PortraitStatus(bool Active);
    private sealed record PortraitInfo(string Name,string[] Aliases,string Category,string Era,
        string Nationality,int Difficulty,string Source,string License,int[][] Points);
    private sealed record Portrait(string Id,string PersonId,string Scope,bool Mine,PortraitInfo Info,string Deck)
    {
        public object Summary(Match? match)
        {
            var card=AsCard();
            return new {Scope,Mine,Deck,Info.Category,Info.Difficulty,
                personKey=Identity.Hash(Engine.CardKey(card)),available=match==null || Engine.CardAvailable(match,card)};
        }
        public Card AsCard() => new() { Id="face-"+PersonId, Game="morph", Prompt="Chi si nasconde dietro la maschera?",
            Answer=Info.Name, Variants=[.. Info.Aliases], Explanation=string.Join(" · ",
                new[]{Info.Source,Info.License}.Where(s=>s.Length>0)) };
    }

    private static void MapPortraits(WebApplication app)
    {
        // Only the blind game selector remains here. The person editor owns photos.
        app.MapGet("/api/portraits",async(string? roomId,HttpContext ctx,Identity auth,Rooms rooms)=>
            await rooms.ListPortraits(await auth.Authenticate(ctx),roomId??""));
    }

    private static async Task<List<Portrait>> VisiblePortraits(NpgsqlConnection db,Actor actor,string room)
    {
        if (actor.Role!="user") throw Fault.Denied();
        if (room!="") await Identity.RequireOwner(db,room,actor);
        return await db.Rows("""
            SELECT id,person_id,scope,owner_id=$1,metadata::text,deck
            FROM portrait_catalog WHERE active AND (scope='global' OR owner_id=$1)
            ORDER BY id
            """,r=>new Portrait(r.GetString(0),r.GetString(1),r.GetString(2),r.GetBoolean(3),
            Decode<PortraitInfo>(r.GetString(4)),r.GetString(5)),actor.Id);
    }

    private int PortraitOwnerMax => Math.Clamp(config.GetValue("MOSCO_PORTRAIT_MAX_OWNER",300),1,3000);
    private int PortraitTotalMax => Math.Clamp(config.GetValue("MOSCO_PORTRAIT_MAX_TOTAL",3000),1,30000);
    private long PortraitOwnerBytes => (long)Math.Clamp(config.GetValue("MOSCO_PORTRAIT_OWNER_MIB",128),1,2048)*1024*1024;
    private long PortraitTotalBytes => (long)Math.Clamp(config.GetValue("MOSCO_PORTRAIT_TOTAL_MIB",1024),1,16384)*1024*1024;

    private static (byte[] Bytes,bool Compressed) PackPortrait(byte[] rgb)
    {
        using var buffer=new MemoryStream();
        using (var zip=new ZLibStream(buffer,CompressionLevel.Fastest,true)) zip.Write(rgb);
        return buffer.Length<rgb.Length ? (buffer.ToArray(),true) : (rgb,false);
    }

    private static byte[] UnpackPortrait(byte[] bytes,bool compressed)
    {
        if (!compressed) return bytes;
        using var input=new MemoryStream(bytes,false);
        return UnpackPortrait(input);
    }

    private static byte[] UnpackPortrait(Stream input)
    {
        using var zip=new ZLibStream(input,CompressionMode.Decompress);
        var rgb=new byte[480*480*3];
        zip.ReadExactly(rgb);
        if (zip.ReadByte()!=-1) throw new InvalidDataException("Ritratto non valido.");
        return rgb;
    }

    private async Task<object> ListPortraits(Actor actor,string room)
    {
        await using var db=await pool.OpenConnectionAsync();
        var photos=await VisiblePortraits(db,actor,room);
        var match=room==""?null:await Load(db,room,false);
        return new {items=photos.Select(p=>p.Summary(match))};
    }

    private static bool ValidPoints(int[][]? pts) => pts is { Length:5 } &&
        pts.All(p=>p is {Length:2} && p.All(n=>n is >=0 and <480)) &&
        pts[1][0]-pts[0][0]>=30 && Math.Max(pts[0][1],pts[1][1])<pts[2][1] &&
        pts[2][1]<pts[3][1] && pts[3][1]<pts[4][1];

    // Called only during approval or an explicit replacement in the same transaction.
    private async Task<string> SavePersonPhoto(NpgsqlConnection db,Actor actor,string person,string scope,
        PersonSheet sheet,PortraitUpload input,string previous="")
    {
        if(actor.Role!="user" || scope is not ("private" or "global") || (scope=="global" && !actor.CanInvite))
            throw Fault.Denied();
        static bool Label(string? s)=>s is {Length: <=300} && !s.Any(char.IsControl);
        if(!input.Consent || input.Rgb is not {Length:480*480*3} || !ValidPoints(input.Points))
            throw Fault.Invalid("Controlla autorizzazione, immagine e posizione di occhi, naso, bocca e mento.");
        if(!Label(input.Source) || !Label(input.License) ||
            scope=="global" && (string.IsNullOrWhiteSpace(input.Source) || string.IsNullOrWhiteSpace(input.License)))
            throw Fault.Invalid("Dati dell’immagine non validi. Per il catalogo globale indica fonte e licenza.");
        var metadata=new PortraitInfo(sheet.Name,sheet.Aliases,sheet.Category,sheet.Era,sheet.Nationality,
            sheet.Difficulty,input.Source.Trim(),input.License.Trim(),input.Points);
        var fingerprint=Convert.ToHexString(SHA256.HashData(input.Rgb));
        var packed=PackPortrait(input.Rgb);
        var id=Identity.Id();
        await db.Exec("SELECT pg_advisory_xact_lock(46732494)");
        // Exclude the replaced image. A full catalogue can still correct a photo.
        var usage=(await db.Rows("""
            SELECT count(*) FILTER(WHERE owner_id=$1),count(*),
                coalesce(sum(octet_length(pixels)) FILTER(WHERE owner_id=$1),0),
                coalesce(sum(octet_length(pixels)),0) FROM portraits WHERE id<>$2
            """,r=>(Own:r.GetInt64(0),Total:r.GetInt64(1),OwnBytes:r.GetInt64(2),TotalBytes:r.GetInt64(3)),
            actor.Id,previous)).Single();
        if(usage.Own>=PortraitOwnerMax || usage.Total>=PortraitTotalMax ||
            usage.OwnBytes+packed.Bytes.Length>PortraitOwnerBytes || usage.TotalBytes+packed.Bytes.Length>PortraitTotalBytes)
            throw new Fault(429,"Quota foto raggiunta. Contatta il gestore.");
        try
        {
            if(previous=="")
                await db.Exec("""
                    INSERT INTO portraits(id,owner_id,scope,person_id,mask,active,metadata,fingerprint,pixels,compressed)
                    VALUES($1,$2,$3,$4,false,true,$5::jsonb,$6,$7,$8)
                    """,id,actor.Id,scope,person,Encode(metadata),fingerprint,packed.Bytes,packed.Compressed);
            else if(await db.Exec("""
                UPDATE portraits SET id=$1,active=true,metadata=$5::jsonb,fingerprint=$6,pixels=$7,compressed=$8
                WHERE owner_id=$2 AND scope=$3 AND person_id=$4 AND id=$9 AND NOT mask AND room_id IS NULL
                """,id,actor.Id,scope,person,Encode(metadata),fingerprint,packed.Bytes,packed.Compressed,previous)!=1)
                throw Changed();
        }
        catch(PostgresException e) when(e.SqlState==PostgresErrorCodes.UniqueViolation)
        { throw new Fault(409,"Foto già presente. Scegli un’altra fotografia."); }
        return id;
    }
}
