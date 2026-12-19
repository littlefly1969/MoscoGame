using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;
using System.Text.Json.Nodes;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    internal record SketchOptions(int Target,string Topic,string Audience,int Difficulty,string Instructions,
        string Model,string Scope,string Style,bool Color,bool BlindReview=false)
    {
        public void Validate(Actor actor)
        {
            if(Scope=="global" && !actor.CanInvite) throw Fault.Denied();
            if(Target is <1 or >200 || Scope is not ("private" or "global") ||
                !SketchLabel(Topic) || !SketchLabel(Audience) || !SketchLabel(Style) || Difficulty is <1 or >3 ||
                Instructions is not {Length: <=600} ||
                Instructions.Any(c=>char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
                throw Fault.Invalid("Controlla quantità, tema, pubblico, stile e istruzioni.");
            try { new SketchRequest(Model,[],BlindReview).Validate(); }
            catch(InvalidOperationException ex) { throw Fault.Invalid(ex.Message); }
        }
    }

    private static bool SketchLabel(string? s)=> !string.IsNullOrWhiteSpace(s) && s.Length<=80 && !s.Any(char.IsControl);
    internal record SketchEdit(int Revision,string Action,string Answer="",string[]? Variants=null,
        string Category="",int Difficulty=0,string Audience="");

    internal static void MapSketches(WebApplication app)
    {
        var g=app.MapGroup("/api/sketches");
        g.MapGet("",async (Identity auth,HttpContext c,Rooms r,bool? blind)=>
            await r.SketchList(await auth.Authenticate(c),blind==true));
        g.MapPost("",async (Identity auth,HttpContext c,Rooms r,SketchOptions body)=>
            await r.CreateSketchBatch(await auth.Authenticate(c),body));
        g.MapPost("/batch/{id}/{action}",async (Identity auth,HttpContext c,Rooms r,string id,string action,SketchDecision? decision)=>
        {
            var actor=await auth.Authenticate(c);
            if(action=="delete") return await r.DeleteSketchBatch(actor,id,decision?.Revision??0);
            return action is "approve-rest" or "manual"
                ? await r.ReviewBatch(actor,id,action=="approve-rest",decision?.Revision??0)
                : await r.SetSketchBatch(actor,id,action);
        });
        g.MapGet("/card/{id}",async (Identity auth,HttpContext c,Rooms r,string id)=>
            await r.SketchDetail(await auth.Authenticate(c),id));
        g.MapPost("/card/{id}",async (Identity auth,HttpContext c,Rooms r,string id,SketchEdit body)=>
            await r.EditSketch(await auth.Authenticate(c),id,body));
        g.MapGet("/filters",async (Identity auth,HttpContext c,Rooms r)=>await r.SketchFilters(await auth.Authenticate(c)));
    }

    private async Task<object> CreateSketchBatch(Actor actor,SketchOptions options)
    {
        options.Validate(actor);
        await using var db=await pool.OpenConnectionAsync();
        string id=Identity.Id();
        if(await db.Exec("""
            INSERT INTO sketch_batches(id,owner_id,options,target) VALUES($1,$2,$3::jsonb,$4)
            ON CONFLICT DO NOTHING
            """,id,actor.Id,Encode(options),options.Target)!=1)
            throw new Fault(409,"Completa o annulla il lotto di disegni già attivo.");
        return new {id};
    }

    private async Task<object> DeleteSketchBatch(Actor actor,string id,int revision)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        if(await db.Scalar("""
            SELECT id FROM sketch_batches WHERE id=$1 AND owner_id=$2 AND review_revision=$3
                AND state IN ('complete','cancelled') FOR UPDATE
            """,id,actor.Id,revision)==null) throw Changed();
        if(await db.Exec("""
            DELETE FROM sketch_batches WHERE id=$1 AND NOT EXISTS(
                SELECT 1 FROM sketches WHERE batch_id=$1 AND state<>'draft')
            """,id)!=1) throw new Fault(409,"Il lotto contiene disegni approvati o in fase di ridisegno.");
        await CommitBatchDecision(tx,actor.Id,id,false);
        return new {deleted=true};
    }

    private async Task<object> SetSketchBatch(Actor actor,string id,string action)
    {
        var state=action switch {"pause"=>"paused","resume"=>"running","cancel"=>"cancelled",
            _=>throw Fault.Invalid("Comando non valido.")};
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        if(await db.Exec("""
            UPDATE sketch_batches SET state=$3,reason='',attempts=0,revision=revision+1,
                review_revision=review_revision+1
            WHERE id=$1 AND owner_id=$2 AND state IN ('running','paused') AND state<>$3
            """,id,actor.Id,state)!=1) throw Changed();
        if(state=="cancelled")
        {
            await db.Exec("""
                UPDATE sketches SET state='draft',revision=revision+1,note=''
                WHERE batch_id=$1 AND state='redraw'
                """,id);
            await CommitBatchDecision(tx,actor.Id,id,false);
        }
        else await tx.CommitAsync();
        return new {state};
    }

    private record SketchBatchSummary(string Id,string State,string Reason,SketchOptions Options,int Produced,
        int Revision,bool AutoApprove,bool BeforeRestart,int Attempts,int Approved=0,int Eligible=0);

    private static string SketchReason(string reason,bool blind)
    {
        // Never expose arbitrary diagnostics in the masked list.
        var parts=reason.Split(':');
        if(parts is ["sketch",var rule,var position] && int.TryParse(position,out var stroke))
        {
            var issue=new SketchIssue(rule,stroke);
            if(issue.IsValid()) return $"Controllo disegno · {issue.Describe()} (CHAT_VALIDATE_INVALID).";
        }
        if(reason=="sketch:duplicate") return "Soggetto già presente in archivio.";
        if(parts is ["sketch","failed",var code] && code is "format" or "json" or "rejected")
            return new PlanReport("","validate",code,null,null,0).Describe();
        if(reason=="Controllo carta · dati incompatibili con le regole della prova (CHAT_VALIDATE_INVALID).")
            return "Disegno non valido (CHAT_VALIDATE_INVALID). Il dettaglio non è disponibile per questo tentativo.";
        return blind?"":reason;
    }

    private async Task<object> SketchList(Actor actor,bool blind)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        List<SketchBatchSummary> batches;
        // Establish one consistent snapshot of the live decision, revision and
        // cards. Release the gate before fetching the potentially large archive.
        await reviewGate.WaitAsync();
        try
        {
            var active=batchApprovals.GetValueOrDefault((actor.Id,"sketch"));
            batches=await db.Rows("""
                SELECT id,state,reason,options::text,produced,review_revision,created<$2,attempts
                FROM sketch_batches WHERE owner_id=$1 ORDER BY (state IN ('running','paused')) DESC,created DESC
                """,r=>
                {
                    var options=Decode<SketchOptions>(r.GetString(3));
                    if(blind) options=options with {Instructions=""};
                return new SketchBatchSummary(r.GetString(0),r.GetString(1),SketchReason(r.GetString(2),blind),
                        options,r.GetInt32(4),r.GetInt32(5),active==r.GetString(0),r.GetBoolean(6),r.GetInt32(7));
                },actor.Id,reviewSessionStart);
        }
        finally { reviewGate.Release(); }
        var cards=await db.Rows($"""
            SELECT s.id,s.batch_id,s.category,s.difficulty,s.audience,s.state,s.scope,s.revision,s.note,
                (row_number() OVER (PARTITION BY s.batch_id ORDER BY s.created,s.id))::int,
                {FreshSketch},s.card->>'answer'
            FROM sketches s JOIN sketch_batches b ON b.id=s.batch_id
            WHERE s.owner_id=$1 ORDER BY s.created DESC,s.id
            """,r=>
            {
                var batch=r.GetString(1);
                var eligible=r.GetBoolean(10);
                var approved=r.GetString(5)=="approved";
                var item=new JsonObject {
                    ["id"]=r.GetString(0),["batch"]=batch,["difficulty"]=r.GetInt32(3),
                    ["state"]=r.GetString(5),["scope"]=r.GetString(6),["revision"]=r.GetInt32(7),
                    ["ordinal"]=r.GetInt32(9),["eligible"]=eligible
                };
                if(!blind)
                {
                    item["answer"]=r.GetString(11);
                    item["category"]=r.GetString(2);
                    item["audience"]=r.GetString(4);
                    item["note"]=r.GetString(8);
                }
                return (batch,approved,eligible,item);
            },actor.Id);
        await tx.CommitAsync();
        var byBatch=cards.ToLookup(c=>c.batch);
        return new {
            batches=batches.Select(b=>b with {Approved=byBatch[b.Id].Count(c=>c.approved),
                Eligible=byBatch[b.Id].Count(c=>c.eligible)}),
            cards=cards.Select(c=>c.item),canPublish=actor.CanInvite,defaults=PlanCards.DefaultInstructions("sketch")};
    }

    private async Task<object> SketchDetail(Actor actor,string id)
    {
        await using var db=await pool.OpenConnectionAsync();
        var row=(await db.Rows("""
            SELECT card::text,model,revision,category,audience,note FROM sketches WHERE id=$1 AND owner_id=$2
            """,r=>new {card=Decode<Card>(r.GetString(0)),model=r.GetString(1),revision=r.GetInt32(2),
                category=r.GetString(3),audience=r.GetString(4),note=r.GetString(5)},
            id,actor.Id)).SingleOrDefault()??throw Fault.Denied();
        return new {id,row.model,row.revision,row.card.Answer,row.category,row.audience,row.note,
            row.card.Variants,review=row.card.Explanation,
            sketch=Sketch.Project(row.card.Ink!,17000,17000,false)};
    }

    private async Task<object> EditSketch(Actor actor,string id,SketchEdit input)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        // All review and worker paths lock the batch before touching its cards.
        var batch=await db.Scalar("""
            SELECT b.id FROM sketch_batches b JOIN sketches s ON s.batch_id=b.id
            WHERE s.id=$1 AND b.owner_id=$2 AND s.revision=$3 FOR UPDATE OF b
            """,id,actor.Id,input.Revision)??throw Changed();
        var row=(await db.Rows("""
            SELECT card::text,state,scope FROM sketches WHERE id=$1 AND owner_id=$2 AND revision=$3 FOR UPDATE
            """,r=>new {card=Decode<Card>(r.GetString(0)),state=r.GetString(1),scope=r.GetString(2)},
            id,actor.Id,input.Revision)).SingleOrDefault()??throw Changed();
        await CheckArchiveScope(db,actor,row.scope,input.Action=="approve");
        try
        {
            if(input.Action=="delete")
                await db.Exec("DELETE FROM sketches WHERE id=$1",id);
            else if(input.Action is "withdraw" or "redraw" or "stop")
            {
                if(input.Action=="withdraw" && row.state!="approved" || input.Action=="stop" && row.state!="redraw" ||
                   input.Action=="redraw" && row.state=="redraw") throw Changed();
                await db.Exec("UPDATE sketches SET state=$2,revision=revision+1,note='' WHERE id=$1",id,
                    input.Action=="redraw" ? "redraw" : "draft");
            }
            else
            {
                if(input.Action is not ("save" or "approve") || row.state=="redraw" ||
                   !SketchLabel(input.Answer) || !SketchLabel(input.Category) || !SketchLabel(input.Audience) ||
                   input.Difficulty is <1 or >3 || input.Variants is not {Length:<=8})
                    throw Fault.Invalid("Controlla soluzione, sinonimi, tema, pubblico e difficoltà.");
                var card=row.card;
                var validated=PlanCards.Parse("sketch",Encode(new {game="sketch",input.Answer,input.Variants,
                    card.Ink,review=card.Explanation}));
                card.Answer=validated.Answer;
                card.Variants=validated.Variants;
                await db.Exec("""
                    UPDATE sketches SET state=$2,revision=revision+1,card=$3::jsonb,answer_key=$4,
                        category=$5,difficulty=$6,audience=$7,note='' WHERE id=$1
                    """,id,input.Action=="approve"?"approved":"draft",Encode(card),PersonSheet.Key(card.Answer),
                    input.Category.Trim(),input.Difficulty,input.Audience.Trim());
            }
            await db.Exec("UPDATE sketch_batches SET review_revision=review_revision+1 WHERE id=$1",batch);
            if(row.state=="approved" && input.Action!="approve" &&
                await db.Scalar("SELECT id FROM sketches WHERE batch_id=$1 AND state='approved' LIMIT 1",batch)==null)
                await CommitBatchDecision(tx,actor.Id,batch,false);
            else await tx.CommitAsync();
        }
        catch(PostgresException e) when(e.SqlState==PostgresErrorCodes.UniqueViolation)
        { throw new Fault(409,"Soluzione già presente nell’archivio."); }
        catch(InvalidOperationException) { throw Fault.Invalid("Controlla la soluzione e i sinonimi. Devono essere brevi e distinti."); }
        return new {saved=true};
    }
}
