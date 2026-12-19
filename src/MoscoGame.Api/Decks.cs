using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private record ExportSet(string[] Ids);
    private record ImportSet(string Deck,JsonElement[] Cards);
    private record MoveCards(string Deck,string[] Ids);
    private record EditImport(string Id,int Revision,JsonElement? Card=null,int? Difficulty=null);
    private static bool ValidName(string? name)=>!string.IsNullOrWhiteSpace(name) && name.Length<=80 && !name.Any(char.IsControl);

    private static void MapDecks(WebApplication app)
    {
        app.MapGet("/api/rooms/{id}/guidance",async(string id,HttpContext c,Identity auth,Rooms rooms)=>
            await rooms.Guidance(await auth.Authenticate(c),id,null));
        app.MapPost("/api/rooms/{id}/guidance",async(string id,GuideEdit body,HttpContext c,Identity auth,Rooms rooms)=>
            await rooms.Guidance(await auth.Authenticate(c),id,body));
        var group=app.MapGroup("/api/decks");
        group.MapGet("",async(string? roomId,HttpContext c,Identity auth,Rooms rooms)=>
            await rooms.DeckSummary(await auth.Authenticate(c),roomId??""));
        group.MapGet("/{game}",async(string game,bool? reveal,string? cardId,bool? labelsOnly,string? roomId,HttpContext c,Identity auth,Rooms rooms)=>
            await rooms.DeckList(await auth.Authenticate(c),game,reveal==true,cardId??"",labelsOnly==true,room:roomId??""));
        group.MapPost("/{game}/export",async(string game,ExportSet body,HttpContext c,Identity auth,Rooms rooms)=>
        {
            var actor=await auth.Authenticate(c);
            if(game=="morph") throw Fault.Invalid("Le foto restano nelle schede dei personaggi.");
            if(body.Ids is not {Length:>0 and <=100} || body.Ids.Any(id=>id is not {Length:>0 and <=128}))
                throw Fault.Invalid("Seleziona da 1 a 100 carte.");
            return await rooms.DeckList(actor,game,true,"",false,body.Ids);
        });
        group.MapPost("/{game}/move",async(string game,MoveCards body,HttpContext c,Identity auth,Rooms rooms)=>
            await rooms.MoveCardsToDeck(await auth.Authenticate(c),game,body));
        group.MapPost("/{game}/import",async(string game,ImportSet body,HttpContext c,Identity auth,Rooms rooms)=>
        {
            var cards=await rooms.ImportCards(await auth.Authenticate(c),game,body);
            return new {imported=cards.Length};
        });
        group.MapPost("/{game}/{action}",async(string game,string action,EditImport body,HttpContext c,Identity auth,Rooms rooms)=>
            await rooms.ChangeImport(await auth.Authenticate(c),game,action,body));
    }

    private async Task<object> DeckSummary(Actor actor,string room)
    {
        await using var db=await pool.OpenConnectionAsync();
        if(room!="") await Identity.RequireOwner(db,room,actor);
        // No labels of individual cards, no solutions or photos and no shared drafts.
        var entries=await db.Rows("""
            SELECT game,origin,deck,owner_id<>$1,state,count(*)::int
            FROM deck_entries WHERE (owner_id=$1 OR scope='global' AND state='approved')
                AND (room_id IS NULL OR room_id=$2) AND game=ANY($3)
            GROUP BY game,origin,deck,owner_id<>$1,state ORDER BY game,deck,origin
            """,r=>new { game=r.GetString(0),origin=r.GetString(1),name=r.GetString(2),
                shared=r.GetBoolean(3),state=r.GetString(4),count=r.GetInt32(5)},actor.Id,room,AllGames);
        var pending=await db.Rows("""
            SELECT CASE WHEN kind='song' THEN 'music' ELSE kind END,target-produced,state='paused'
                FROM prepared_batches WHERE owner_id=$1 AND state IN ('running','paused')
            UNION ALL SELECT 'sketch',target-produced,state='paused' FROM sketch_batches WHERE owner_id=$1 AND state IN ('running','paused')
            UNION ALL SELECT 'person',greatest(0,b.target-(SELECT count(*)::int FROM person_drafts d
                WHERE d.batch_id=b.id AND d.state<>'rejected')),b.state='paused' FROM person_batches b
                WHERE b.owner_id=$1 AND b.state IN ('running','paused')
            """,r=>(Game:r.GetString(0),Count:r.GetInt32(1),Paused:r.GetBoolean(2)),actor.Id);
        var people=await db.Scalar("""
            SELECT count(*)::text FROM person_drafts d JOIN person_batches b ON d.batch_id=b.id
                WHERE b.owner_id=$1 AND d.state NOT IN ('approved','rejected') AND b.state<>'cancelled'
            """,actor.Id);
        var categories=await db.Rows("""
            SELECT deck,category,count(*)::int FROM deck_entries WHERE game='person' AND state='approved'
                AND (owner_id=$1 OR scope='global') AND category<>'' GROUP BY deck,category ORDER BY category
            """,r=>new {name=r.GetString(0),category=r.GetString(1),count=r.GetInt32(2)},actor.Id);
        return new {categories,games=AllGames.Select(game=>{
            var subset=entries.Where(e=>e.game==game).ToList();
            var decks=subset.Where(e=>e.state=="approved").Select(e=>new {e.name,e.origin,e.shared,e.count}).ToList();
            return new {game,decks,paused=pending.Any(p=>p.Game==game && p.Paused),approved=decks.Sum(e=>e.count),
                peopleDraft=game=="person" ? int.Parse(people!) : 0,
                draft=subset.Where(e=>e.state=="draft").Sum(e=>e.count)+(game=="person" ? int.Parse(people!) : 0),
                pending=pending.Where(p=>p.Game==game).Sum(p=>p.Count)+subset.Where(e=>e.state=="redraw").Sum(e=>e.count)};
        })};
    }

    private async Task<object> DeckList(Actor actor,string game,bool reveal,string cardId,bool labelsOnly,string[]? ids=null,string room="")
    {
        if(!AllGames.Contains(game)) throw Fault.Invalid("Gioco sconosciuto.");
        await using var db=await pool.OpenConnectionAsync();
        if(room!="") await Identity.RequireOwner(db,room,actor);
        var cards=await db.Rows("""
            SELECT origin||':'||id,origin,deck,state,revision,plays,scope,difficulty,
                CASE WHEN $4 THEN coalesce(body->>'answer',body->>'name',body->>'title','') END,
                CASE WHEN $4 THEN coalesce(category,'') END,
                CASE WHEN $5 THEN body::text END
            FROM deck_entries WHERE (room_id IS NULL OR room_id=$7) AND owner_id=$1 AND game=$2 AND ($3='' OR origin||':'||id=$3)
                AND (cardinality($6::text[])=0 OR origin||':'||id=ANY($6))
            ORDER BY deck,origin,id
            """,r=>{
                var item=new JsonObject {["id"]=r.GetString(0),["origin"]=r.GetString(1),["deck"]=r.GetString(2),
                    ["state"]=r.GetString(3),["revision"]=r.GetInt32(4),["uses"]=r.GetInt64(5),
                    ["scope"]=r.GetString(6),["difficulty"]=r.IsDBNull(7)?0:r.GetInt32(7)};
                if(reveal)
                {
                    item["answer"]=r.GetString(8);
                    item["category"]=r.GetString(9);
                    if(!labelsOnly) item["card"]=JsonNode.Parse(r.GetString(10));
                }
                return item;
            },actor.Id,game,cardId,reveal,reveal && !labelsOnly,ids??Array.Empty<string>(),room);
        return new {cards};
    }

    private async Task<object> MoveCardsToDeck(Actor actor,string game,MoveCards body)
    {
        if(!ValidName(body.Deck) || body.Ids is not {Length:>0 and <=5000} ||
            body.Ids.Any(id=>id is not {Length:>0 and <=128}) || !AllGames.Contains(game))
            throw Fault.Invalid("Controlla il nome del mazzo e le carte selezionate.");
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        int moved=0;
        // The table and key expressions are literals. Resolve IDs through the same owner/game scope as the list.
        foreach(var items in body.Ids.Distinct().GroupBy(id=>id.Split(':')[0]).OrderBy(g=>g.Key))
        {
            var (table,key)=items.Key switch {
                "prepared" or "song"=>("prepared_cards","id"), "sketch"=>("sketches","id"),
                "import"=>("cards","id"),"people"=>("people","person_id"),
                _=>throw Fault.Invalid("Origine sconosciuta.")};
            var count=await db.Exec($"""
                UPDATE {table} SET deck=$1 WHERE owner_id=$2 AND {key} IN
                    (SELECT id FROM deck_entries WHERE owner_id=$2 AND game=$3 AND origin=$4 AND origin||':'||id=ANY($5))
                """,body.Deck.Trim(),actor.Id,game,items.Key,items.ToArray());
            if(count!=items.Count()) throw Changed();
            moved+=count;
        }
        await tx.CommitAsync();
        return new {moved};
    }

    private static Card ReadImport(JsonElement input,string? game)
    {
        try
        {
            var card=CardService.ParseImport(input.GetRawText());
            if(!PlanCards.IsTextGame(card.Game) || game!=null && game!=card.Game) throw Fault.Invalid("La carta appartiene a un altro gioco.");
            card.Id=Identity.Id();
            return card;
        }
        catch(Exception e) when(e is InvalidOperationException or JsonException or ArgumentException)
        { throw Fault.Invalid("Carta non valida. Controlla il formato e le regole del gioco."); }
    }

    private async Task CheckSpace(NpgsqlConnection db,string owner)
    {
        // The account row alone cannot serialize imports by different owners.
        // Take a fresh READ COMMITTED snapshot after acquiring the global lock.
        await db.Exec("SELECT pg_advisory_xact_lock(46732496)");
        long limit=(long)Math.Clamp(config.GetValue("MOSCO_CARDS_TOTAL_MIB",1024),1,16384)*1024*1024;
        if(await db.Scalar("""
            SELECT 'full' FROM cards HAVING sum(pg_column_size(data))>$1
            """,limit)!=null) throw new Fault(429,"Spazio per le carte importate esaurito sul server.");
        if(await db.Scalar("""
            SELECT 'full' FROM cards WHERE owner_id=$1
            HAVING count(*)>5000 OR sum(octet_length(data::text))>134217728
            """,owner)!=null) throw new Fault(429,"Limite carte raggiunto (5000 carte o 128 MiB).");
    }

    private async Task<Card[]> ImportCards(Actor actor,string? game,ImportSet body)
    {
        if(body.Cards is not {Length:>0 and <=100} || !ValidName(body.Deck))
            throw Fault.Invalid("Indica un nome per il mazzo e da 1 a 100 carte.");
        var cards=body.Cards.Select(item=>ReadImport(item,game)).ToArray();
        if(cards.DistinctBy(Engine.CardKey).Count()!=cards.Length)
            throw Fault.Invalid("Il file contiene carte duplicate.");
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        await db.Exec("SELECT id FROM accounts WHERE id=$1 FOR UPDATE",actor.Id);
        foreach(var card in cards)
            await db.Exec("INSERT INTO cards(id,owner_id,data,deck) VALUES($1,$2,$3::jsonb,$4)",card.Id,actor.Id,Encode(card),body.Deck.Trim());
        await CheckSpace(db,actor.Id);
        await tx.CommitAsync();
        return cards;
    }

    private async Task<object> ChangeImport(Actor actor,string game,string action,EditImport body)
    {
        if(!PlanCards.IsTextGame(game) || body.Id?.StartsWith("import:",StringComparison.Ordinal)!=true || action is not ("edit" or "withdraw" or "approve"))
            throw Fault.Invalid("Operazione non valida per questa carta.");
        string id=body.Id[7..];
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        await db.Exec("SELECT id FROM accounts WHERE id=$1 FOR UPDATE",actor.Id);
        int updated;
        if(action=="edit")
        {
            if(body.Difficulty is <0 or >3) throw Fault.Invalid("Difficoltà non valida.");
            var card=ReadImport(body.Card??throw Fault.Invalid("Carta mancante."),game);
            card.Id=id;
            updated=await db.Exec("""
                UPDATE cards SET data=$5::jsonb,revision=revision+1,difficulty=coalesce($6::int,difficulty)
                WHERE id=$1 AND owner_id=$2 AND data->>'game'=$3 AND revision=$4
                """,id,actor.Id,game,body.Revision,Encode(card),(object?)body.Difficulty ?? DBNull.Value);
            await CheckSpace(db,actor.Id);
        }
        else updated=await db.Exec("""
            UPDATE cards SET active=$5,revision=revision+1
            WHERE id=$1 AND owner_id=$2 AND data->>'game'=$3 AND revision=$4 AND active<>$5
            """,id,actor.Id,game,body.Revision,action=="approve");
        if(updated!=1) throw Changed();
        await tx.CommitAsync();
        return new {revision=body.Revision+1};
    }
}
