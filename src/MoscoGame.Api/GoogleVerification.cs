using System.Net.Sockets;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    internal sealed record VerificationInput(string Action, int? X=null, int? Y=null, int? Frame=null);
    private sealed record VerificationView(string State, string? Image=null, int? Frame=null, int? Seconds=null);

    private async Task<object> VerifyGoogle(Actor actor,string id,VerificationInput input,CancellationToken ct)
    {
        if (!GoogleImagesEnabled || actor.Role!="user") throw Fault.Denied();
        if (input.Action is not ("open" or "frame" or "click" or "up" or "down" or "close") ||
            input.Action=="click" && (input.X is null or <0 or >=480 || input.Y is null or <0 or >=740) ||
            input.Action is ("click" or "up" or "down") && input.Frame is null or <=0)
            throw Fault.Invalid("Comando di verifica non valido.");

        const string allowed="""
            SELECT id FROM person_batches
            WHERE owner_id=$1 AND id=$2 AND state='paused' AND google_check
            """;
        await using (var db=await pool.OpenConnectionAsync(ct))
            if (await db.Scalar(allowed,actor.Id,id)==null) throw Fault.Denied();
        VerificationView view;
        try
        {
            view=await FaceRequest<VerificationView>(new {batch=id,input.Action,input.X,input.Y,input.Frame},13,ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is SocketException or IOException or InvalidOperationException or JsonException or OperationCanceledException)
        {
            throw new Fault(503,"La verifica non risponde. Riaprila dalla regia.");
        }
        await using var check=await pool.OpenConnectionAsync(ct);
        if (view.State is "verified" or "expired" or "closed")
        {
            var reason=view.State=="verified"
                ? "Google ha mostrato i risultati. Riprova le foto mancanti per continuare."
                : "Verifica conclusa senza conferma. Puoi usare Wikipedia e Commons o riprovare al termine della sospensione di Google.";
            if (await check.Exec("""
                UPDATE person_batches SET google_check=false,reason=$3
                WHERE owner_id=$1 AND id=$2 AND state='paused' AND google_check
                """,actor.Id,id,reason)!=1) throw Changed();
        }
        else if (await check.Scalar(allowed,actor.Id,id)==null) throw Changed();
        if (view.State=="waiting" && view.Frame is >0 && view.Image is {Length:>0 and <=800000} &&
            view.Image.StartsWith("/9j/",StringComparison.Ordinal)) return view;
        return new {state=view.State is "verified" or "expired" or "closed" or "loading" or "consent" or "busy"
            ? view.State : "unavailable"};
    }
}
