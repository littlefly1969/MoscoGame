using MoscoGame.Core;
using Npgsql;
using NpgsqlTypes;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    // One prepared round per active room, never a queue of speculative renders.
    private static readonly SemaphoreSlim RenderSlots = new(2,2);
    private sealed record Cast(List<Portrait> Options);

    // The preview and the game share a procedural starting frame. Only an
    // active photograph from the selected archive can be the answer.
    private static readonly Lazy<(byte[] Rgb,int[][] Points)> NeutralMask = new(()=>
        {
            var source=new byte[480*480*3];
            int[][] points=[[157,177],[323,177],[240,253],[240,317],[240,404]];
            for (int y=0;y<480;y++) for (int x=0;x<480;x++)
            {
                var i=3*(y*480+x);
                var face=Math.Pow((x-240)/163d,2)+Math.Pow((y-230)/180d,2)<1;
                var feature=points.Take(4).Any(p=>Math.Pow((x-p[0])/(p[1]==317?48d:17d),2)+Math.Pow((y-p[1])/13d,2)<1);
                source[i]=(byte)(feature?255:face?114:29);
                source[i+1]=(byte)(feature?230:face?81:20);
                source[i+2]=(byte)(feature?108:face?199:46);
            }
            return (source,points);
        });

    private sealed record Sequence(string PhotoId,byte[][] Frames) : IDisposable
    {
        public void Dispose() => RenderSlots.Release();
    }

    private static async Task<Cast> Shortlist(NpgsqlConnection db,Actor actor,Match m,Move move,
        RequestInfo input,PartyProfile profile,int limit=40)
    {
        if (move.Game!="morph" || move.Seconds is <4 or >60 || !string.IsNullOrEmpty(input.CardId) ||
            input.PortraitScope is not ("mine" or "all" or "private" or "global") ||
            input.Category is not {Length: <=80})
            throw Fault.Invalid("Controlla durata, archivio e categoria della prova.");
        var names=m.Board!=null ? Names(m.Board,"morph") : Selection(input,"morph").Decks??[];
        var photos=await VisiblePortraits(db,actor,m.Id);
        var difficulty=m.Board!=null ? Selection(m.Board,"morph").Difficulty
            : SourceDifficulty.Archive(Selection(input,"morph").Difficulty,profile.Difficulty);
        var options=photos.Where(p=>(names.Length==0 || names.Contains(p.Deck)) &&
                (input.PortraitScope=="all" || input.PortraitScope=="mine" && p.Mine || p.Scope==input.PortraitScope) &&
                (input.Category=="" || p.Info.Category==input.Category) &&
                Engine.CardAvailable(m,p.AsCard()))
            .OrderBy(_=>Random.Shared.Next())
            .OrderBy(p=>SourceDifficulty.Distance((p.Info.Difficulty+1)/2,difficulty))
            .ThenByDescending(p=>new[]{p.Info.Category,p.Info.Era,p.Info.Nationality}
                .Any(s=>s.Length>0 && (profile.Topic+" "+profile.Audience).Contains(s,StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(p=>Engine.CardKey(p.AsCard()))
            .Take(limit).ToList();
        if (options.Count==0)
            throw Fault.Invalid("Nessun volto inedito nei mazzi e filtri scelti. Approva un personaggio con foto o riattivalo in Personaggi.");
        return new(options);
    }

    private async Task<(Preparation Prepared,Sequence Sequence)> PreparePortrait(Cast cast,
        PartyProfile profile,int count,CancellationToken ct)
    {
        var selected=cast.Options[0];
        Source source=new("archive","Foto di un personaggio approvato.","",false);
        if (!await RenderSlots.WaitAsync(TimeSpan.FromSeconds(4),ct))
            throw new Fault(429,"Il server sta preparando altre prove. Riprova tra pochi secondi.");
        try
        {
            byte[] pixels;
            await using(var db=await pool.OpenConnectionAsync(ct))
            {
                pixels=(await db.Rows("""
                    SELECT f.pixels,f.compressed FROM portraits f JOIN portrait_catalog p ON p.id=f.id
                    WHERE p.id=$1 AND p.person_id=$2 AND p.active
                    """,r=>UnpackPortrait(r.GetFieldValue<byte[]>(0),r.GetBoolean(1)),
                    selected.Id,selected.PersonId)).SingleOrDefault()??throw Fault.Stale();
            }
            var (start,points)=NeutralMask.Value;
            var frames=await PortraitRenderer.RenderAsync(start,points,pixels,selected.Info.Points,count,logger,ct);
            var card=selected.AsCard();
            card.Explanation=string.Join(" · ",new[]{card.Explanation,"Elaborazione Morphing"}.Where(s=>s.Length>0));
            card.Frames=frames.Select(_=>"portrait:"+Identity.Id()).ToList();
            return (new(new(profile,source,[]),card),new(selected.Id,frames));
        }
        catch
        {
            RenderSlots.Release();
            throw;
        }
    }

    private static async Task LockAndCountPortrait(NpgsqlConnection db,string room,string photoId,string[] names)
    {
        // Lock in editor order. Recheck the exact approval and deck after rendering
        // or a board countdown, before publishing any frame.
        var person=await db.Scalar("""
            SELECT person_id FROM people WHERE portrait_id=$2
                AND (owner_id=(SELECT owner_id FROM rooms WHERE id=$1) OR scope='global')
                AND (cardinality($3::text[])=0 OR coalesce(nullif(deck,''),'Personaggi approvati')=ANY($3))
            FOR UPDATE
            """,room,photoId,names)??throw Fault.Stale();
        if(await db.Exec("""
            UPDATE portraits SET plays=plays+1 WHERE id=$1 AND person_id=$2 AND active
                AND EXISTS(SELECT 1 FROM portrait_catalog WHERE id=$1 AND active)
            """,photoId,person)!=1) throw Fault.Stale();
    }

    private static async Task StoreSequence(NpgsqlConnection db,string room,Sequence sequence,Card card,string[] names,CancellationToken ct)
    {
        await LockAndCountPortrait(db,room,sequence.PhotoId,names);
        await using var writer=await db.BeginBinaryImportAsync(
            "COPY portrait_frames(room_id,frame_key,pixels) FROM STDIN (FORMAT BINARY)",ct);
        for (var i=0;i<sequence.Frames.Length;i++)
        {
            await writer.StartRowAsync(ct);
            await writer.WriteAsync(room,NpgsqlDbType.Text,ct);
            await writer.WriteAsync(card.Frames[i],NpgsqlDbType.Text,ct);
            await writer.WriteAsync(sequence.Frames[i],NpgsqlDbType.Bytea,ct);
        }
        await writer.CompleteAsync(ct);
    }

    private static async Task ResolveFrame(NpgsqlConnection db,string room,CardView? visible)
    {
        if (visible==null || !visible.Frame.StartsWith("portrait:",StringComparison.Ordinal)) return;
        // The key comes from the visibility projection. Clients cannot request a frame by number.
        var png=(await db.Rows("SELECT pixels FROM portrait_frames WHERE room_id=$1 AND frame_key=$2",
            r=>r.GetFieldValue<byte[]>(0),room,visible.Frame)).SingleOrDefault();
        visible.Frame=png==null ? "" : "data:image/png;base64,"+Convert.ToBase64String(png);
    }
}
