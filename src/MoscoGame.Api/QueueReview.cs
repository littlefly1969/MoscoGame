using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    private record ReviewChoice(string Mode,string Revision,string? Batch=null);

    private record ReadyChoice(string Revision,Dictionary<string,int> Through);

    private static void MapQueueReview(WebApplication app)
    {
        const string ready="/api/queue/ready";
        app.MapGet(ready,async (string? kind,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.ReadyDrafts(await auth.Authenticate(c),kind,null));
        app.MapPost(ready,async (string? kind,ReadyChoice body,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.ReadyDrafts(await auth.Authenticate(c),kind,body));
        const string path="/api/queue/{wave}/review";
        app.MapGet(path,async (string wave,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.ReviewSummary(await auth.Authenticate(c),wave));
        app.MapPost(path,async (string wave,ReviewChoice body,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.ApplyReview(await auth.Authenticate(c),wave,body));
    }

    private record ReviewCard(string Id,string Answer,int Revision,string State)
    {
        public List<string> Reasons {get;}=[];
        public bool Blocked {get;private set;}
        public bool AmazonPending {get;set;}
        public bool Eligible=>State=="draft" && !Blocked;
        public void Block(string reason)
        {
            Blocked=true;
            Reasons.Add(reason);
        }
    }

    private record ReviewLot(string Id,string Kind,string State,int Requested,int Generated,int Revision,string Scope)
    {
        public List<ReviewCard> Cards {get;}=[];
    }

    private record ReviewSnapshot(List<ReviewLot> Batches)
    {
        public bool Ready=>Batches.All(b=>b.State is "complete" or "partial" or "cancelled");
        // Include card revisions and flags. A personal correction, a new public
        // duplicate or a redraw can change what the same button would approve.
        public string Revision=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(Batches)));

        public object Summary(string wave)
        {
            var ready=Ready;
            var batches=Batches.Select(b=>
            {
                var flags=b.Cards.Where(c=>c.Reasons.Count>0)
                    .Select(c=>new {c.Id,c.Answer,c.Blocked,c.Reasons}).ToList();
                var approved=b.Cards.Count(c=>c.State=="approved");
                return new {b.Id,b.Kind,b.State,b.Requested,b.Generated,approved,drafts=b.Cards.Count-approved,
                    flags,amazonPending=b.Cards.Count(c=>c.AmazonPending),flagged=flags.Count,automatic=ready?b.Cards.Count(c=>c.Eligible):0,
                    selective=ready?b.Cards.Count(c=>c.Eligible && c.Reasons.Count==0):0};
            }).ToList();
            return new {wave,ready,Revision,batches,requested=batches.Sum(b=>b.Requested),
                generated=batches.Sum(b=>b.Generated),approved=batches.Sum(b=>b.approved),
                drafts=batches.Sum(b=>b.drafts),flagged=batches.Sum(b=>b.flagged),
                automatic=batches.Sum(b=>b.automatic),selective=batches.Sum(b=>b.selective)};
        }
    }

    // An editorial warning is a reason for selective review, never a substitute
    // for the game's own validation or for consent to use a photograph.
    private static readonly Regex UncertainText=new(
        @"\b(?:forse|probabilmente|presumibilmente|incert[oaie]|ambigu[oaei]|dubbio|da verificare|da confermare|non verificat[oa]|potrebbe (?:essere|sembrare|confondersi)|possibile ambiguità)\b",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    private static void CheckReviewCard(Actor actor,ReviewLot batch,ReviewCard card,string scope,bool duplicate,string raw)
    {
        if(scope!=batch.Scope || scope!="private" && !(scope=="global" && actor.CanInvite))
            card.Block("Pubblicazione non consentita");
        if(duplicate) card.Block("Soluzione già presente nell’archivio condiviso");
        if(UncertainText.IsMatch(raw)) card.Reasons.Add("Il testo suggerisce una possibile incertezza");
    }

    private static async Task<ReviewSnapshot> ReadReview(NpgsqlConnection db,Actor actor,string wave,
        ReviewChoice? choice=null)
    {
        var batches=await db.Rows("""
            SELECT id,kind,state,target,produced,revision,options->>'scope' FROM generation_queue
            WHERE owner_id=$1 AND wave=$2 ORDER BY queue_order,id
            """,r=>new ReviewLot(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt32(3),
                r.GetInt32(4),r.GetInt32(5),r.GetString(6)),actor.Id,wave);
        if(batches.Count==0) throw Fault.Denied();
        var byId=batches.ToDictionary(b=>b.Id);
        var review=new ReviewSnapshot(batches);
        if(choice!=null)
        {
            if(!review.Ready) throw new Fault(409,"Attendi la conclusione di tutti i lotti in coda.");
            if(choice.Batch!=null && !byId.ContainsKey(choice.Batch)) throw Changed();
            if(choice.Mode!="manual")
            {
                // Private reviews only read the shared catalogue. They may
                // run concurrently, but a new public duplicate must wait.
                if(actor.CanInvite && batches.Any(b=>b.Scope=="global" && (choice.Batch==null || choice.Batch==b.Id)))
                    await CheckArchiveScope(db,actor,"global",true);
                else await db.Exec("SELECT pg_advisory_xact_lock_shared(46732495)");
            }
        }
        await ReadReviewCards(db,actor,byId,draftsOnly:false);
        return review;
    }

    private static async Task ReadReviewCards(NpgsqlConnection db,Actor actor,Dictionary<string,ReviewLot> byId,
        bool draftsOnly)
    {
        if(byId.Count==0) return;
        var ids=byId.Keys.ToArray();
        // Keep only the labels and decisions in memory, even for large batches
        // of vector drawings. All inputs to approval come from the server.
        var prepared=await db.Rows("""
            SELECT c.batch_id,c.id,coalesce(c.card->>'answer',concat_ws(' · ',c.card->>'title',c.card->>'artist')),
                c.revision,c.state,c.scope,c.needs_review,c.card::text,c.answer_key,c.difficulty,
                coalesce(c.amazon->>'status',''),EXISTS(
                    SELECT 1 FROM prepared_cards p WHERE p.kind=c.kind AND p.scope='global'
                        AND p.state='approved' AND p.answer_key=c.answer_key)
            FROM prepared_cards c WHERE c.owner_id=$1 AND c.batch_id=ANY($2) AND (NOT $3 OR c.state='draft')
            ORDER BY c.batch_id,c.ordinal
            """,r=>
            {
                var batch=byId[r.GetString(0)];
                var card=new ReviewCard(r.GetString(1),r.GetString(2),r.GetInt32(3),r.GetString(4));
                if(card.State!="approved")
                {
                    var raw=r.GetString(7);
                    CheckReviewCard(actor,batch,card,r.GetString(5),r.GetBoolean(11),raw);
                    if(r.GetBoolean(6)) card.Block("Carta modificata, rigenerata o ritirata");
                    if(batch.Kind=="song" && r.GetString(10) is not ("matched" or "manual"))
                    {
                        card.AmazonPending=true;
                        card.Reasons.Add("Titolo e artista da confermare nel catalogo musicale");
                    }
                    try
                    {
                        var parsed=ParsePrepared(batch.Kind,raw,r.GetInt32(9));
                        if(parsed.Key!=r.GetString(8) || parsed.Difficulty!=r.GetInt32(9))
                            card.Block("Dati della carta incoerenti");
                    }
                    catch(Exception ex) when(ex is Fault or ArgumentException or InvalidOperationException or JsonException)
                    { card.Block("Carta non valida per questa prova"); }
                }
                return (batch,card);
            },actor.Id,ids,draftsOnly);
        foreach(var (batch,card) in prepared) batch.Cards.Add(card);

        var drawings=await db.Rows("""
            SELECT s.batch_id,s.id,coalesce(s.card->>'answer',''),s.revision,s.state,s.scope,
                s.note,s.card::text,s.answer_key,s.category,s.audience,EXISTS(
                    SELECT 1 FROM sketches pub WHERE pub.scope='global'
                        AND pub.state='approved' AND pub.answer_key=s.answer_key)
            FROM sketches s WHERE s.owner_id=$1 AND s.batch_id=ANY($2) AND (NOT $3 OR s.state='draft')
            ORDER BY s.batch_id,s.created,s.id
            """,r=>
            {
                var batch=byId[r.GetString(0)];
                var card=new ReviewCard(r.GetString(1),r.GetString(2),r.GetInt32(3),r.GetString(4));
                if(card.State!="approved")
                {
                    var raw=r.GetString(7);
                    CheckReviewCard(actor,batch,card,r.GetString(5),r.GetBoolean(11),raw);
                    if(card.State=="redraw") card.Block("Ridisegno in corso");
                    else if(card.Revision!=1 || r.GetString(6)!="") card.Block("Disegno modificato, ridisegnato o ritirato");
                    if(batch.State=="cancelled") card.Block("Disegno di un lotto annullato");
                    if(!SketchLabel(r.GetString(9)) || !SketchLabel(r.GetString(10)) || !ValidSketch(raw,r.GetString(8)))
                        card.Block("Disegno non valido");
                }
                return (batch,card);
            },actor.Id,ids,draftsOnly);
        foreach(var (batch,card) in drawings) batch.Cards.Add(card);

        if(draftsOnly) return; // Photo choices and rights always require individual review.
        var people=await db.Rows("""
            SELECT d.batch_id,d.id,d.sheet->>'name',d.revision,d.state,
                EXISTS(SELECT 1 FROM person_photos p WHERE p.draft_id=d.id)
            FROM person_drafts d JOIN person_batches b ON b.id=d.batch_id
            WHERE b.owner_id=$1 AND d.batch_id=ANY($2) AND d.state<>'rejected'
            ORDER BY d.batch_id,d.position,d.id
            """,r=>
            {
                var card=new ReviewCard(r.GetString(1),r.GetString(2),r.GetInt32(3),r.GetString(4));
                if(card.State!="approved")
                    card.Block(r.GetBoolean(5)?"Scegli il ritratto e conferma i diritti":"Foto mancante o ancora da scegliere");
                return (batch:byId[r.GetString(0)],card);
            },actor.Id,ids);
        foreach(var (batch,card) in people) batch.Cards.Add(card);
    }

    // A one-click review spans waves, including paused and running batches.
    // The preview contains no answers. A per-batch prefix counts only the drafts
    // seen by the browser. Appends by a worker are left for the next click.
    private async Task<object> ReadyDrafts(Actor actor,string? kind,ReadyChoice? choice)
    {
        if(kind!=null && kind!="sketch") PrepKind(kind);
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync(choice==null
            ? IsolationLevel.RepeatableRead : IsolationLevel.ReadCommitted);
        if(choice!=null)
        {
            if(choice.Through is not {Count:>0} || choice.Through.Values.Any(n=>n<1) ||
                choice.Revision is not {Length:64}) throw Fault.Invalid("Aggiorna il conteggio delle bozze.");
            await LockQueue(db,actor.Id);
            var ids=choice.Through.Keys.ToArray();
            foreach(var table in new[]{"prepared_batches","sketch_batches"})
                await db.Exec($"SELECT id FROM {table} WHERE owner_id=$1 AND id=ANY($2) ORDER BY id FOR UPDATE",actor.Id,ids);
        }
        var batches=await db.Rows("""
            SELECT id,kind,state,target,produced,revision,options->>'scope' FROM generation_queue
            WHERE owner_id=$1 AND kind<>'people' AND ($2='' OR kind=$2) AND produced>approved
            ORDER BY id
            """,r=>new ReviewLot(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt32(3),
                r.GetInt32(4),r.GetInt32(5),r.GetString(6)),actor.Id,kind??"");
        if(choice!=null)
        {
            batches.RemoveAll(b=>!choice.Through.ContainsKey(b.Id));
            if(batches.Count!=choice.Through.Count) throw Changed();
            if(actor.CanInvite && batches.Any(b=>b.Scope=="global")) await CheckArchiveScope(db,actor,"global",true);
            else await db.Exec("SELECT pg_advisory_xact_lock_shared(46732495)");
        }
        await ReadReviewCards(db,actor,batches.ToDictionary(b=>b.Id),draftsOnly:true);
        if(choice!=null)
            foreach(var batch in batches)
            {
                var count=choice.Through[batch.Id];
                if(batch.Cards.Count<count) throw Changed();
                batch.Cards.RemoveRange(count,batch.Cards.Count-count);
            }
        batches.RemoveAll(b=>b.Cards.Count==0);
        // Ignore generation progress, never a changed card, permission or scope.
        var revision=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            batches.Select(b=>new {b.Id,b.Kind,b.Scope,b.Cards}))));
        if(choice==null)
        {
            var cards=batches.SelectMany(b=>b.Cards).ToList();
            var eligible=cards.Count(c=>c.Eligible);
            var shared=batches.Where(b=>b.Scope=="global").Sum(b=>b.Cards.Count(c=>c.Eligible));
            var warnings=cards.Count(c=>c.Eligible && c.Reasons.Count>0);
            await tx.CommitAsync();
            return new {revision,through=batches.ToDictionary(b=>b.Id,b=>b.Cards.Count),eligible,shared,warnings,
                manual=cards.Count-eligible};
        }
        if(revision!=choice.Revision) throw Changed();
        var approved=await ApproveDrafts(db,actor,batches,"automatic");
        await tx.CommitAsync();
        return new {approved};
    }

    private async Task<object> ReviewSummary(Actor actor,string wave)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        var review=await ReadReview(db,actor,wave);
        await tx.CommitAsync();
        return review.Summary(wave);
    }

    // Old clients can still explicitly approve the remaining drafts after a
    // sample, but this operation can never opt in to future approvals.
    private async Task<object> LegacyReview(Actor actor,string kind,string id,string action,int revision)
    {
        if(action!="approve-rest") throw Changed();
        string wave;
        await using(var db=await pool.OpenConnectionAsync())
            wave=await db.Scalar("""
                SELECT wave FROM generation_queue WHERE owner_id=$1 AND id=$2 AND kind=$3
                """,actor.Id,id,kind)??throw Changed();
        return await ApplyReview(actor,wave,new ReviewChoice("automatic","",id),revision);
    }

    private async Task<object> ApplyReview(Actor actor,string wave,ReviewChoice choice,int? legacyRevision=null)
    {
        if(choice.Mode is not ("manual" or "automatic" or "selective") || choice.Batch=="")
            throw Fault.Invalid("Scegli una modalità di approvazione e il lotto da controllare.");
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        await LockQueue(db,actor.Id);
        // Keep the worker's lock order. Individual reviews lock the same batch
        // before any card, while queue controls can change the wave membership.
        foreach(var table in new[]{"prepared_batches","sketch_batches","person_batches"})
            await db.Exec($"SELECT id FROM {table} WHERE owner_id=$1 AND wave=$2 ORDER BY id FOR UPDATE",actor.Id,wave);
        var review=await ReadReview(db,actor,wave,choice);
        var selected=review.Batches.Where(b=>choice.Batch==null || b.Id==choice.Batch).ToList();
        if(legacyRevision!=null)
        {
            var batch=selected.Single();
            if(batch.Revision!=legacyRevision || !batch.Cards.Any(c=>c.State=="approved")) throw Changed();
        }
        else if(choice.Revision!=review.Revision) throw Changed();

        var approved=await ApproveDrafts(db,actor,selected,choice.Mode);
        if(legacyRevision!=null && approved==0) throw Changed();
        await tx.CommitAsync();
        return new {approved,choice.Mode,approving=false,autoApprove=false};
    }

    private static async Task<int> ApproveDrafts(NpgsqlConnection db,Actor actor,List<ReviewLot> selected,string mode)
    {
        var approved=0;
        if(mode!="manual")
        {
            foreach(var batch in selected)
            {
                var ids=batch.Cards.Where(c=>c.Eligible && (mode=="automatic" || c.Reasons.Count==0))
                    .Select(c=>c.Id).ToArray();
                if(ids.Length==0) continue;
                var sketch=batch.Kind=="sketch";
                var count=await db.Exec(sketch ? """
                    UPDATE sketches SET state='approved',revision=revision+1
                    WHERE id=ANY($1) AND batch_id=$2 AND owner_id=$3 AND state='draft' AND revision=1 AND note=''
                    """ : """
                    UPDATE prepared_cards SET state='approved',revision=revision+1
                    WHERE id=ANY($1) AND batch_id=$2 AND owner_id=$3 AND state='draft' AND NOT needs_review
                    """,ids,batch.Id,actor.Id);
                if(count!=ids.Length) throw Changed();
                await db.Exec(sketch
                    ? "UPDATE sketch_batches SET review_revision=review_revision+1 WHERE id=$1"
                    : "UPDATE prepared_batches SET revision=revision+1 WHERE id=$1",batch.Id);
                approved+=count;
            }
        }
        return approved;
    }
}
