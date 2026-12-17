using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    internal record SketchOptions(int Target,string Topic,string Audience,int Difficulty,string Instructions,
        string Model,string Scope,string Style,bool Color,bool BlindReview=false)
    {
        public void Validate(Actor actor)
        {
            if(Scope=="global" && !actor.CanInvite) throw Fault.Denied();
            if(Target is <1 or >200 || Scope is not ("private" or "global") ||
                !SketchLabel(Topic) || !SketchLabel(Audience) || !SketchLabel(Style) || Difficulty is <1 or >3 ||
                Instructions is not {Length: <=600} ||
                Instructions.Any(c=>char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
                throw Fault.Invalid("Controlla quantità, tema, pubblico, stile e istruzioni.");
            try { new SketchRequest(Model,[],BlindReview).Validate(); }
            catch(InvalidOperationException ex) { throw Fault.Invalid(ex.Message); }
        }
    }

    private static bool SketchLabel(string? s)=> !string.IsNullOrWhiteSpace(s) && s.Length<=80 && !s.Any(char.IsControl);
    internal record SketchEdit(int Revision,string Action,string Answer="",string[]? Variants=null,
        string Category="",int Difficulty=0,string Audience="");

    internal static void MapSketches(WebApplication app)
    {
        var g=app.MapGroup("/api/sketches");
        g.MapGet("",async (Identity auth,HttpContext c,Rooms r)=>await r.SketchList(await auth.Authenticate(c)));
        g.MapPost("",async (Identity auth,HttpContext c,Rooms r,SketchOptions body)=>
            await r.CreateSketchBatch(await auth.Authenticate(c),body));
        g.MapPost("/batch/{id}/{action}",async (Identity auth,HttpContext c,Rooms r,string id,string action)=>
            await r.SetSketchBatch(await auth.Authenticate(c),id,action));
        g.MapGet("/card/{id}",async (Identity auth,HttpContext c,Rooms r,string id)=>
            await r.SketchDetail(await auth.Authenticate(c),id));
        g.MapPost("/card/{id}",async (Identity auth,HttpContext c,Rooms r,string id,SketchEdit body)=>
            await r.EditSketch(await auth.Authenticate(c),id,body));
        g.MapGet("/filters",async (Identity auth,HttpContext c,Rooms r)=>await r.SketchFilters(await auth.Authenticate(c)));
    }

    private async Task<object> CreateSketchBatch(Actor actor,SketchOptions options)
    {
        options.Validate(actor);
        await using var db=await pool.OpenConnectionAsync();
        string id=Identity.Id();
        if(await db.Exec("""
            INSERT INTO sketch_batches(id,owner_id,options,target) VALUES($1,$2,$3::jsonb,$4)
            ON CONFLICT DO NOTHING
            """,id,actor.Id,Encode(options),options.Target)!=1)
            throw new Fault(409,"Completa o annulla il lotto di disegni già attivo.");
        return new {id};
    }

    private async Task<object> SetSketchBatch(Actor actor,string id,string action)
    {
        var state=action switch {"pause"=>"paused","resume"=>"running","cancel"=>"cancelled",
            _=>throw Fault.Invalid("Comando non valido.")};
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        if(await db.Exec("""
            UPDATE sketch_batches SET state=$3,reason='',attempts=0,revision=revision+1
            WHERE id=$1 AND owner_id=$2 AND state IN ('running','paused') AND state<>$3
            """,id,actor.Id,state)!=1) throw Changed();
        if(state=="cancelled")
            await db.Exec("""
                UPDATE sketches SET state='draft',revision=revision+1,note=''
                WHERE batch_id=$1 AND state='redraw'
                """,id);
        await tx.CommitAsync();
        return new {state};
    }

    private async Task<object> SketchList(Actor actor)
    {
        await using var db=await pool.OpenConnectionAsync();
        var batches=await db.Rows("""
            SELECT id,state,reason,options::text,produced FROM sketch_batches WHERE owner_id=$1
            ORDER BY (state IN ('running','paused')) DESC,created DESC LIMIT 10
            """,r=>new {id=r.GetString(0),state=r.GetString(1),reason=r.GetString(2),
                options=Decode<SketchOptions>(r.GetString(3)),produced=r.GetInt32(4)},actor.Id);
        var cards=await db.Rows("""
            SELECT id,batch_id,card->>'answer',category,difficulty,audience,state,scope,revision,note
            FROM sketches WHERE owner_id=$1 ORDER BY created DESC,id
            """,r=>new {id=r.GetString(0),batch=r.GetString(1),answer=r.GetString(2),category=r.GetString(3),
                difficulty=r.GetInt32(4),audience=r.GetString(5),state=r.GetString(6),scope=r.GetString(7),
                revision=r.GetInt32(8),note=r.GetString(9)},actor.Id);
        return new {batches,cards,canPublish=actor.CanInvite,defaults=PlanCards.DefaultInstructions("sketch")};
    }

    private async Task<object> SketchDetail(Actor actor,string id)
    {
        await using var db=await pool.OpenConnectionAsync();
        var row=(await db.Rows("""
            SELECT card::text,model,revision FROM sketches WHERE id=$1 AND owner_id=$2
            """,r=>new {card=Decode<Card>(r.GetString(0)),model=r.GetString(1),revision=r.GetInt32(2)},
            id,actor.Id)).SingleOrDefault()??throw Fault.Denied();
        return new {id,row.model,row.revision,row.card.Variants,review=row.card.Explanation,
            sketch=Sketch.Project(row.card.Ink!,17000,17000,false)};
    }

    private async Task<object> EditSketch(Actor actor,string id,SketchEdit input)
    {
        await using var db=await pool.OpenConnectionAsync();
        await using var tx=await db.BeginTransactionAsync();
        var row=(await db.Rows("""
            SELECT card::text,state,scope FROM sketches WHERE id=$1 AND owner_id=$2 AND revision=$3 FOR UPDATE
            """,r=>new {card=Decode<Card>(r.GetString(0)),state=r.GetString(1),scope=r.GetString(2)},
            id,actor.Id,input.Revision)).SingleOrDefault()??throw Changed();
        if(row.scope=="global" && !actor.CanInvite) throw Fault.Denied();
        try
        {
            if(input.Action=="delete")
                await db.Exec("DELETE FROM sketches WHERE id=$1",id);
            else if(input.Action is "withdraw" or "redraw" or "stop")
            {
                if(input.Action=="withdraw" && row.state!="approved" || input.Action=="stop" && row.state!="redraw" ||
                   input.Action=="redraw" && row.state=="redraw") throw Changed();
                await db.Exec("UPDATE sketches SET state=$2,revision=revision+1,note='' WHERE id=$1",id,
                    input.Action=="redraw" ? "redraw" : "draft");
            }
            else
            {
                if(input.Action is not ("save" or "approve") || row.state=="redraw" ||
                   !SketchLabel(input.Answer) || !SketchLabel(input.Category) || !SketchLabel(input.Audience) ||
                   input.Difficulty is <1 or >3 || input.Variants is not {Length:<=8})
                    throw Fault.Invalid("Controlla soluzione, sinonimi, tema, pubblico e difficoltà.");
                var card=row.card;
                var validated=PlanCards.Parse("sketch",Encode(new {game="sketch",input.Answer,input.Variants,
                    card.Ink,review=card.Explanation}));
                card.Answer=validated.Answer;
                card.Variants=validated.Variants;
                await db.Exec("""
                    UPDATE sketches SET state=$2,revision=revision+1,card=$3::jsonb,answer_key=$4,
                        category=$5,difficulty=$6,audience=$7,note='' WHERE id=$1
                    """,id,input.Action=="approve"?"approved":"draft",Encode(card),PersonSheet.Key(card.Answer),
                    input.Category.Trim(),input.Difficulty,input.Audience.Trim());
            }
            await tx.CommitAsync();
        }
        catch(PostgresException e) when(e.SqlState==PostgresErrorCodes.UniqueViolation)
        { throw new Fault(409,"Soluzione già presente nell’archivio."); }
        catch(InvalidOperationException) { throw Fault.Invalid("Controlla la soluzione e i sinonimi. Devono essere brevi e distinti."); }
        return new {saved=true};
    }
}
