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
            SELECT category,audience,difficulty,scope,count(*)::int,coalesce(nullif(deck,''),'Disegni') FROM sketches
            WHERE state='approved' AND (owner_id=$1 OR scope='global')
            GROUP BY category,audience,difficulty,scope,coalesce(nullif(deck,''),'Disegni') ORDER BY category,audience,difficulty
            """,r=>new {category=r.GetString(0),audience=r.GetString(1),difficulty=r.GetInt32(2),
                scope=r.GetString(3),count=r.GetInt32(4),deck=r.GetString(5)},actor.Id);
    }

    private static async Task<Card> PickSketch(NpgsqlConnection db,Match m,SketchFilter? filter,int needed=1,string[]? names=null,int? preference=null)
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
            AND ($3='' OR category=$3) AND ($5='' OR audience=$5)
            AND (cardinality($6::text[])=0 OR coalesce(nullif(deck,''),'Disegni')=ANY($6))
            ORDER BY CASE $4 WHEN 0 THEN 0 WHEN 4 THEN greatest(0,difficulty-2) WHEN 5 THEN greatest(0,2-difficulty) ELSE abs(difficulty-$4) END,random()
            """,r=>(Card:new Card {Game="sketch",Id=r.GetString(0),Answer=r.GetString(1)},Revision:r.GetInt32(2)),
            m.OwnerId,f.Scope,f.Category,preference ?? (m.Board==null ? f.Difficulty : Selection(m.Board,"sketch").Difficulty),f.Audience,names??Names(m.Board,"sketch"));
        var available=candidates.Where(x=>Engine.CardAvailable(m,x.Card)).DistinctBy(x=>Engine.CardKey(x.Card)).ToList();
        if(available.Count<needed)
            throw Fault.Invalid($"Disegni approvati e non usati disponibili: {available.Count}. Richiesti: {needed}. Approva altre carte o amplia i filtri.");
        var selected=available[0];
        var text=await db.Scalar("""
            SELECT card::text FROM sketches WHERE id=$1 AND revision=$2 AND state='approved'
            AND (owner_id=$3 OR scope='global') AND (cardinality($4::text[])=0 OR coalesce(nullif(deck,''),'Disegni')=ANY($4)) FOR UPDATE
            """,selected.Card.Id,selected.Revision,m.OwnerId,names??Names(m.Board,"sketch")) ?? throw Fault.Stale();
        var card=Decode<Card>(text);
        card.Explanation=""; // Editorial feedback belongs only in the archive.
        return card;
    }
}
