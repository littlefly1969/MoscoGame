using MoscoGame.Core;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private static async Task<List<Card>> ImportedMorphs(NpgsqlConnection db,Match m)
    {
        var rows=await db.Rows("""
            SELECT id,data->>'answer' FROM cards WHERE owner_id=$1 AND data->>'game'='morph'
            """, r=>new Card { Id=r.GetString(0), Game="morph", Answer=r.GetString(1) },m.OwnerId);
        return rows.Where(card=>Engine.CardAvailable(m,card)).DistinctBy(Engine.CardKey).ToList();
    }

    private static RequestInfo PortraitRequest(BoardState board) =>
        new("",null,false,null,null,null,Portraits:true,MaskId:board.MaskId,
            PortraitScope:board.PortraitScope,Category:board.Category);

    private static async Task ConfigureMorph(NpgsqlConnection db,Match m,RequestInfo input,PartyProfile profile,int turns)
    {
        var board=m.Board!;
        board.MorphImports=input.MorphImports;
        int available;
        if(board.MorphImports)
            available=(await ImportedMorphs(db,m)).Count;
        else
        {
            board.MaskId=input.MaskId;
            board.PortraitScope=input.Portraits ? input.PortraitScope : "mine";
            board.Category=input.Category;
            var cast=await Shortlist(db,new Actor(m.OwnerId,"","user",""),m,
                new Move {Game="morph",Seconds=30},PortraitRequest(board),profile,turns);
            board.MaskId=cast.Mask.Id;
            available=cast.Options.Count;
        }
        if(available<turns) throw Fault.Invalid(
            $"Morphing richiede {turns} carte diverse. Ne hai {available} disponibili. Aggiungi carte o riduci i turni.");
    }

    private async Task PrefetchMorph(NpgsqlConnection db,Match m,PartyProfile profile,string ticket,CancellationToken ct)
    {
        // Never consult the shared starter deck or the general AI generation setting.
        var board=m.Board!;
        if(board.MorphImports)
        {
            // Keep only the identity and key in the job. ActivateMorph loads frames under lock.
            var card=(await ImportedMorphs(db,m)).OrderBy(_=>Random.Shared.Next()).FirstOrDefault() ?? throw Fault.Invalid("Sequenze esaurite.");
            var prepared=new Preparation(new(profile,new("archive","Sequenza PNG importata.","",false),[]),card);
            await db.Exec("UPDATE board_jobs SET payload=$3::jsonb WHERE room_id=$1 AND ticket=$2",
                m.Id,ticket,JsonSerializer.Serialize(prepared,Db.Json));
            return;
        }

        var owner=new Actor(m.OwnerId,"","user","");
        var request=PortraitRequest(board);
        var cast=await Shortlist(db,owner,m,new Move {Game="morph",Seconds=30},request,profile);
        var (result,sequence)=await PreparePortrait(owner,cast,request,profile,"",30,ct);
        using(sequence)
        {
            var payload=result with {MaskId=sequence.MaskId,PhotoId=sequence.PhotoId};
            await db.Exec("""
                UPDATE board_jobs SET payload=$3::jsonb,morph_frames=$4 WHERE room_id=$1 AND ticket=$2
                """,m.Id,ticket,JsonSerializer.Serialize(payload,Db.Json),sequence.Frames);
        }
    }

    private static async Task<Card> ActivateMorph(NpgsqlConnection db,Match m,Preparation prepared)
    {
        if(prepared.Card is not {Game:"morph"} card || !Engine.CardAvailable(m,card)) throw Fault.Stale();
        if(m.Board!.MorphImports)
        {
            var raw=await db.Scalar("""
                SELECT data::text FROM cards WHERE owner_id=$1 AND id=$2 AND data->>'game'='morph' FOR SHARE
                """,m.OwnerId,card.Id) ?? throw Fault.Stale();
            var current=JsonSerializer.Deserialize<Card>(raw,Db.Json)!;
            if(current.Id!=card.Id || Engine.CardKey(current)!=Engine.CardKey(card)) throw Fault.Stale();
            return current;
        }
        // A mask or portrait may have been withdrawn while the teams were getting ready.
        var locked=await db.Rows("""
            SELECT id FROM portraits WHERE active AND (owner_id=$1 OR scope='global')
                AND (room_id IS NULL OR room_id=$2) AND ((id=$3 AND mask) OR (id=$4 AND NOT mask))
            ORDER BY id FOR SHARE
            """,r=>r.GetString(0),m.OwnerId,m.Id,prepared.MaskId,prepared.PhotoId);
        if(locked.Count!=2) throw Fault.Stale();
        var count=await db.Exec("""
            INSERT INTO portrait_frames(room_id,frame_key,pixels)
            SELECT room_id,f.key,f.pixels FROM board_jobs
            CROSS JOIN LATERAL unnest($2::text[],morph_frames) AS f(key,pixels)
            WHERE room_id=$1 AND slot=$3 AND cardinality(morph_frames)=cardinality($2::text[])
            """,m.Id,card.Frames.ToArray(),m.Turn);
        if(count!=card.Frames.Count) throw Fault.Stale();
        return card;
    }
}
