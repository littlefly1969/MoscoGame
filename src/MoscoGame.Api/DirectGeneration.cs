using MoscoGame.Cards;
using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    // Allocate guidance in proportion to what is still missing, rounding the
    // largest remainders first. The reviewer's actual levels determine storage.
    internal static int[] GroupTargets(int[] open,int count)
    {
        int left=open.Sum();
        if(count<1 || left<1) throw new InvalidOperationException("Lotto già completato.");
        var result=open.Select(n=>n*count/left).ToArray();
        foreach(var i in Enumerable.Range(0,3).OrderByDescending(i=>open[i]*count%left)
            .Take(count-result.Sum())) result[i]++;
        return result;
    }

    private async Task<int[]> OpenBands(string batch,int target,int[]? mix,bool faces)
    {
        var open=LevelTargets(target,mix);
        await using var db=await pool.OpenConnectionAsync();
        var query=faces
            ? "SELECT (sheet->>'difficulty')::int FROM person_drafts WHERE batch_id=$1 AND state<>'rejected'"
            : "SELECT difficulty FROM sketches WHERE batch_id=$1";
        foreach(var level in await db.Rows(query,r=>r.GetInt32(0),batch))
        {
            int band=faces ? FaceBand(level) : level-1;
            if(open[band]>0) open[band]--;
        }
        return open;
    }

    private static int FaceBand(int level) => level<=2 ? 0 : level==3 ? 1 : 2;

    private async Task<EditorialRequest> DirectRequest(Actor owner,string batch,string game,int left,
        int attempts,int[]? open,string[] recent,int face=0)
    {
        // Shrink a stalled group, especially for slower models and narrow themes.
        int max=EditorialRequest.GroupSize(game);
        int count=Math.Min(left,attempts>=2 ? Math.Max(1,max/2) : max);
        // When the last slot proves difficult, give the reviewer alternatives.
        if(attempts>0 && PlanCards.IsTextGame(game)) count=Math.Max(count,Math.Min(3,max));
        await using var db=await pool.OpenConnectionAsync();
        var archive=await ArchiveMemory(db,owner.Id,game);
        var previous=await db.Rows("SELECT unnest(spent) FROM editorial_plans WHERE batch_id=$1",
            r=>r.GetString(0),batch);
        var memory=recent.Concat(archive).Concat(previous).Select(entry=>
        {
            var text=game is "guillotine" or "words" or "mime" or "draw" or "person" or "lips" or "discover"
                ? entry.Split('|')[^1] : entry;
            return Compact(text);
        }).Where(x=>x.Any(char.IsLetterOrDigit)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(EditorialRequest.MaxMemory).ToArray();
        return new(memory,[],Count:count,Attempt:attempts,FaceDifficulty:face)
            {Direct=true,Targets=open==null?null:GroupTargets(open,count)};
    }

    private sealed record GenerationStats(int Proposed,int Saved,int Corrected,int Groups,
        Dictionary<string,int> Reasons,string Model,string? ResponseModel,string? Effort,string LastRejection);

    // Called only inside the same locked transaction as the cards. Never store
    // the provider's text, any answer, or a connector-supplied reason label.
    private static async Task RecordGroup(NpgsqlConnection db,string batch,string model,PlanReport? report,
        int delivered,int added,int full,string last,int limit)
    {
        var existing=await db.Scalar("SELECT stats::text FROM generation_stats WHERE batch_id=$1",batch);
        var old=existing==null ? new GenerationStats(0,0,0,0,new(),"",null,null,"") :
            Decode<GenerationStats>(existing);
        var counts=report?.Counts is {} tally && tally.Valid(limit,delivered) ? tally : null;
        var reasons=old.Reasons;
        void Increment(string key,int amount)
        {
            if(amount>0) reasons[key]=reasons.GetValueOrDefault(key)+amount;
        }
        if(counts!=null)
            foreach(var pair in counts.Reasons) Increment(pair.Key,pair.Value);
        Increment("full",full);
        Increment("duplicate",delivered-added-full);
        // Missing/malformed model responses are not invented proposals.
        var stats=new GenerationStats(old.Proposed+(counts?.Proposed??delivered),old.Saved+added,
            old.Corrected+(counts?.Corrected??0),old.Groups+1,reasons,
            PlanReport.ModelName(model)?model:old.Model,
            PlanReport.ModelName(report?.ResponseModel)?report!.ResponseModel:null,
            PlanReport.KnownEffort(report?.Effort)?report!.Effort:null,
            last.Length==0?old.LastRejection:last);
        await db.Exec("""
            INSERT INTO generation_stats(batch_id,stats) VALUES($1,$2::jsonb)
            ON CONFLICT(batch_id) DO UPDATE SET stats=excluded.stats
            """,batch,Encode(stats));
    }
}
