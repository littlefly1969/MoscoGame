using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    internal record QueueEdit(int Revision,JsonElement? Options=null);

    private static void MapQueue(WebApplication app)
    {
        MapQueueReview(app);
        var g=app.MapGroup("/api/queue");
        g.MapGet("",async (Identity auth,HttpContext c,Rooms r)=>
            await r.QueueList(await auth.Authenticate(c)));
        g.MapPost("/{action}",async (Identity auth,HttpContext c,Rooms r,string action)=>
            await r.ControlQueue(await auth.Authenticate(c),action));
        g.MapPost("/{id}/{action}",async (Identity auth,HttpContext c,Rooms r,string id,string action,QueueEdit body)=>
            await r.ChangeBatch(await auth.Authenticate(c),id,action,body.Revision,options:body.Options));
    }

    // One lock per owner, shared by every archive. Always take it before batch
    // locks and release it before generation, photo retrieval or any remote call.
    private static Task LockQueue(NpgsqlConnection db,string owner)=>
        db.Exec("SELECT pg_advisory_xact_lock(46732496,hashtext($1))",owner);

    // Only these constants are interpolated as SQL identifiers. Prepared and
    // sketch batches have separate optimistic revisions for review and generation.
    private record BatchStore(string Table,string Revision,string Generation)
    {
        internal string Invalidate=>Generation==Revision ? $"{Revision}={Revision}+1"
            : $"{Revision}={Revision}+1,{Generation}={Generation}+1";
    }

    private static BatchStore StoreFor(string kind)=>kind switch
    {
        "people"=>new("person_batches","generation","generation"),
        "sketch"=>new("sketch_batches","review_revision","revision"),
        _=>new("prepared_batches","revision","generation")
    };

    private async Task<object> QueueList(Actor actor)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        var controls=(await db.Rows("""
            SELECT paused,reason,retry_at FROM generation_controls WHERE owner_id=$1
            """,r=>new {paused=r.GetBoolean(0),reason=r.GetString(1),
                retryAt=r.IsDBNull(2)?(DateTime?)null:r.GetDateTime(2)},actor.Id)).SingleOrDefault();
        var batches=await db.Rows("""
            SELECT id,kind,state,reason,options::text,target,produced,attempts,revision,wave,created,approved,
                NOT started AND state IN ('queued','paused'),
                NOT bool_or(state IN ('queued','running','paused')) OVER(PARTITION BY wave),
                (SELECT last_rejection FROM prepared_batches p WHERE p.id=generation_queue.id),
                (SELECT stats::text FROM generation_stats s WHERE s.batch_id=generation_queue.id)
            FROM generation_queue WHERE owner_id=$1 ORDER BY queue_order
            """,r=>new {
                id=r.GetString(0),kind=r.GetString(1),state=r.GetString(2),
                reason=r.GetString(1)=="sketch"?SketchReason(r.GetString(3),false):r.GetString(3),
                options=Decode<JsonElement>(r.GetString(4)),target=r.GetInt32(5),produced=r.GetInt32(6),
                attempts=r.GetInt32(7),revision=r.GetInt32(8),wave=r.GetString(9),created=r.GetDateTime(10),
                approved=r.GetInt32(11),editable=r.GetBoolean(12),ready=r.GetBoolean(13),lastRejection=r.IsDBNull(14)?null:r.GetString(14),
                stats=r.IsDBNull(15)?null:Decode<GenerationStats>(r.GetString(15))
            },actor.Id);
        await tx.CommitAsync();
        return new {paused=controls?.paused??false,reason=controls?.reason??"",retryAt=controls?.retryAt,
            canPublish=actor.CanInvite,batches};
    }

    private async Task<object> QueueBatch(Actor actor,string kind,string options,int target)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        await LockQueue(db,actor.Id);
        var result=await Enqueue(db,actor.Id,kind,options,target);
        await tx.CommitAsync();
        return result;
    }

    private static async Task<object> Enqueue(NpgsqlConnection db,string owner,string kind,string options,int target)
    {
        // Old text-only batches remain readable, editable and resumable.
        // Creating or duplicating a person batch now requires photo review.
        if(kind=="person") throw Fault.Invalid("Per Indovina chi sono e Morphing crea un lotto in Personaggi con foto.");
        var id=Identity.Id();
        var wave=await db.Scalar("""
            SELECT wave FROM generation_queue WHERE owner_id=$1 AND state IN ('running','queued','paused')
            ORDER BY queue_order LIMIT 1
            """,owner)??id;
        if(kind is "people" or "sketch")
            await db.Exec($"""
                INSERT INTO {StoreFor(kind).Table}(id,owner_id,options,target,wave) VALUES($1,$2,$3::jsonb,$4,$5)
                """,id,owner,options,target,wave);
        else
            await db.Exec("""
                INSERT INTO prepared_batches(id,owner_id,options,target,wave,kind) VALUES($1,$2,$3::jsonb,$4,$5,$6)
                """,id,owner,options,target,wave,kind);
        await AdvanceQueue(db,owner);
        return new {id,wave};
    }

    // The head is promoted in the same transaction that finishes, cancels or
    // pauses its predecessor. No worker can observe a gap or claim a second head.
    private static async Task AdvanceQueue(NpgsqlConnection db,string owner)
    {
        var next=(await db.Rows("""
            SELECT id,kind FROM generation_queue WHERE owner_id=$1 AND state='queued'
                AND NOT EXISTS(SELECT 1 FROM generation_controls WHERE owner_id=$1 AND paused)
                AND NOT EXISTS(SELECT 1 FROM generation_queue WHERE owner_id=$1 AND state='running')
            ORDER BY queue_order LIMIT 1
            """,r=>new {id=r.GetString(0),kind=r.GetString(1)},owner)).SingleOrDefault();
        if(next==null) return;
        var store=StoreFor(next.kind);
        await db.Exec($"""
            UPDATE {store.Table} SET state='running',started=true,turn_at=now(),{store.Invalidate}
            WHERE owner_id=$1 AND id=$2 AND state='queued'
            """,owner,next.id);
    }

    private static (string Json,int Target) ValidOptions(Actor actor,string kind,string raw)
    {
        try
        {
            if(kind=="people")
            {
                var people=Decode<BatchOptions>(raw);
                people.Validate(actor);
                return (Encode(people),people.Target);
            }
            if(kind=="sketch")
            {
                var sketch=Decode<SketchOptions>(raw);
                sketch.Validate(actor);
                return (Encode(sketch),sketch.Target);
            }
            var prep=Decode<PrepOptions>(raw);
            prep.Validate(actor,kind);
            return (Encode(prep with {Deck=prep.Deck.Trim()}),prep.Target);
        }
        catch(JsonException) { throw Fault.Invalid("Opzioni del lotto non valide."); }
    }

    private async Task<object> ChangeBatch(Actor actor,string id,string action,int? revision,
        string? kind=null,JsonElement? options=null)
    {
        if(kind!=null && action is not ("resume" or "pause" or "cancel"))
            throw Fault.Invalid("Comando non valido.");
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        await LockQueue(db,actor.Id);
        var batch=(await db.Rows("""
            SELECT kind,state,options::text,revision,queue_order,started FROM generation_queue
            WHERE owner_id=$1 AND id=$2
            """,r=>new {kind=r.GetString(0),state=r.GetString(1),options=r.GetString(2),
                revision=r.GetInt32(3),position=r.GetInt64(4),started=r.GetBoolean(5)},actor.Id,id))
            .SingleOrDefault()??throw Changed();
        if(kind!=null && kind!=batch.kind || revision!=null && batch.revision!=revision) throw Changed();
        var store=StoreFor(batch.kind);
        if(await db.Scalar($"""
            SELECT id FROM {store.Table} WHERE owner_id=$1 AND id=$2 AND {store.Revision}=$3 FOR UPDATE
            """,actor.Id,id,batch.revision)==null) throw Changed();
        var editable=!batch.started && batch.state is "queued" or "paused";
        switch(action)
        {
            case "duplicate":
                var copy=ValidOptions(actor,batch.kind,batch.options);
                var result=await Enqueue(db,actor.Id,batch.kind,copy.Json,copy.Target);
                await tx.CommitAsync();
                return result;
            case "edit":
                if(!editable) throw Changed();
                if(options is not {ValueKind:JsonValueKind.Object} input) throw Fault.Invalid("Opzioni mancanti.");
                var edit=ValidOptions(actor,batch.kind,input.GetRawText());
                await db.Exec($"""
                    UPDATE {store.Table} SET options=$2::jsonb,target=$3,{store.Invalidate} WHERE id=$1
                    """,id,edit.Json,edit.Target);
                break;
            case "delete":
                if(!editable) throw Changed();
                await db.Exec($"DELETE FROM {store.Table} WHERE id=$1",id);
                break;
            case "up" or "down":
                if(!editable) throw Changed();
                var direction=action=="up"?"<":">";
                var order=action=="up"?"DESC":"ASC";
                var neighbor=(await db.Rows($"""
                    SELECT id,kind,queue_order FROM generation_queue
                    WHERE owner_id=$1 AND NOT started AND state IN ('queued','paused') AND queue_order{direction}$2
                    ORDER BY queue_order {order} LIMIT 1
                    """,r=>new {id=r.GetString(0),kind=r.GetString(1),position=r.GetInt64(2)},actor.Id,batch.position))
                    .SingleOrDefault()??throw Changed();
                var other=StoreFor(neighbor.kind);
                await db.Exec($"UPDATE {other.Table} SET queue_order=$2,{other.Invalidate} WHERE id=$1",neighbor.id,batch.position);
                await db.Exec($"UPDATE {store.Table} SET queue_order=$2,{store.Invalidate} WHERE id=$1",id,neighbor.position);
                break;
            case "pause" or "resume" or "cancel":
                var state=action switch
                {
                    "pause" when batch.state is "queued" or "running"=>"paused",
                    "resume" when batch.state is "paused" or "partial"=>"queued",
                    "cancel" when batch.state is "queued" or "paused" or "running" or "partial"=>"cancelled",
                    _=>throw Changed()
                };
                if(action=="resume") ValidOptions(actor,batch.kind,batch.options);
                await db.Exec($"""
                    UPDATE {store.Table} SET state=$2,reason='',attempts=0,{store.Invalidate} WHERE id=$1
                    """,id,state);
                if(state=="cancelled") await StopPendingEdits(db,actor.Id,[id]);
                if(action=="resume" && batch.kind=="people") await FinishPeople(db,actor.Id,id);
                if(action=="resume" && batch.kind is ("quiz" or "guillotine") && batch.state=="partial")
                    // Keep the spent subjects for deduplication, but replace a
                    // stalled plan even when this batch predates recovery.
                    await db.Exec("UPDATE editorial_plans SET remaining='{}' WHERE batch_id=$1",id);
                // Only an explicit resume of the owner-blocking job lifts its automatic pause.
                if(action=="resume") await db.Exec("""
                    DELETE FROM generation_controls WHERE owner_id=$1 AND blocked_id=$2 AND reason<>''
                    """,actor.Id,id);
                break;
            default: throw Fault.Invalid("Comando non valido.");
        }
        await AdvanceQueue(db,actor.Id);
        var current=await db.Scalar($"SELECT state FROM {store.Table} WHERE id=$1",id);
        await tx.CommitAsync();
        return new {id,state=current,deleted=current==null};
    }

    private static async Task StopPendingEdits(NpgsqlConnection db,string owner,string[] ids)
    {
        await db.Exec("""
            UPDATE sketches s SET state='draft',revision=s.revision+1,note=''
            FROM sketch_batches b WHERE b.owner_id=$1 AND b.id=s.batch_id AND b.state='cancelled' AND s.state='redraw'
                AND b.id=ANY($2)
            """,owner,ids);
        await db.Exec("""
            UPDATE person_drafts d SET state='missing',revision=d.revision+1,note='Ricerca foto annullata.'
            FROM person_batches b WHERE b.owner_id=$1 AND b.id=d.batch_id AND b.state='cancelled' AND d.state='search'
                AND b.id=ANY($2)
            """,owner,ids);
    }

    private async Task<object> ControlQueue(Actor actor,string action)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        await LockQueue(db,actor.Id);
        if(action=="resume") await ResumeQueue(db,actor.Id,false);
        else if(action is "pause" or "cancel")
        {
            if(action=="pause")
                await db.Exec("""
                    INSERT INTO generation_controls(owner_id,paused) VALUES($1,true)
                    ON CONFLICT(owner_id) DO UPDATE SET paused=true,reason='',retry_at=NULL
                    """,actor.Id);
            else await db.Exec("DELETE FROM generation_controls WHERE owner_id=$1",actor.Id);
            List<string> cancelled=[];
            foreach(var kind in new[]{"people","sketch","prepared"})
            {
                var store=StoreFor(kind);
                var changed=await db.Rows($"""
                    UPDATE {store.Table} SET state=CASE WHEN $2 THEN 'cancelled' ELSE 'queued' END,{store.Invalidate}
                    WHERE owner_id=$1 AND (state='running' OR ($2 AND state IN ('queued','paused','partial'))) RETURNING id
                    """,r=>r.GetString(0),actor.Id,action=="cancel");
                if(action=="cancel") cancelled.AddRange(changed);
            }
            if(cancelled.Count>0) await StopPendingEdits(db,actor.Id,cancelled.ToArray());
        }
        else throw Fault.Invalid("Comando non valido.");
        await tx.CommitAsync();
        return new {paused=action=="pause"};
    }
}
