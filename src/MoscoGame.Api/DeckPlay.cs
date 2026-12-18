using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private static Source ArchiveSource()=>new("archive","Carta estratta dal mazzo selezionato.","",false);

    // One pool for both capacity checks and play. Never silently broaden the selection.
    // Morphing uses a separate frame loader so we never scan PNGs to count cards.
    private static async Task<Card?> DrawCard(NpgsqlConnection db,Match m,string game,PartyProfile profile,
        string[] decks,int needed=1,bool peopleOnly=false)
    {
        if(!PlanCards.IsTextGame(game)) return null;
        var candidates=await db.Rows("""
            SELECT origin,id,body::text,revision FROM deck_entries
            WHERE (owner_id=$1 OR scope='global') AND game=$2 AND state='approved'
              AND (cardinality($3::text[])=0 OR deck=ANY($3))
              AND origin IN ('import','people','prepared') AND (NOT $4 OR origin='people')
            ORDER BY abs(CASE WHEN difficulty=0 THEN $5 WHEN origin='people' THEN (difficulty+1)/2
                        ELSE difficulty END-$5),random()
            """,r=>(Origin:r.GetString(0),Id:r.GetString(1),Json:r.GetString(2),Revision:r.GetInt32(3)),
            m.OwnerId,game,decks,peopleOnly,profile.Difficulty);
        var keys=new HashSet<string>();
        Card? selected=null;
        foreach(var entry in candidates)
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
                        SELECT id FROM deck_entries WHERE origin=$1 AND id=$2 AND state='approved'
                        AND (cardinality($3::text[])=0 OR deck=ANY($3)) AND (owner_id=$4 OR scope='global')
                        """,entry.Origin,entry.Id,decks,m.OwnerId)==null) continue;
                selected=card;
            }
            if(keys.Add(Engine.CardKey(card)) && keys.Count>=needed) return selected;
        }
        return null;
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
