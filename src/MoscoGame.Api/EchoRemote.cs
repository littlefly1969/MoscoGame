using Npgsql;

namespace MoscoGame.Api;

// Manual transport only. No path from Engine, game events, cards or a text prompt.
internal static class EchoRemote
{
    internal sealed record Register(string Name);
    internal sealed record Assign(string RoomId);
    internal sealed record Command(string Action);
    internal sealed record Receipt(string RequestId,bool Accepted);
    private sealed record Work(string RequestId,string Action);
    private sealed class Channel
    {
        internal TaskCompletionSource<Work>? Listening;
        internal TaskCompletionSource<bool>? Result;
        internal string? Request;
    }
    private static readonly Lock Gate=new();
    private static readonly Dictionary<string,Channel> Channels=[];

    private static string Key(HttpContext ctx)
    {
        var header=ctx.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ",StringComparison.Ordinal) || header.Length!=50)
            throw Fault.Unauthorized();
        return Identity.Hash(header[7..]);
    }

    private static async Task<string> Authenticate(NpgsqlDataSource pool,HttpContext ctx)
    {
        await using var db=await pool.OpenConnectionAsync(ctx.RequestAborted);
        return await db.Scalar("SELECT id FROM echo_remotes WHERE digest=$1 AND expires IS NULL",Key(ctx))
            ?? throw Fault.Unauthorized();
    }

    private static bool Online(string id)
    {
        lock(Gate) return Channels.TryGetValue(id,out var ch) && (ch.Listening!=null || ch.Result!=null);
    }

    private static async Task<object> Listen(string id,CancellationToken ct)
    {
        var waiting=new TaskCompletionSource<Work>(TaskCreationOptions.RunContinuationsAsynchronously);
        Channel channel;
        lock(Gate)
        {
            if (!Channels.TryGetValue(id,out var found)) Channels[id]=found=new();
            channel=found;
            if (channel.Listening!=null || channel.Result!=null) throw new Fault(409,"Telecomando occupato.");
            channel.Listening=waiting;
        }
        try
        {
            var job=await waiting.Task.WaitAsync(TimeSpan.FromSeconds(15),ct);
            return new {job};
        }
        catch (TimeoutException) { return new {job=(Work?)null}; }
        finally
        {
            lock(Gate)
            {
                if (channel.Listening==waiting) channel.Listening=null;
                if (channel.Result==null && channel.Listening==null && Channels.GetValueOrDefault(id)==channel)
                    Channels.Remove(id);
            }
        }
    }

    private static async Task<object> Send(string id,Command input,CancellationToken ct)
    {
        if (input.Action is not ("play" or "pause" or "next" or "previous"))
            throw Fault.Invalid("Comando audio non valido.");
        var response=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Channel channel;
        lock(Gate)
        {
            if (!Channels.TryGetValue(id,out var current) || current.Listening==null || current.Result!=null)
                throw new Fault(409,"Echo non disponibile o occupato. Aggiorna lo stato.");
            channel=current;
            channel.Result=response;
            channel.Request=Identity.Id();
            channel.Listening.TrySetResult(new(channel.Request,input.Action));
            channel.Listening=null;
        }
        try
        {
            var accepted=await response.Task.WaitAsync(TimeSpan.FromSeconds(9),ct);
            if (!accepted) throw new Fault(503,"Comando non confermato. Controlla l’Echo.");
            return new {accepted};
        }
        catch(TimeoutException) { throw new Fault(504,"Esito sconosciuto. Controlla l’Echo prima di riprovare."); }
        finally
        {
            lock(Gate)
                if (channel.Result==response && Channels.GetValueOrDefault(id)==channel) Channels.Remove(id);
        }
    }

    internal static void Map(WebApplication app)
    {
        app.MapGet("/api/echo",async (HttpContext c,Identity auth,NpgsqlDataSource pool)=>{
            var owner=await auth.Authenticate(c);
            await using var db=await pool.OpenConnectionAsync();
            return await db.Rows("""
                SELECT id,name,coalesce(room_id,''),expires IS NOT NULL,coalesce(expires<=now(),false)
                FROM echo_remotes WHERE owner_id=$1 ORDER BY name
                """,r=>new {id=r.GetString(0),name=r.GetString(1),roomId=r.GetString(2),
                    pending=r.GetBoolean(3),expired=r.GetBoolean(4),online=Online(r.GetString(0))},owner.Id);
        });
        app.MapPost("/api/echo",async (Register input,HttpContext c,Identity auth,NpgsqlDataSource pool)=>{
            var owner=await auth.Authenticate(c);
            var name=input.Name?.Trim()??"";
            if (name.Length is <1 or >32 || name.Any(char.IsControl)) throw Fault.Invalid("Nome Echo non valido.");
            var id=Identity.Id();
            var token=Identity.Secret();
            await using var db=await pool.OpenConnectionAsync();
            await using var tx=await db.BeginTransactionAsync();
            await db.Exec("SELECT id FROM accounts WHERE id=$1 FOR UPDATE",owner.Id);
            if (await db.Exec("""
                INSERT INTO echo_remotes(id,owner_id,name,digest,expires)
                SELECT $1,$2,$3,$4,now()+interval '10 minutes'
                WHERE (SELECT count(*) FROM echo_remotes WHERE owner_id=$2)<16 ON CONFLICT DO NOTHING
                """,id,owner.Id,name,Identity.Hash(token))!=1)
                throw new Fault(409,"Nome già usato o limite di Echo raggiunto.");
            await tx.CommitAsync();
            return new {id,token};
        });
        app.MapPost("/api/echo/identify",async (HttpContext c,NpgsqlDataSource pool)=>{
            await using var db=await pool.OpenConnectionAsync();
            var rows=await db.Rows("""
                SELECT a.name,e.name FROM echo_remotes e JOIN accounts a ON e.owner_id=a.id
                WHERE e.digest=$1 AND e.expires>now()
                """,r=>new {owner=r.GetString(0),name=r.GetString(1)},Key(c));
            return rows.SingleOrDefault()??throw Fault.Unauthorized();
        });
        app.MapPost("/api/echo/activate",async (HttpContext c,NpgsqlDataSource pool)=>{
            var token=Identity.Secret();
            await using var db=await pool.OpenConnectionAsync();
            if (await db.Exec("UPDATE echo_remotes SET digest=$1,expires=NULL WHERE digest=$2 AND expires>now()",
                Identity.Hash(token),Key(c))!=1) throw Fault.Unauthorized();
            return new {token};
        });
        app.MapPost("/api/echo/listen",async (HttpContext c,NpgsqlDataSource pool)=>
            await Listen(await Authenticate(pool,c),c.RequestAborted));
        app.MapPost("/api/echo/ack",async (Receipt input,HttpContext c,NpgsqlDataSource pool)=>{
            var id=await Authenticate(pool,c);
            lock(Gate)
            {
                if (!Channels.TryGetValue(id,out var ch) || ch.Request!=input.RequestId || ch.Result==null)
                    throw Fault.Stale();
                Channels.Remove(id);
                ch.Result.TrySetResult(input.Accepted);
            }
            return new {ok=true};
        });
        app.MapPost("/api/echo/{id}/command",async (string id,Command input,HttpContext c,Identity auth,NpgsqlDataSource pool)=>{
            var owner=await auth.Authenticate(c);
            await using (var db=await pool.OpenConnectionAsync())
                if (await db.Scalar("SELECT id FROM echo_remotes WHERE id=$1 AND owner_id=$2 AND expires IS NULL",
                    id,owner.Id)==null) throw Fault.Denied();
            return await Send(id,input,c.RequestAborted);
        });
        app.MapPost("/api/echo/{id}/assign",async (string id,Assign input,HttpContext c,Identity auth,NpgsqlDataSource pool)=>{
            var owner=await auth.Authenticate(c);
            await using var db=await pool.OpenConnectionAsync();
            if (await db.Exec("""
                UPDATE echo_remotes SET room_id=NULLIF($1,'') WHERE owner_id=$2 AND id=$3 AND expires IS NULL
                AND ($1='' OR EXISTS (SELECT 1 FROM rooms WHERE id=$1 AND owner_id=$2))
                """,input.RoomId??"",owner.Id,id)!=1) throw Fault.Denied();
            return new {ok=true};
        });
        app.MapPost("/api/echo/{id}/revoke",async (string id,HttpContext c,Identity auth,NpgsqlDataSource pool)=>{
            var owner=await auth.Authenticate(c);
            await using var db=await pool.OpenConnectionAsync();
            if (await db.Exec("DELETE FROM echo_remotes WHERE id=$1 AND owner_id=$2",id,owner.Id)!=1)
                throw Fault.Denied();
            lock(Gate)
            {
                if (Channels.Remove(id,out var ch))
                {
                    ch.Listening?.TrySetException(Fault.Unauthorized());
                    ch.Result?.TrySetResult(false);
                }
            }
            return new {revoked=true};
        });
    }
}
