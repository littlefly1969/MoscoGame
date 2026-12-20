using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    // A provider-wide failure holds this owner's entire queue. A bad card,
    // unsupported model or invalid batch is local and never blocks its successors.
    private static int? RetryMinutes(Exception error)
    {
        if(error is HttpRequestException or TimeoutException or OperationCanceledException) return 1;
        if(error is not Fault failure) return null;
        var report=failure.Report;
        if(failure.Status==429 || report?.Reason=="quota" || report?.HttpStatus==429 ||
            report?.ProviderCode is "rate_limit_exceeded" or "insufficient_quota"
                or "subscription_sharing_usage_limit_exceeded") return 15;
        if(report?.Reason is "login" or "access" || failure.Status==401 ||
            failure.Message=="Profilo ChatGPT non collegato.") return 0;
        if(report?.Reason is "timeout" or "network" or "stream_html" or "stream_empty" or "stream_error" ||
            report?.HttpStatus is 408 or >=500 || report==null && failure.Status is 408 or >=500) return 1;
        return null;
    }

    private async Task FailBatch(string owner,string id,string kind,int generation,Exception error,
        CancellationToken ct,string? diagnostic=null)
    {
        // A live turn or a stale, still finishing connector call has priority.
        if(error is Fault {Status:409,Report:null}) return;
        var delay=RetryMinutes(error);
        var reason=diagnostic??(error is Fault fault?fault.Message:"Preparazione interrotta. Verifica il lotto e riprova.");
        var retry=error is Fault f && f.Report?.CanReplace()==true;
        // A valid drawing at the wrong fixed level never leaves the connector.
        // Use the same bounded budget as a mixed drawing in a closed band.
        var miss=kind=="sketch" && retry && error is Fault {Report:{Reason:"rejected",Counts:{} counts} report}
            && counts.Valid(1,0) && counts.Reasons.ContainsKey("level") ? report : null;
        if(miss!=null) reason="sketch:level";
        var store=StoreFor(kind);
        await using var db=await pool.OpenConnectionAsync(ct);
        await using var tx=await db.BeginTransactionAsync(ct);
        await LockQueue(db,owner);
        var state=await db.Scalar($"""
            UPDATE {store.Table} SET reason=$4,{store.Invalidate},attempts=attempts+CASE WHEN $5 THEN 1 ELSE 0 END,
                turn_at=now(),state=CASE WHEN $6 THEN 'paused' WHEN $5 AND attempts+1<$7 THEN 'running' ELSE 'partial' END
            WHERE owner_id=$1 AND id=$2 AND {store.Generation}=$3 AND state='running' RETURNING state
            """,owner,id,generation,reason,retry,delay.HasValue,miss!=null?SketchLevelAttempts:3);
        // Never install a delayed retry for a job cancelled or changed mid-flight.
        if(state==null) return;
        if(miss!=null) await RecordGroup(db,id,miss.Model,miss,0,0,0,SketchReason(reason,false),1);
        if(delay is int minutes)
        {
            await db.Exec("""
                INSERT INTO generation_controls(owner_id,paused,blocked_id,reason,failures,retry_at)
                VALUES($1,true,$2,$3,1,CASE WHEN $4>0 THEN now()+$4*interval '1 minute' END)
                ON CONFLICT(owner_id) DO UPDATE SET paused=true,blocked_id=$2,reason=$3,
                    failures=generation_controls.failures+1,
                    retry_at=CASE WHEN $4>0 THEN now()+interval '1 minute'*
                        least(360,$4*power(2,least(9,generation_controls.failures))) END
                """,owner,id,reason,minutes);
        }
        else await QueueProgress(db,owner,state!="running");
        await tx.CommitAsync(ct);
    }

    private static async Task QueueProgress(NpgsqlConnection db,string owner,bool finished)
    {
        await db.Exec("DELETE FROM generation_controls WHERE owner_id=$1 AND NOT paused",owner);
        if(finished) await AdvanceQueue(db,owner);
    }

    private static async Task ResumeQueue(NpgsqlConnection db,string owner,bool automatic)
    {
        var blocked=await db.Scalar("""
            UPDATE generation_controls SET paused=false,retry_at=NULL,reason=''
            WHERE owner_id=$1 AND paused AND (NOT $2 OR retry_at<=now()) RETURNING blocked_id
            """,owner,automatic);
        if(blocked==null) return;
        if(blocked!="")
        {
            var kind=await db.Scalar("SELECT kind FROM generation_queue WHERE owner_id=$1 AND id=$2",owner,blocked);
            if(kind!=null)
            {
                var store=StoreFor(kind);
                await db.Exec($"""
                    UPDATE {store.Table} SET state='queued',reason='',{store.Invalidate}
                    WHERE owner_id=$1 AND id=$2 AND state='paused'
                    """,owner,blocked);
            }
        }
        if(!automatic) await db.Exec("DELETE FROM generation_controls WHERE owner_id=$1",owner);
        await AdvanceQueue(db,owner);
    }

    // One existing timer services persisted retry dates for all three workers.
    // Re-check the deadline under the owner lock in case of a manual pause.
    private static async Task RetryQueues(NpgsqlConnection db,CancellationToken ct)
    {
        var owners=await db.Rows("""
            SELECT owner_id FROM generation_controls WHERE paused AND retry_at<=now() ORDER BY retry_at LIMIT 20
            """,r=>r.GetString(0));
        foreach(var owner in owners)
        {
            await using var tx=await db.BeginTransactionAsync(ct);
            await LockQueue(db,owner);
            await ResumeQueue(db,owner,true);
            await tx.CommitAsync(ct);
        }
    }
}
