using MoscoGame.Core;
using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private static Source SketchSource()=>new("archive","Disegno approvato in archivio.","",false);

    private async Task<object> SketchFilters(Actor actor)
    {
        await using var db=await pool.OpenConnectionAsync();
        return await db.Rows("""
            SELECT category,audience,difficulty,scope,count(*)::int FROM sketches
            WHERE state='approved' AND (owner_id=$1 OR scope='global')
            GROUP BY category,audience,difficulty,scope ORDER BY category,audience,difficulty
            """,r=>new {category=r.GetString(0),audience=r.GetString(1),difficulty=r.GetInt32(2),
                scope=r.GetString(3),count=r.GetInt32(4)},actor.Id);
    }

    private static async Task<Card> PickSketch(NpgsqlConnection db,Match m,SketchFilter? filter,int needed=1)
    {
        var f=filter ?? new();
        if(f.Scope is not ("all" or "private" or "global") || f.Difficulty is <0 or >3 ||
            f.Category is not {Length:<=80} || f.Audience is not {Length:<=80})
            throw Fault.Invalid("Controlla i filtri dell’archivio disegni.");
        // Inspect only identifiers and solutions when counting. Recheck the
        // selected record under a shared lock at launch, after readiness votes.
        var candidates=await db.Rows("""
            SELECT id,card->>'answer',revision FROM sketches WHERE state='approved'
            AND (owner_id=$1 OR scope='global') AND ($2='all' OR scope=$2)
            AND ($3='' OR category=$3) AND ($4=0 OR difficulty=$4) AND ($5='' OR audience=$5)
            ORDER BY random()
            """,r=>(Card:new Card {Game="sketch",Id=r.GetString(0),Answer=r.GetString(1)},Revision:r.GetInt32(2)),
            m.OwnerId,f.Scope,f.Category,f.Difficulty,f.Audience);
        var available=candidates.Where(x=>Engine.CardAvailable(m,x.Card)).DistinctBy(x=>Engine.CardKey(x.Card)).ToList();
        if(available.Count<needed)
            throw Fault.Invalid($"Disegni approvati e non usati disponibili: {available.Count}. Richiesti: {needed}. Approva altre carte o amplia i filtri.");
        var selected=available[0];
        var text=await db.Scalar("""
            SELECT card::text FROM sketches WHERE id=$1 AND revision=$2 AND state='approved'
            AND (owner_id=$3 OR scope='global') FOR SHARE
            """,selected.Card.Id,selected.Revision,m.OwnerId) ?? throw Fault.Stale();
        var card=Decode<Card>(text);
        card.Explanation=""; // Editorial feedback belongs only in the archive.
        return card;
    }
}
