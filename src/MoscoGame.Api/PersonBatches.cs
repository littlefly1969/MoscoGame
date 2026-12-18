using MoscoGame.Cards;
using Npgsql;
using System.Text.Json;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    internal record BatchOptions(int Target,string Scope,string Topic,string Audience,string Instructions,
        string Model,string Category,string Nationality,string Era,int Difficulty,bool AlternativeSources=false)
    {
        public void Validate(Actor actor)
        {
            if (Scope=="global" && !actor.CanInvite) throw Fault.Denied();
            if (Target is <1 or >200 || Scope is not ("private" or "global") ||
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
    internal record PhotoRecovery(bool AlternativeSources);
    internal record Correction(string Origin,PersonSheet Sheet,int Revision);
    internal record Trial(string MaskId,byte[] Rgb,int[][] Points);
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
        group.MapPost("/{id}/recover",async (string id,PhotoRecovery body,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.RecoverPhotos(await auth.Authenticate(c),id,body));
        group.MapPost("/{id}/verification",async (string id,VerificationInput body,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.VerifyGoogle(await auth.Authenticate(c),id,body,c.RequestAborted));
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
        group.MapPost("/preview",async (Trial body,Identity auth,HttpContext c,Rooms rooms)=>
            await rooms.PreviewFace(await auth.Authenticate(c),body,c.RequestAborted));
    }

    private async Task<object> BeginBatch(Actor actor,BatchOptions options)
    {
        options.Validate(actor);
        await using var db=await pool.OpenConnectionAsync();
        var id=Identity.Id();
        if (await db.Exec("""
            INSERT INTO person_batches(id,owner_id,options,target) VALUES($1,$2,$3::jsonb,$4)
            ON CONFLICT DO NOTHING
            """,id,actor.Id,Encode(options),options.Target)!=1)
            throw new Fault(409,"Hai già un lotto attivo. Completalo o annullalo prima di iniziare.");
        return new {id};
    }

    private async Task<object> Batches(Actor actor)
    {
        await using var db=await pool.OpenConnectionAsync();
        var batches=await db.Rows("""
            SELECT b.id,b.state,b.reason,b.options::text,
                (SELECT count(*) FROM person_drafts d WHERE d.batch_id=b.id AND d.state='approved'),
                (SELECT count(*) FROM person_drafts d WHERE d.batch_id=b.id AND d.state='rejected'),b.google_check
            FROM person_batches b WHERE b.owner_id=$1 ORDER BY b.created DESC LIMIT 10
            """,r=>new {id=r.GetString(0),state=r.GetString(1),reason=r.GetString(2),
                options=Decode<BatchOptions>(r.GetString(3)),approved=r.GetInt64(4),rejected=r.GetInt64(5),
                googleCheck=r.GetBoolean(6)},actor.Id);
        var drafts=await db.Rows("""
            SELECT d.id,d.sheet->>'name',d.state,d.revision,d.note,
              d.state='missing' AND NOT EXISTS(SELECT 1 FROM person_photos p WHERE p.draft_id=d.id)
            FROM person_drafts d
            JOIN person_batches b ON b.id=d.batch_id WHERE b.owner_id=$1 AND b.state IN ('running','paused')
            AND d.state NOT IN ('approved','rejected') ORDER BY d.position,d.id
            """,r=>new {id=r.GetString(0),name=r.GetString(1),state=r.GetString(2),revision=r.GetInt32(3),note=r.GetString(4),
                recoverable=r.GetBoolean(5)},actor.Id);
        return new {batches,drafts,googleEnabled=GoogleImagesEnabled,canPublish=actor.CanInvite,defaults=PlanCards.DefaultInstructions("people")};
    }

    private async Task<object> BatchState(Actor actor,string id,string action)
    {
        string state=action switch {"pause"=>"paused","resume"=>"running","cancel"=>"cancelled",
            _=>throw Fault.Invalid("Comando non valido.")};
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        if (await db.Exec("""
            UPDATE person_batches SET state=$3,reason='',attempts=0,photo_misses=0 WHERE id=$1 AND owner_id=$2
            AND state IN ('running','paused') AND state<>$3
            """,id,actor.Id,state)!=1) throw Changed();
        if (state=="cancelled")
            await db.Exec("DELETE FROM person_drafts WHERE batch_id=$1 AND state<>'approved'",id);
        await tx.CommitAsync();
        return new {state};
    }

    private async Task<object> RecoverPhotos(Actor actor,string id,PhotoRecovery input)
    {
        if (!GoogleImagesEnabled && !input.AlternativeSources)
            throw Fault.Invalid("Seleziona le fonti alternative per cercare le foto.");
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        if (await db.Exec("""
            UPDATE person_batches SET state='running',reason='',attempts=0,photo_misses=0,google_check=false,
              options=jsonb_set(options,'{alternativeSources}',to_jsonb($3::boolean))
            WHERE id=$1 AND owner_id=$2 AND state='paused'
            """,id,actor.Id,input.AlternativeSources)!=1) throw Changed();
        // Invalidate a request that was already in flight when the owner paused.
        await db.Exec("UPDATE person_drafts SET revision=revision+1 WHERE batch_id=$1 AND state='search'",id);
        var count=await db.Exec("""
            UPDATE person_drafts d SET state='search',page=0,note='',revision=revision+1
            WHERE d.batch_id=$1 AND d.state='missing'
              AND NOT EXISTS (SELECT 1 FROM person_photos p WHERE p.draft_id=d.id)
            """,id);
        if (count==0) throw Changed();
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
            SELECT metadata->>'name' FROM portraits WHERE NOT mask AND (owner_id=$1 OR scope='global')
            UNION SELECT sheet->>'name' FROM people WHERE owner_id=$1 OR scope='global'
            """,r=>PersonSheet.Key(r.GetString(0)),owner);
        return names.ToHashSet();
    }

    private async Task<object> Review(Actor actor,string id,ReviewAction input)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        var row=(await db.Rows("""
            SELECT b.id,b.options->>'scope',d.state,d.sheet->>'name' FROM person_batches b
            JOIN person_drafts d ON b.id=d.batch_id WHERE d.id=$1 AND b.owner_id=$2 AND d.revision=$3
            AND b.state IN ('running','paused') AND d.state NOT IN ('approved','rejected')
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
            var saved=await InsertPortrait(db,actor,photo with {
                Name=s.Name,Aliases=s.Aliases,Category=s.Category,Nationality=s.Nationality,Era=s.Era,
                Difficulty=s.Difficulty,Scope=row.scope,Mask=false,Active=true,RoomId=""});
            if (await db.Exec("""
                INSERT INTO people(person_id,owner_id,scope,name_key,sheet,origin)
                VALUES($1,$2,$3,$4,$5::jsonb,$6) ON CONFLICT DO NOTHING
                """,saved.Person,actor.Id,row.scope,key,Encode(s),id)!=1) throw Changed();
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
        if (next=="approved")
            await db.Exec("""
                UPDATE person_batches SET state='complete',reason='' WHERE id=$1 AND target=
                  (SELECT count(*) FROM person_drafts WHERE batch_id=$1 AND state='approved')
                """,row.batch);
        await tx.CommitAsync();
        return new {state=next};
    }

    private async Task<object> Approved(Actor actor)
    {
        await using var db=await pool.OpenConnectionAsync();
        return await db.Rows("""
            SELECT origin,sheet->>'name',scope FROM people WHERE owner_id=$1 ORDER BY sheet->>'name'
            """,r=>new {id=r.GetString(0),name=r.GetString(1),scope=r.GetString(2)},actor.Id);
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
            WHERE person_id=$1 AND owner_id=$3 AND NOT mask
            """,person,Encode(new {sheet.Aliases,sheet.Difficulty,sheet.Nationality,sheet.Category,sheet.Era}),actor.Id);
        await tx.CommitAsync();
        return new {saved=true};
    }

    private async Task<object> PreviewFace(Actor actor,Trial input,CancellationToken ct)
    {
        if (input.Rgb is not {Length:480*480*3} || !ValidPoints(input.Points))
            throw Fault.Invalid("Controlla ritaglio e punti.");
        byte[] source;
        int[][] points;
        if (input.MaskId=="")
        {
            source=new byte[480*480*3];
            points=[[157,177],[323,177],[240,253],[240,317],[240,404]];
            for (int y=0;y<480;y++) for (int x=0;x<480;x++)
            {
                var i=3*(y*480+x);
                var face=Math.Pow((x-240)/163d,2)+Math.Pow((y-230)/180d,2)<1;
                var feature=points.Take(4).Any(p=>Math.Pow((x-p[0])/(p[1]==317?48d:17d),2)+Math.Pow((y-p[1])/13d,2)<1);
                source[i]=(byte)(feature?255:face?114:29);
                source[i+1]=(byte)(feature?230:face?81:20);
                source[i+2]=(byte)(feature?108:face?199:46);
            }
        }
        else
        {
            await using var db=await pool.OpenConnectionAsync(ct);
            var mask=(await db.Rows("""
                SELECT pixels,metadata::text,compressed FROM portraits WHERE id=$1 AND mask AND active
                AND (scope='global' OR (owner_id=$2 AND scope='private'))
                """,r=>new {rgb=UnpackPortrait(r.GetFieldValue<byte[]>(0),r.GetBoolean(2)),info=Decode<PortraitInfo>(r.GetString(1))},
                input.MaskId,actor.Id)).SingleOrDefault()??throw Fault.Denied();
            source=mask.rgb;
            points=mask.info.Points;
        }
        if (!await RenderSlots.WaitAsync(0,ct)) throw new Fault(429,"Anteprima occupata. Riprova tra poco.");
        try { return new {frames=await PortraitRenderer.RenderAsync(source,points,input.Rgb,input.Points,10,logger,ct)}; }
        finally { RenderSlots.Release(); }
    }
}
