namespace MoscoGame.Api;

public sealed partial class ChatLink
{
    // One in-flight call per personal subscription, including the built-in
    // connector. A queued live round goes first at the next call boundary.
    private sealed class Lane
    {
        internal bool Active;
        internal bool Live;
        internal int Waiting;
        internal TaskCompletionSource Pulse=new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly Dictionary<string,Lane> lanes=[];
    private sealed class Permit(Action release):IDisposable
    {
        public void Dispose()=>release();
    }

    private async Task<IDisposable> TakeTurn(string owner,bool background,CancellationToken ct)
    {
        Lane lane;
        lock(gate)
        {
            if(!lanes.TryGetValue(owner,out lane!)) lanes.Add(owner,lane=new Lane());
            if(!background && lane.Live) throw new Fault(409,"È già in corso una generazione interattiva.");
            if(!background) lane.Live=true;
            lane.Waiting++;
        }
        void Signal(bool acquired)
        {
            lock(gate)
            {
                if(acquired) lane.Active=false;
                else lane.Waiting--;
                if(!background) lane.Live=false;
                lane.Pulse.TrySetResult();
                lane.Pulse=new(TaskCreationOptions.RunContinuationsAsynchronously);
                if(!lane.Active && lane.Waiting==0) lanes.Remove(owner);
            }
        }
        try
        {
            while(true)
            {
                ct.ThrowIfCancellationRequested();
                Task wake;
                lock(gate)
                {
                    if(!lane.Active && (!background || !lane.Live))
                    {
                        lane.Active=true;
                        lane.Waiting--;
                        return new Permit(()=>Signal(true));
                    }
                    wake=lane.Pulse.Task;
                }
                await wake.WaitAsync(ct);
            }
        }
        catch { Signal(false); throw; }
    }

    // Embedded connector ships with this server. PCs explicitly advertise
    // support so a previous installation can still finish legacy batches.
    internal async Task<bool> SupportsDirect(Actor actor)
    {
        var digest=await Digest(actor);
        if(IsServer(digest)) return true;
        lock(gate) return digest!=null && slots.TryGetValue(digest,out var slot) && slot.Direct;
    }

    internal async Task<bool> SupportsEditorial(Actor actor)
    {
        var digest=await Digest(actor);
        if(IsServer(digest)) return true;
        lock(gate) return digest!=null && slots.TryGetValue(digest,out var slot) && slot.Editorial;
    }
}
