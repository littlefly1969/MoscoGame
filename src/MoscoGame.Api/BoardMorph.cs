using MoscoGame.Core;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private static RequestInfo PortraitRequest(BoardState board) =>
        new("",null,false,null,null,null,PortraitScope:board.PortraitScope,Category:board.Category);

    private static async Task ConfigureMorph(NpgsqlConnection db,Match m,RequestInfo input,PartyProfile profile,int turns)
    {
        var board=m.Board!;
        board.PortraitScope=input.PortraitScope;
        board.Category=input.Category;
        var cast=await Shortlist(db,new Actor(m.OwnerId,"","user",""),m,
            new Move {Game="morph",Seconds=m.Trials.GetValueOrDefault("morph")?.Seconds ?? 30},PortraitRequest(board),profile,turns);
        if(cast.Options.Count<turns) throw Fault.Invalid(
            $"Per il Morphing servono {turns} personaggi diversi con foto. Ne hai {cast.Options.Count} disponibili. Approva altri personaggi o riduci i turni.");
    }

    private async Task PrefetchMorph(NpgsqlConnection db,Match m,PartyProfile profile,string ticket,CancellationToken ct)
    {
        var board=m.Board!;
        var owner=new Actor(m.OwnerId,"","user","");
        var request=PortraitRequest(board);
        var cast=await Shortlist(db,owner,m,new Move {Game="morph",Seconds=m.Trials.GetValueOrDefault("morph")?.Seconds ?? 30},request,profile);
        var (result,sequence)=await PreparePortrait(cast,profile,m.Trials.GetValueOrDefault("morph")?.Seconds ?? 30,ct);
        using(sequence)
        {
            var payload=result with {PhotoId=sequence.PhotoId};
            await db.Exec("""
                UPDATE board_jobs SET payload=$3::jsonb,morph_frames=$4 WHERE room_id=$1 AND ticket=$2
                """,m.Id,ticket,JsonSerializer.Serialize(payload,Db.Json),sequence.Frames);
        }
    }

    private static async Task<Card> ActivateMorph(NpgsqlConnection db,Match m,Preparation prepared)
    {
        if(prepared.Card is not {Game:"morph"} card || !Engine.CardAvailable(m,card)) throw Fault.Stale();
        await LockAndCountPortrait(db,m.Id,prepared.PhotoId,Names(m.Board,"morph"));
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
