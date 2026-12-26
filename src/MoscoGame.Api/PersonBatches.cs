using MoscoGame.Cards;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    internal record BatchOptions(string Scope,string Topic,string Audience,string Instructions,
        string Model,string Category,string Nationality,string Era,int Difficulty,
        int Target=100,int[]? Mix=null,string Country="Italia")
    {
        public void Validate(Actor actor)
        {
            CheckEditorial(Mix,Country);
            if (Scope=="global" && !actor.CanInvite) throw Fault.Denied();
            if (Target is <1 or >1000 || Scope is not ("private" or "global") ||
                string.IsNullOrWhiteSpace(Audience) || Audience.Length>100 || Audience.Any(char.IsControl) ||
                new[]{Category,Nationality,Era}.Any(x=>x==null || x.Length>60 || x.Any(char.IsControl)) ||
                Difficulty is <0 or >5 || Topic is not {Length: <=599} || Instructions is not {Length: <=600} ||
                (Topic+Instructions).Any(c=>char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
                throw Fault.Invalid("Controlla quantità, preferenze e istruzioni del lotto.");
            try { new PeopleRequest(1,[],Model).Validate(); }
            catch (InvalidOperationException ex) { throw Fault.Invalid(ex.Message); }
        }
        public string Criteria => $"Categoria {Category}, nazionalità {Nationality}, epoca {Era}, difficoltà volto {(Difficulty==0?"mista":Difficulty.ToString())}/5";
    }

    internal record ReviewAction(string Action,int Revision,PersonSheet? Sheet=null,PortraitUpload? Photo=null);
    internal record Correction(string Origin,PersonSheet Sheet,int Revision);
    internal record Trial(byte[] Rgb,int[][] Points);
    private static string Encode<T>(T value)=>JsonSerializer.Serialize(value,Db.Json);
    private static T Decode<T>(string text)=>JsonSerializer.Deserialize<T>(text,Db.Json)!;
    private static Fault Changed()=>new(409,"La proposta è cambiata. Aggiorna il lotto.");
    private static void CheckSheet(PersonSheet? sheet)
    {
        if (sheet==null) throw Fault.Invalid("Scheda mancante.");
        try { sheet.Validate(); }
        catch (InvalidOperationException ex) { throw Fault.Invalid(ex.Message); }
    }

    internal static void MapPeople(WebApplication app)
    {
        var group=app.MapGroup("/api/people");
        group.MapGet("",async (Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.Batches(await auth.Authenticate(c)));
        group.MapPost("",async (BatchOptions body,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.BeginBatch(await auth.Authenticate(c),body));
        group.MapPost("/{id}/state/{action}",async (string id,string action,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.BatchState(await auth.Authenticate(c),id,action));
        group.MapPost("/{id}/recover",async (string id,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.RecoverPhotos(await auth.Authenticate(c),id));
        group.MapGet("/draft/{id}",async (string id,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.Draft(await auth.Authenticate(c),id));
        group.MapPost("/draft/{id}",async (string id,ReviewAction body,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.Review(await auth.Authenticate(c),id,body));
        group.MapGet("/photo/{id}",async (string id,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.Candidate(await auth.Authenticate(c),id));
        group.MapGet("/approved",async (Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.Approved(await auth.Authenticate(c)));
        group.MapPost("/approved",async (Correction body,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.Correct(await auth.Authenticate(c),body));
        group.MapPost("/approved/{id}/status",async (string id,PortraitStatus body,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.UpdatePersonPhoto(await auth.Authenticate(c),id,body.Active,null));
        group.MapPost("/approved/{id}/photo",async (string id,PortraitUpload body,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.UpdatePersonPhoto(await auth.Authenticate(c),id,true,body));
        group.MapPost("/preview",async (Trial body,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.PreviewFace(await auth.Authenticate(c),body,c.RequestAborted));
    }

    private async Task<object> BeginBatch(Actor actor,BatchOptions options)
    {
        options.Validate(actor);
        return await QueueBatch(actor,"people",Encode(options),options.Target);
    }

    private async Task<object> Batches(Actor actor)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        var batches=await db.Rows("""
            SELECT b.id,b.state,b.reason,b.options::text,
                (SELECT count(*) FROM person_drafts d WHERE d.batch_id=b.id AND d.state='approved'),
                (SELECT count(*) FROM person_drafts d WHERE d.batch_id=b.id AND d.state='rejected'),
                b.generation,b.wave
            FROM person_batches b WHERE b.owner_id=$1 ORDER BY b.created DESC
            """,r=>new {id=r.GetString(0),state=r.GetString(1),reason=r.GetString(2),
                options=Decode<BatchOptions>(r.GetString(3)),approved=r.GetInt64(4),rejected=r.GetInt64(5),
                revision=r.GetInt32(6),wave=r.GetString(7)},actor.Id);
        var drafts=await db.Rows("""
            SELECT d.id,d.sheet->>'name',d.state,d.revision,d.note,
              d.state IN ('missing','manual') AND NOT EXISTS(SELECT 1 FROM person_photos p WHERE p.draft_id=d.id),
              d.batch_id
            FROM person_drafts d
            JOIN person_batches b ON b.id=d.batch_id WHERE b.owner_id=$1
            AND d.state NOT IN ('approved','rejected') ORDER BY d.position,d.id
            """,r=>new {id=r.GetString(0),name=r.GetString(1),state=r.GetString(2),revision=r.GetInt32(3),note=r.GetString(4),
                batch=r.GetString(6),answer=r.GetString(1),withoutPhoto=r.GetBoolean(5),recoverable=r.GetBoolean(5) && r.GetString(2)=="missing"},actor.Id);
        await tx.CommitAsync();
        return new {batches,drafts,canPublish=actor.CanInvite,defaults=PlanCards.DefaultInstructions("people")};
    }

    private async Task<object> BatchState(Actor actor,string id,string action)
    {
        if(action=="delete")
        {
            await using var connection=await pool.OpenConnectionAsync();
            await using var tx=await connection.BeginTransactionAsync();
            await LockQueue(connection,actor.Id);
            // Old clients expect cancellation to empty the batch. Never let a
            // subsequent history cleanup remove the results now kept for review.
            if(await connection.Exec("""
                DELETE FROM person_batches b WHERE b.id=$1 AND b.owner_id=$2 AND b.state='cancelled'
                AND NOT EXISTS(SELECT 1 FROM person_drafts d WHERE d.batch_id=b.id)
                """,id,actor.Id)!=1) throw Changed();
            await tx.CommitAsync();
            return new {deleted=true};
        }
        return await ChangeBatch(actor,id,action,null,"people");
    }

    private async Task<object> RecoverPhotos(Actor actor,string id)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        await LockQueue(db,actor.Id);
        if (await db.Exec("""
            UPDATE person_batches SET state=CASE WHEN state='partial' THEN state ELSE 'queued' END,
                reason='',attempts=0,generation=generation+1,queue_order=nextval('generation_position')
            WHERE id=$1 AND owner_id=$2 AND state IN ('paused','complete','partial')
            """,id,actor.Id)!=1) throw Changed();
        // Invalidate a request that was already in flight when the owner paused.
        await db.Exec("UPDATE person_drafts SET revision=revision+1 WHERE batch_id=$1 AND state='search'",id);
        var count=await db.Exec("""
            UPDATE person_drafts d SET state='search',page=0,note='',revision=revision+1
            WHERE d.batch_id=$1 AND d.state='missing'
              AND NOT EXISTS (SELECT 1 FROM person_photos p WHERE p.draft_id=d.id)
            """,id);
        if (count==0) throw Changed();
        await AdvanceQueue(db,actor.Id);
        await tx.CommitAsync();
        return new {count};
    }

    private async Task<object> Draft(Actor actor,string id)
    {
        await using var db=await pool.OpenConnectionAsync();
        var row=(await db.Rows("""
            SELECT d.sheet::text,d.revision,d.model,d.state,d.note FROM person_drafts d
            JOIN person_batches b ON b.id=d.batch_id WHERE d.id=$1 AND b.owner_id=$2 AND d.state<>'rejected'
            """,r=>new {sheet=Decode<PersonSheet>(r.GetString(0)),revision=r.GetInt32(1),
                model=r.GetString(2),state=r.GetString(3),note=r.GetString(4)},id,actor.Id)).SingleOrDefault()??throw Fault.Denied();
        var photos=await db.Rows("""
            SELECT id,info::text FROM person_photos WHERE draft_id=$1
            ORDER BY (info->>'position')::int NULLS LAST,(info->>'score')::int DESC
            """,r=>new {id=r.GetString(0),info=Decode<JsonElement>(r.GetString(1))},id);
        return new {row,photos};
    }

    private async Task<IResult> Candidate(Actor actor,string id)
    {
        await using var db=await pool.OpenConnectionAsync();
        var jpeg=(await db.Rows("""
            SELECT p.jpeg FROM person_photos p JOIN person_drafts d ON p.draft_id=d.id
            JOIN person_batches b ON d.batch_id=b.id WHERE p.id=$1 AND b.owner_id=$2
            """,r=>r.GetFieldValue<byte[]>(0),id,actor.Id)).SingleOrDefault()??throw Fault.Denied();
        return Results.File(jpeg,"image/jpeg");
    }

    private static async Task<HashSet<string>> Known(NpgsqlConnection db,string owner)
    {
        var names=await db.Rows("""
            SELECT sheet->>'name' FROM people WHERE owner_id=$1 OR scope='global'
            """,r=>PersonSheet.Key(r.GetString(0)),owner);
        return names.ToHashSet();
    }

    private async Task<object> Review(Actor actor,string id,ReviewAction input)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        await LockQueue(db,actor.Id);
        var row=(await db.Rows("""
            SELECT b.id,b.options->>'scope',d.state,d.sheet->>'name' FROM person_batches b
            JOIN person_drafts d ON b.id=d.batch_id WHERE d.id=$1 AND b.owner_id=$2 AND d.revision=$3
            AND d.state NOT IN ('approved','rejected')
            FOR UPDATE OF b
            """,r=>new {batch=r.GetString(0),scope=r.GetString(1),state=r.GetString(2),name=r.GetString(3)},
            id,actor.Id,input.Revision)).SingleOrDefault()??throw Changed();
        if (row.state=="search" && input.Action is not ("reject" or "manual")) throw Changed();
        var next=input.Action switch {
            "approve"=>"approved","reject"=>"rejected","retry" or "restart"=>"search","manual"=>"manual",
            "later" or "save"=>row.state,_=>throw Fault.Invalid("Azione non valida.")};
        var sheet=input.Sheet;
        if (input.Action is "approve" or "save" or "retry" or "restart")
        {
            CheckSheet(sheet);
            if (input.Action=="save" && row.name!=sheet!.Name) next="search";
        }
        else sheet=null;
        if (input.Action=="approve")
        {
            var photo=input.Photo??throw Fault.Invalid("Scegli un ritratto.");
            var s=sheet!;
            var key=PersonSheet.Key(s.Name);
            if ((await Known(db,actor.Id)).Contains(key))
                throw new Fault(409,"Personaggio già in archivio. Scarta e sostituisci la proposta.");
            var person=Identity.Id();
            var portrait=await SavePersonPhoto(db,actor,person,row.scope,s,photo);
            if (await db.Exec("""
                INSERT INTO people(person_id,owner_id,scope,name_key,sheet,origin,portrait_id)
                VALUES($1,$2,$3,$4,$5::jsonb,$6,$7) ON CONFLICT DO NOTHING
                """,person,actor.Id,row.scope,key,Encode(s),id,portrait)!=1) throw Changed();
        }
        if (await db.Exec("""
            UPDATE person_drafts SET revision=revision+1,state=$3,sheet=coalesce(NULLIF($4,'')::jsonb,sheet),
              position=CASE WHEN $5='later' THEN clock_timestamp() ELSE position END,
              page=CASE WHEN $3='search' THEN CASE WHEN $6 THEN 0 ELSE LEAST(page+1,100) END ELSE page END,
              note=CASE WHEN $3='search' THEN '' ELSE note END
            WHERE id=$1 AND revision=$2
            """,id,input.Revision,next,sheet==null?"":Encode(sheet),input.Action,input.Action=="restart" || sheet?.Name!=row.name)!=1) throw Changed();
        // Keep previous results until a replacement is ready, but never mix different people.
        if (next is "approved" or "rejected" || next=="search" && sheet?.Name!=row.name)
            await db.Exec("DELETE FROM person_photos WHERE draft_id=$1",id);
        // An explicit rejection requests a replacement, behind any newer
        // active work. A cancelled batch never restarts implicitly.
        if(next=="rejected" && await db.Exec("""
            UPDATE person_batches SET state='queued',queue_order=nextval('generation_position'),
                generation=generation+1,attempts=0,reason='' WHERE id=$1 AND state='complete'
            """,row.batch)==1) await AdvanceQueue(db,actor.Id);
        else await FinishPeople(db,actor.Id,row.batch);
        await tx.CommitAsync();
        return new {state=next};
    }

    private async Task<object> Approved(Actor actor)
    {
        await using var db=await pool.OpenConnectionAsync();
        return await db.Rows("""
            SELECT p.origin,p.sheet->>'name',p.scope,p.person_id,f.id IS NOT NULL,coalesce(f.active,false),d.revision,
                p.portrait_id IS NULL AND EXISTS(
                    SELECT 1 FROM portraits old WHERE old.person_id=p.person_id AND old.owner_id=p.owner_id
                    AND old.scope=p.scope AND NOT old.mask AND old.room_id IS NULL OFFSET 1)
            FROM people p JOIN person_drafts d ON d.id=p.origin AND d.state='approved'
            LEFT JOIN portrait_catalog f ON f.id=p.portrait_id
            WHERE p.owner_id=$1 ORDER BY p.sheet->>'name'
            """,r=>new {id=r.GetString(0),name=r.GetString(1),answer=r.GetString(1),scope=r.GetString(2),personId=r.GetString(3),
                hasPhoto=r.GetBoolean(4),active=r.GetBoolean(5),revision=r.GetInt32(6),ambiguousPhoto=r.GetBoolean(7)},actor.Id);
    }

    private async Task<object> UpdatePersonPhoto(Actor actor,string origin,bool active,PortraitUpload? photo)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        var person=(await db.Rows("""
            SELECT p.person_id,p.scope,p.sheet::text,coalesce(p.portrait_id,''),d.revision
            FROM people p JOIN person_drafts d ON d.id=p.origin AND d.state='approved'
            WHERE p.owner_id=$1 AND p.origin=$2 FOR UPDATE OF p,d
            """,r=>new {Id=r.GetString(0),Scope=r.GetString(1),Sheet=Decode<PersonSheet>(r.GetString(2)),
                Portrait=r.GetString(3),Revision=r.GetInt32(4)},actor.Id,origin)).SingleOrDefault()??throw Fault.Denied();
        if(active && person.Scope=="global" && !actor.CanInvite) throw Fault.Denied();
        if(photo!=null)
        {
            if(photo.Revision!=person.Revision) throw Changed();
            var next=await SavePersonPhoto(db,actor,person.Id,person.Scope,person.Sheet,photo,person.Portrait);
            // Replacements change the photo ID (ON UPDATE CASCADE), invalidating queued frames.
            if(person.Portrait=="")
                await db.Exec("UPDATE people SET portrait_id=$2 WHERE person_id=$1",person.Id,next);
        }
        else if(await db.Exec("""
            UPDATE portraits SET active=$1 WHERE id=$2 AND owner_id=$3 AND person_id=$4 AND scope=$5
                AND NOT mask AND room_id IS NULL AND active<>$1
            """,active,person.Portrait,actor.Id,person.Id,person.Scope)!=1) throw Changed();
        await db.Exec("UPDATE person_drafts SET revision=revision+1 WHERE id=$1",origin);
        await tx.CommitAsync();
        return new {active,revision=person.Revision+1};
    }

    private async Task<object> Correct(Actor actor,Correction input)
    {
        CheckSheet(input.Sheet);
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        var sheet=input.Sheet;
        var person=await db.Scalar("""
            UPDATE people SET sheet=$3::jsonb WHERE origin=$1 AND owner_id=$2 AND (scope='private' OR $4)
            AND sheet->>'name'=$5 RETURNING person_id
            """,input.Origin,actor.Id,Encode(sheet),actor.CanInvite,sheet.Name)??throw Fault.Denied();
        if (await db.Exec("""
            UPDATE person_drafts SET sheet=$2::jsonb,revision=revision+1
            WHERE id=$1 AND state='approved' AND revision=$3
            """,input.Origin,Encode(sheet),input.Revision)!=1) throw Changed();
        await db.Exec("""
            UPDATE portraits SET metadata=metadata || $2::jsonb
            WHERE id=(SELECT portrait_id FROM people WHERE person_id=$1) AND owner_id=$3 AND NOT mask
            """,person,Encode(new {sheet.Aliases,sheet.Difficulty,sheet.Nationality,sheet.Category,sheet.Era}),actor.Id);
        await tx.CommitAsync();
        return new {saved=true};
    }

    private async Task<object> PreviewFace(Actor actor,Trial input,CancellationToken ct)
    {
        if (input.Rgb is not {Length:480*480*3} || !ValidPoints(input.Points))
            throw Fault.Invalid("Controlla ritaglio e punti.");
        var (source,points)=OpeningMask.Value;
        if (!await RenderSlots.WaitAsync(0,ct)) throw new Fault(429,"Anteprima occupata. Riprova tra poco.");
        try { return new {frames=await PortraitRenderer.RenderAsync(source,points,input.Rgb,input.Points,10,logger,ct)}; }
        finally { RenderSlots.Release(); }
    }
}
