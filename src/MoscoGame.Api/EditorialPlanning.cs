using MoscoGame.Cards;
using Npgsql;
using System.Globalization;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private static void CheckEditorial(int[]? mix,string country)
    {
        if(country!="Italia" || mix!=null && (mix.Length!=3 || mix.Any(x=>x is <0 or >100) || mix.Sum()!=100))
            throw Fault.Invalid("Seleziona Italia e tre percentuali di difficoltà per un totale di 100.");
    }

    // Largest remainders give exactly the requested total, also for short batches.
    internal static int[] LevelTargets(int target,int[]? mix)
    {
        mix??=[40,45,15];
        var slots=mix.Select(percent=>target*percent/100).ToArray();
        foreach(var i in Enumerable.Range(0,3).OrderByDescending(i=>target*mix[i]%100).Take(target-slots.Sum()))
            slots[i]++;
        return slots;
    }

    internal static (int Level,int Left) Segment(int target,int produced,int difficulty,int[]? mix)
    {
        if(difficulty>0) return (difficulty,target-produced);
        var slots=LevelTargets(target,mix);
        for(int i=0;i<slots.Length;i++)
        {
            if(produced<slots[i]) return (i+1,slots[i]-produced);
            produced-=slots[i];
        }
        throw new InvalidOperationException("Lotto già completato.");
    }

    // Solutions can support several sets of clues. Ask for the most
    // underrepresented level after the next group, rotating on empty groups.
    internal static int NextGuillotineLevel(int target,int[]? mix,int[] remaining,int attempts)
    {
        var goals=LevelTargets(target,mix);
        int next=Math.Min(target,target-remaining.Sum()+4);
        var open=Enumerable.Range(0,3).Where(i=>remaining[i]>0)
            .OrderByDescending(i=>next*goals[i]-target*(goals[i]-remaining[i])).ToArray();
        return open[attempts%open.Length]+1;
    }

    private static string Compact(string value,int limit=EditorialRequest.MaxSummary)
    {
        var clean=new string(value.Select(c=>c is '<' or '>' or '\u2028' or '\u2029' ||
            CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format ? ' ' : c).ToArray())
            .Replace("://"," ").Replace("data:"," ",StringComparison.OrdinalIgnoreCase).Trim();
        if(clean.Length<=limit) return clean;
        return clean[..(char.IsHighSurrogate(clean[limit-1])?limit-1:limit)];
    }

    // The view includes imports, drafts, shared publications, and edited cards.
    // Read only compact fields, never photographs, strokes or other owners' drafts.
    private static async Task<string[]> ArchiveMemory(NpgsqlConnection db,string owner,string game)
    {
        var key=game switch {"people"=>"person","songbook"=>"music",_=>game};
        var rows=await db.Rows("""
            SELECT d.body->>'answer',d.body->>'prompt',d.body->>'name',d.body->>'title',
                d.body->>'artist',d.body->'items',d.body->'aliases',p.editorial_summary
            FROM deck_entries d LEFT JOIN prepared_cards p ON d.origin='prepared' AND p.id=d.id
            WHERE d.game=$2 AND (d.owner_id=$1 OR (d.scope='global' AND d.state='approved'))
            UNION ALL
            SELECT NULL,NULL,d.sheet->>'name',NULL,NULL,NULL,d.sheet->'aliases',NULL
            FROM person_drafts d JOIN person_batches b ON d.batch_id=b.id
            WHERE $2='person' AND b.owner_id=$1 AND d.state NOT IN ('approved','rejected')
            """,r=>
            {
                string Value(int i)=>r.IsDBNull(i)?"":r.GetString(i);
                string[] Values(int i)=>r.IsDBNull(i)?[]:JsonSerializer.Deserialize<string[]>(r.GetString(i))??[];
                var answer=Value(0);
                return key switch
                {
                    "quiz" => new[]{Value(7)!=""?Value(7):Compact(Value(1),Math.Max(20,237-answer.Length))+" | "+answer},
                    "music" when Value(3)!=""=>new[]{Value(4)+" | brano | "+Value(3)},
                    "person" when Value(2)!=""=>new[]{Value(2)}.Concat(Values(6)).ToArray(),
                    "order"=>new[]{Compact(Value(1),65)+" | ordine | "+answer},
                    "guillotine"=>new[]{Compact(string.Join(", ",Values(5)),70)+" | associazione | "+answer},
                    _=>new[]{answer}
                };
            },owner,key);
        return rows.SelectMany(x=>x).Select(x=>Compact(x)).Where(x=>x.Any(char.IsLetterOrDigit))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private sealed record PlanProgress(int Level,string[] Remaining,string[] Spent);

    // Allocate before the costly draft/review call. A rejected or interrupted
    // proposal goes into the exclusion list, so Resume advances to a new topic.
    private async Task<EditorialRequest> Reserve(Actor actor,string batch,int generation,string game,int level,int left,
        int group,int attempts,Func<EditorialRequest,Task<ReviewedDeck>> generate,CancellationToken ct,
        int face=0)
    {
        PlanProgress plan;
        string[] memory=[];
        await using(var db=await pool.OpenConnectionAsync(ct))
        {
            plan=(await db.Rows("""
                SELECT level,remaining,spent FROM editorial_plans WHERE batch_id=$1
                """,r=>new PlanProgress(r.GetInt32(0),r.GetFieldValue<string[]>(1),r.GetFieldValue<string[]>(2)),batch))
                .SingleOrDefault()??new(0,[],[]);
            // After two empty groups request a new plan. Never reassign a
            // candidate already used for a failed or successful attempt.
            if((game!="guillotine" && plan.Level!=level) ||
                (game is "quiz" or "guillotine") && attempts>0 && attempts%2==0)
                plan=plan with {Level=level,Remaining=[]};
            if(plan.Remaining.Length==0)
            {
                var known=await ArchiveMemory(db,actor.Id,game);
                memory=known.Concat(plan.Spent.Reverse()).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(EditorialRequest.MaxMemory).ToArray();
            }
        }
        if(plan.Remaining.Length==0)
        {
            // A small remainder must not reduce the replacement pool to one
            // or two subjects. The planner may still return fewer usable facts.
            var count=game=="guillotine" ? Math.Clamp((left*3+1)/2,12,48)
                : Math.Clamp((left*6+4)/5,game=="quiz"?15:1,EditorialRequest.MaxPlan);
            var request=new EditorialRequest(memory,[],PlanCount:count,Attempt:attempts,FaceDifficulty:face);
            var result=await generate(request);
            if(result.Topics is not {Length:>0} available)
                throw new Fault(422,"Nessun nuovo soggetto compatibile con i filtri.")
                    {Report=new PlanReport(result.Model,"validate","rejected",null,null,0)
                        {QuizIssue=game=="quiz"?new QuizIssue("plan"):null,
                         GuillotineIssue=game=="guillotine"?new GuillotineIssue("plan"):null}};
            plan=plan with {Remaining=available};
        }
        // For small remainders review a few alternatives in one request.
        // PrepareNext enforces the available slots inside the write transaction.
        var candidates=(game is "quiz" or "guillotine") && (attempts>0 || plan.Spent.Length>0)
            ? group : Math.Min(group,left);
        var assigned=plan.Remaining.Take(candidates).ToArray();
        await using(var db=await pool.OpenConnectionAsync(ct))
        {
            await using var tx=await db.BeginTransactionAsync(ct);
            await LockQueue(db,actor.Id);
            var store=StoreFor(game);
            if(await db.Scalar($"""
                SELECT id FROM {store.Table} WHERE owner_id=$1 AND id=$2 AND state='running'
                    AND {store.Generation}=$3 FOR UPDATE
                """,actor.Id,batch,generation)==null) throw Changed();
            await db.Exec("""
                INSERT INTO editorial_plans(batch_id,level,remaining,spent) VALUES($1,$2,$3,$4)
                ON CONFLICT(batch_id) DO UPDATE SET level=excluded.level,remaining=excluded.remaining,spent=excluded.spent
                """,batch,level,plan.Remaining.Skip(assigned.Length).ToArray(),
                plan.Spent.Concat(assigned).TakeLast(EditorialRequest.MaxMemory).ToArray());
            await tx.CommitAsync(ct);
        }
        return new EditorialRequest([],assigned,Count:assigned.Length,Attempt:attempts,FaceDifficulty:face);
    }
}
