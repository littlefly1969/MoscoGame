using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    // Board setup, turn starts and subsequent draws count the same distinct
    // answers. A prepared answer can also exist in the starter catalogue.
    private static async Task<Preparation?> LocalWord(NpgsqlConnection db,Match m,PartyProfile profile,int needed=1)
    {
        var entries=await db.Rows("""
            SELECT id,card->>'answer' FROM prepared_cards
            WHERE kind='words' AND state='approved' AND (owner_id=$1 OR scope='global')
            ORDER BY random()
            """,r=>(Id:r.GetString(0),Answer:r.GetString(1)),m.OwnerId);
        var keys=new HashSet<string>();
        Preparation? selected=null;
        foreach(var entry in entries)
        {
            var stub=new Card {Id="word-"+entry.Id,Game="words",Answer=entry.Answer};
            if(!Engine.CardAvailable(m,stub)) continue;
            if(selected==null)
            {
                // A withdrawal or edit may have committed between listing and
                // drawing. Lock only the selected record, never the whole deck.
                var raw=await db.Scalar("""
                    SELECT card::text FROM prepared_cards WHERE id=$1 AND kind='words' AND state='approved'
                        AND (owner_id=$2 OR scope='global') AND card->>'answer'=$3 FOR SHARE
                    """,entry.Id,m.OwnerId,entry.Answer);
                if(raw==null) continue;
                Card card;
                try { card=CardService.ParseImport(raw); }
                catch(InvalidOperationException) { continue; }
                if(card.Game!="words" || Engine.CardKey(card)!=Engine.CardKey(stub)) continue;
                card.Id=stub.Id;
                selected=new(new(profile,new("archive","Parola dall’archivio approvato.","",false),[]),card);
            }
            if(keys.Add(Engine.CardKey(stub)) && keys.Count>=needed) return selected;
        }
        foreach(var json in await StarterCandidates(db,"words",profile))
        {
            var card=Decode<Card>(json);
            if(!Engine.CardAvailable(m,card) || !keys.Add(Engine.CardKey(card))) continue;
            selected??=new(new(profile,new("catalog","Parola dal catalogo di base.","",false),[]),card);
            if(keys.Count>=needed) return selected;
        }
        return null;
    }
}
