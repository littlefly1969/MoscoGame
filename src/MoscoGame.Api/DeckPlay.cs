using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private static Source ArchiveSource()=>new("archive","Carta estratta dal mazzo selezionato.","",false);

    // One pool for both capacity checks and play. Never silently broaden the selection.
    private static async Task<Card?> DrawCard(NpgsqlConnection db,Match m,string game,PartyProfile profile,
        string[] decks,int needed=1,bool peopleOnly=false,int? preference=null,string? category=null)
    {
        if(!PlanCards.IsTextGame(game)) return null;
        var keys=new HashSet<string>();
        Card? selected=null;
        await foreach(var entry in Candidates(db,m.OwnerId,game,decks,peopleOnly,preference ?? (m.Board==null ? profile.Difficulty : Selection(m.Board,game).Difficulty),
            category ?? (m.Board==null ? "" : Selection(m.Board,game).Category)))
        {
            Card card;
            if(entry.Origin=="people")
            {
                var sheet=Decode<PersonSheet>(entry.Json);
                try
                {
                    sheet.Validate();
                    card=CardService.ParseImport(Encode(new Card {
                        Game="person",Prompt=PartyGameRules.PersonPrompt,Answer=sheet.Name,
                        Items=[..sheet.Clues],Variants=[..sheet.Aliases],Explanation=sheet.Biography
                    }));
                }
                catch(InvalidOperationException) { continue; }
                card.Id="person-"+entry.Id;
            }
            else
            {
                card=Decode<Card>(entry.Json);
                card.Id=entry.Origin=="import" ? entry.Id : (game=="words"?"word-":"prep-")+entry.Id;
            }
            if(card.Game!=game || !Engine.CardAvailable(m,card)) continue;
            if(selected==null)
            {
                // A concurrent edit may have been committed during the scan. Validate the selected
                // record under a lock, and check its deck and approval again at actual launch.
                var sql=entry.Origin switch {
                    "import"=>"SELECT id FROM cards WHERE id=$1 AND revision=$2 AND active FOR UPDATE",
                    "people"=>"SELECT person_id FROM people WHERE person_id=$1 AND sheet=$2::jsonb FOR UPDATE",
                    _=>"SELECT id FROM prepared_cards WHERE id=$1 AND revision=$2 AND state='approved' FOR UPDATE"
                };
                if(await db.Scalar(sql,entry.Id,entry.Origin=="people"?(object)entry.Json:entry.Revision)==null ||
                    await db.Scalar("""
                        SELECT id FROM deck_entries WHERE origin=$1 AND id=$2 AND state='approved' AND game=$5
                        AND (cardinality($3::text[])=0 OR deck=ANY($3)) AND (owner_id=$4 OR scope='global')
                        """,entry.Origin,entry.Id,decks,m.OwnerId,game)==null) continue;
                selected=card;
            }
            if(keys.Add(Engine.CardKey(card)) && keys.Count>=needed) return selected;
        }
        return null;
    }

    // One stable shuffle per draw. Load only a bounded page of bodies at a
    // time and recheck scope, deck and revision before using each page.
    private static async IAsyncEnumerable<(string Origin,string Id,string Json,int Revision)> Candidates(
        NpgsqlConnection db,string owner,string game,string[] decks,bool peopleOnly,int difficulty,string category)
    {
        var order=await db.Rows("""
            SELECT origin,id,revision FROM deck_entries
            WHERE (owner_id=$1 OR scope='global') AND game=$2 AND state='approved'
              AND (cardinality($3::text[])=0 OR deck=ANY($3))
              AND ($6='' OR category=$6) AND origin IN ('import','people','prepared') AND (NOT $4 OR origin='people')
            ORDER BY CASE WHEN $5=0 THEN 0 WHEN difficulty=0 THEN 4 ELSE
                greatest(0,(CASE WHEN origin='people' THEN (difficulty+1)/2 ELSE difficulty END)
                    -(CASE $5 WHEN 4 THEN 2 WHEN 5 THEN 3 ELSE $5 END),
                    (CASE $5 WHEN 4 THEN 1 WHEN 5 THEN 2 ELSE $5 END)
                    -(CASE WHEN origin='people' THEN (difficulty+1)/2 ELSE difficulty END)) END,random()
            """,r=>(Origin:r.GetString(0),Id:r.GetString(1),Revision:r.GetInt32(2)),
            owner,game,decks,peopleOnly,difficulty,category);
        foreach(var page in order.Chunk(32))
        {
            var entries=await db.Rows("""
                SELECT d.origin,d.id,d.body::text,d.revision
                FROM unnest($1::text[],$2::text[],$3::int[]) WITH ORDINALITY AS k(origin,id,revision,pos)
                JOIN deck_entries d USING(origin,id,revision)
                WHERE (d.owner_id=$4 OR d.scope='global') AND d.game=$5 AND d.state='approved'
                  AND ($7='' OR d.category=$7) AND (cardinality($6::text[])=0 OR d.deck=ANY($6))
                ORDER BY k.pos
                """,r=>(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt32(3)),
                page.Select(k=>k.Origin).ToArray(),page.Select(k=>k.Id).ToArray(),
                page.Select(k=>k.Revision).ToArray(),owner,game,decks,category);
            foreach(var entry in entries) yield return entry;
        }
    }

    private static async Task RecordPlay(NpgsqlConnection db,Card card)
    {
        var id=card.Id;
        if(card.SongFacts!=null || card.Game=="music" || id.StartsWith("face-")) return;
        if(id.StartsWith("person-"))
            await db.Exec("UPDATE people SET plays=plays+1 WHERE person_id=$1",id[7..]);
        else if(id.StartsWith("prep-") || id.StartsWith("word-"))
            await db.Exec("UPDATE prepared_cards SET plays=plays+1 WHERE id=$1",id[5..]);
        else if(card.Game=="sketch")
            await db.Exec("UPDATE sketches SET plays=plays+1 WHERE id=$1",id);
        else await db.Exec("UPDATE cards SET plays=plays+1 WHERE id=$1",id);
    }
}
