using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    internal record PrepOptions(int Target,string Audience,string Scope,int Difficulty=0,string Topic="",
        string Genre="",int Decade=0,string Instructions="",string Model="",string Deck="",
        string Category="",string Subcategory="",string Age="",string Language="")
    {
        public void Validate(Actor actor,string kind)
        {
            if(Scope=="global" && !actor.CanInvite) throw Fault.Denied();
            if(Target is <1 or >200 || Scope is not ("private" or "global") || Difficulty is <0 or >3 ||
                !SketchLabel(Audience) || Topic is not {Length: <=100} || Topic.Any(char.IsControl) ||
                Genre is not {Length: <=60} || Genre.Any(char.IsControl) ||
                Decade!=0 && (Decade is <1950 or >2020 || Decade%10!=0) ||
                kind!="song" && (Genre!="" || Decade!=0) ||
                new[]{Deck,Category,Subcategory,Age,Language}.Any(v=>v is not {Length:<=80} || v.Any(char.IsControl)) ||
                Instructions is not {Length: <=1200} ||
                Instructions.Any(c=>char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
                throw Fault.Invalid("Controlla quantità, pubblico, argomento e filtri del lotto.");
            // Reserve room for the longest era/genre hint before creating a batch.
            if(PrepInstructions(this,kind,[],1).Length>1200)
                throw Fault.Invalid("Accorcia le indicazioni del lotto. Insieme ai filtri superano i 1200 caratteri.");
            try { new SongRequest(Model,[]).Validate(); }
            catch(InvalidOperationException ex) { throw Fault.Invalid(ex.Message); }
        }
    }

    internal record PrepEdit(int Revision,JsonElement? Card=null);
    private record PreparedItem(string Json,string Key,int Difficulty,string Genre="",int Decade=0,SongSheet? Song=null);
    private record PrepRow(string Batch,string State,string Scope,int Revision,int Difficulty,string Json,string Amazon);
    private static string PrepKind(string kind)=>kind=="song" || PlanCards.IsTextGame(kind)
        ? kind : throw Fault.Invalid("Archivio sconosciuto.");

    internal static void MapPrepared(WebApplication app)
    {
        var g=app.MapGroup("/api/prepared/{kind}");
        g.MapGet("",async (Identity auth,HttpContext c,Rooms r,string kind,AmazonCatalog amazon)=>
            await r.PreparedList(await auth.Authenticate(c),PrepKind(kind),amazon.Configured));
        g.MapPost("",async (Identity auth,HttpContext c,Rooms r,string kind,PrepOptions body)=>
            await r.CreatePrep(await auth.Authenticate(c),PrepKind(kind),body));
        g.MapPost("/batch/{id}/{action}",async (Identity auth,HttpContext c,Rooms r,string kind,string id,string action,PrepEdit body)=>
            await r.PrepDecision(await auth.Authenticate(c),PrepKind(kind),id,action,body.Revision));
        g.MapGet("/card/{id}",async (Identity auth,HttpContext c,Rooms r,string kind,string id)=>
            await r.PreparedDetail(await auth.Authenticate(c),PrepKind(kind),id));
        g.MapPost("/card/{id}/{action}",async (Identity auth,HttpContext c,Rooms r,AmazonCatalog amazon,
            string kind,string id,string action,PrepEdit body)=>
            await r.EditPrepared(await auth.Authenticate(c),PrepKind(kind),id,action,body,amazon,c.RequestAborted));
    }

    private async Task<object> CreatePrep(Actor actor,string kind,PrepOptions options)
    {
        options.Validate(actor,kind);
        options=options with { Deck=options.Deck.Trim() };
        await using var db=await pool.OpenConnectionAsync();
        var id=Identity.Id();
        if(await db.Exec("""
            INSERT INTO prepared_batches(id,owner_id,kind,options,target) VALUES($1,$2,$3,$4::jsonb,$5)
            ON CONFLICT DO NOTHING
            """,id,actor.Id,kind,Encode(options),options.Target)!=1)
            throw new Fault(409,"Completa o ferma il lotto già attivo in Carte e archivi prima di avviarne un altro.");
        return new {id};
    }

    private async Task<object> PreparedList(Actor actor,string kind,bool amazonConfigured)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        // Take the list snapshot and the in-memory decision together.
        object batches;
        await reviewGate.WaitAsync();
        try
        {
            var active=batchApprovals.GetValueOrDefault((actor.Id,kind));
            batches=await db.Rows("""
                SELECT b.id,b.state,b.reason,b.options::text,b.produced,b.revision,
                    (SELECT count(*)::int FROM prepared_cards c WHERE c.batch_id=b.id AND c.state='approved'),b.created<$3
                FROM prepared_batches b WHERE b.owner_id=$1 AND b.kind=$2 ORDER BY b.created DESC
                """,r=>new {id=r.GetString(0),state=r.GetString(1),reason=r.GetString(2),options=Decode<PrepOptions>(r.GetString(3)),
                    produced=r.GetInt32(4),revision=r.GetInt32(5),approved=r.GetInt32(6),
                    beforeRestart=r.GetBoolean(7),approving=active==r.GetString(0) && r.GetString(1)=="running"},
                    actor.Id,kind,reviewSessionStart);
        }
        finally { reviewGate.Release(); }

        var cards=await db.Rows("""
            SELECT c.id,c.batch_id,c.state,c.revision,c.ordinal,c.difficulty,c.genre,c.decade,coalesce(c.amazon->>'status',''),
                c.needs_review,coalesce(nullif(c.deck,''),CASE WHEN c.kind='song' THEN 'Canzoni' ELSE 'Carte preparate' END)
            FROM prepared_cards c JOIN prepared_batches b ON b.id=c.batch_id
            WHERE c.owner_id=$1 AND c.kind=$2 ORDER BY b.created DESC,c.ordinal
            """,r=>new {id=r.GetString(0),batch=r.GetString(1),state=r.GetString(2),revision=r.GetInt32(3),
                ordinal=r.GetInt32(4),difficulty=r.GetInt32(5),genre=r.GetString(6),decade=r.GetInt32(7),
                amazonStatus=r.GetString(8),@protected=r.GetBoolean(9),deck=r.GetString(10)},actor.Id,kind);
        var activeKind=await db.Scalar("""
            SELECT kind FROM prepared_batches WHERE owner_id=$1 AND state IN ('running','paused') LIMIT 1
            """,actor.Id);
        await tx.CommitAsync();
        return new {canPublish=actor.CanInvite,amazonConfigured,batches,cards,activeKind};
    }

    private async Task<object> PrepDecision(Actor actor,string kind,string id,string action,int revision)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        var batch=(await db.Rows("""
            SELECT options->>'scope',state FROM prepared_batches
            WHERE id=$1 AND owner_id=$2 AND kind=$3 AND revision=$4 FOR UPDATE
            """,r=>new {scope=r.GetString(0),state=r.GetString(1)},id,actor.Id,kind,revision)).SingleOrDefault()??throw Changed();
        var scope=batch.scope;
        bool enable=kind=="song" && action=="approve-rest" && batch.state=="running";
        int approved=0;
        if(action=="delete")
        {
            // Card edits and approvals acquire the same batch lock. Never let
            // the cascading foreign key remove a playable card.
            if(batch.state is not ("cancelled" or "complete")) throw Changed();
            if(await db.Exec("""
                DELETE FROM prepared_batches WHERE id=$1 AND NOT EXISTS(
                    SELECT 1 FROM prepared_cards WHERE batch_id=$1 AND state='approved')
                """,id)!=1) throw new Fault(409,"Il lotto contiene carte approvate.");
        }
        else if(action=="approve-rest")
        {
            if(await ApprovingBatch(actor.Id,id,kind)) throw Changed();
            await CheckArchiveScope(db,actor,scope,true);
            if(await db.Scalar("SELECT id FROM prepared_cards WHERE batch_id=$1 AND state='approved' LIMIT 1",id)==null)
                throw new Fault(409,"Approva prima almeno una carta di questo lotto singolarmente.");
            approved=await db.Exec("""
                UPDATE prepared_cards c SET state='approved',revision=revision+1
                WHERE c.batch_id=$1 AND c.state='draft'
                    AND NOT c.needs_review
                    AND NOT EXISTS(SELECT 1 FROM prepared_cards p WHERE p.kind=c.kind AND p.scope='global'
                        AND p.state='approved' AND p.answer_key=c.answer_key)
                """,id);
            if(approved==0 && !enable) throw Changed();
            await db.Exec("UPDATE prepared_batches SET revision=revision+1 WHERE id=$1",id);
        }
        else if(action=="manual" && kind=="song")
        {
            if(!await ApprovingBatch(actor.Id,id,kind)) throw Changed();
            await db.Exec("UPDATE prepared_batches SET revision=revision+1 WHERE id=$1",id);
        }
        else
        {
            var next=action switch {"pause"=>"paused","resume"=>"running","cancel"=>"cancelled",
                _=>throw Fault.Invalid("Comando non valido.")};
            if(next=="running") await CheckArchiveScope(db,actor,scope,false);
            if(await db.Exec("""
                UPDATE prepared_batches SET state=$2,revision=revision+1,generation=generation+1,
                    attempts=0,reason='',turn_at=now()
                WHERE id=$1 AND state IN ('running','paused') AND state<>$2
                """,id,next)!=1) throw Changed();
        }
        if(kind=="song") await CommitBatchDecision(tx,actor.Id,id,enable,kind);
        else await tx.CommitAsync();
        return new {approved,approving=enable};
    }

    private static async Task<PrepRow> ReadPrepared(NpgsqlConnection db,Actor actor,string kind,string id)=>
        (await db.Rows("""
            SELECT batch_id,state,scope,revision,difficulty,card::text,amazon::text
            FROM prepared_cards WHERE id=$1 AND owner_id=$2 AND kind=$3
            """,r=>new PrepRow(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt32(3),r.GetInt32(4),
                r.GetString(5),r.GetString(6)),id,actor.Id,kind)).SingleOrDefault()??throw Changed();

    private async Task<object> PreparedDetail(Actor actor,string kind,string id)
    {
        await using var db=await pool.OpenConnectionAsync();
        var row=await ReadPrepared(db,actor,kind,id);
        var card=Decode<JsonElement>(row.Json);
        bool listed=kind=="song" && await db.Scalar("""
            SELECT p.id FROM music_players p JOIN echo_remotes e ON e.id=p.id,
                jsonb_array_elements(p.tracks) t
            WHERE p.owner_id=$1 AND lower(t->>'title')=lower($2) AND lower(t->>'artist')=lower($3) LIMIT 1
            """,actor.Id,card.GetProperty("title").GetString()!,card.GetProperty("artist").GetString()!)!=null;
        return new {id,row.Revision,card,listed,amazon=kind=="song"?Decode<AmazonMatch>(row.Amazon):null};
    }

    private static PreparedItem ParsePrepared(string kind,string json,int difficulty)
    {
        try
        {
            if(kind=="song")
            {
                var song=Decode<SongSheet>(json)??throw Fault.Invalid("Canzone mancante.");
                song.Validate();
                return new(Encode(song),PersonSheet.Key(song.Title)+"|"+PersonSheet.Key(song.Artist),
                    song.Difficulty,song.Genre,song.Year/10*10,song);
            }
            if(kind!="words")
            {
                var textCard=CardService.ParseImport(json);
                if(textCard.Game!=kind) throw Fault.Invalid("La carta appartiene a un altro gioco.");
                return new(Encode(textCard),CardService.Fingerprint(textCard),difficulty);
            }
            var input=Decode<Card>(json)??throw Fault.Invalid("Parola mancante.");
            if(input.Game!="" && input.Game!=kind) throw Fault.Invalid("La carta appartiene a un altro gioco.");
            var card=CardService.ParseImport(Encode(new {game="words",answer=input.Answer,prompt=input.Answer,input.Forbidden}));
            return new(Encode(card),PersonSheet.Key(card.Answer),difficulty);
        }
        catch(InvalidOperationException ex) { throw Fault.Invalid(ex.Message); }
        catch(JsonException) { throw Fault.Invalid("Formato della carta non valido."); }
    }

    private async Task<object> EditPrepared(Actor actor,string kind,string id,string action,PrepEdit edit,
        AmazonCatalog catalog,CancellationToken ct)
    {
        PrepRow row;
        await using(var read=await pool.OpenConnectionAsync(ct)) row=await ReadPrepared(read,actor,kind,id);
        if(row.Revision!=edit.Revision) throw Changed();
        if(action is not ("approve" or "save" or "withdraw" or "delete" or "check" or "confirm" or "regenerate") ||
            action is "check" or "confirm" && kind!="song" || action=="save" && edit.Card==null ||
            edit.Card!=null && action is not ("approve" or "save"))
            throw Fault.Invalid("Controlla l’operazione richiesta.");
        var state=action switch {"approve"=>"approved","save" or "withdraw" or "regenerate"=>"draft",_=>row.State};
        var item=ParsePrepared(kind,edit.Card?.GetRawText()??row.Json,row.Difficulty);
        var amazon=row.Amazon;
        if(action=="regenerate")
        {
            (item,amazon)=await RegeneratePrepared(actor,kind,row,item.Key,catalog,ct);
        }
        else if(item.Song is { } song)
        {
            var old=Decode<SongSheet>(row.Json);
            if(action=="confirm") amazon=Encode(new AmazonMatch("manual",song.Title,song.Artist));
            else if(action=="check" || song.Title!=old.Title || song.Artist!=old.Artist)
                amazon=Encode(await catalog.Check(song.Title,song.Artist,ct));
        }
        await using var db=await pool.OpenConnectionAsync(ct);
        await using var tx=await db.BeginTransactionAsync(ct);
        if(await db.Exec("""
            UPDATE prepared_batches SET revision=revision+1
            WHERE id=$1 AND owner_id=$2 AND (NOT $3 OR state<>'running')
            """,row.Batch,actor.Id,action=="regenerate")!=1) throw Changed();
        await CheckArchiveScope(db,actor,row.Scope,state=="approved");
        try
        {
            var count=action=="delete"
                ? await db.Exec("DELETE FROM prepared_cards WHERE id=$1 AND revision=$2",id,row.Revision)
                : await db.Exec("""
                    UPDATE prepared_cards SET state=$3,card=$4::jsonb,answer_key=$5,difficulty=$6,genre=$7,
                        decade=$8,amazon=$9::jsonb,needs_review=needs_review OR $10,
                        revision=revision+1 WHERE id=$1 AND revision=$2
                    """,id,row.Revision,state,item.Json,item.Key,item.Difficulty,item.Genre,item.Decade,amazon,
                    action is "withdraw" or "save" or "regenerate");
            if(count!=1) throw Changed();
        }
        catch(PostgresException e) when(e.SqlState==PostgresErrorCodes.UniqueViolation)
        { throw new Fault(409,"Carta già presente nell’archivio."); }
        if(kind=="song" && row.State=="approved" && action is "withdraw" or "save" or "delete" or "regenerate" &&
            await db.Scalar("SELECT id FROM prepared_cards WHERE batch_id=$1 AND state='approved' LIMIT 1",row.Batch)==null)
            await CommitBatchDecision(tx,actor.Id,row.Batch,false,kind);
        else await tx.CommitAsync(ct);
        return new {id};
    }
}
