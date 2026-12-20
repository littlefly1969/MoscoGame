using MoscoGame.Cards;
using Npgsql;

namespace MoscoGame.Api;

public sealed partial class Rooms
{
    // Do not feed another organiser's private drafts to the connector. Public
    // duplicates are also rejected by the write path, even outside this window.
    private static async Task<string[]> RecentTopics(NpgsqlConnection db,PrepJob job)=>
        (await db.Rows("""
            SELECT CASE WHEN kind='song' THEN (card->>'title') || ' - ' || (card->>'artist')
                WHEN kind='quiz' THEN card->>'prompt' ELSE card->>'answer' END
            FROM prepared_cards
            WHERE kind=$1 AND (owner_id=$2 OR (scope='global' AND state='approved'))
            ORDER BY (batch_id=$3) DESC,ordinal DESC LIMIT 200
            """,r=>r.GetString(0),job.Kind,job.Owner.Id,job.Batch)).ToArray();

    // All constraints fit the 1200-character protocol budget. Add recent
    // exclusions as whole strings only, without cutting arbitrary UTF-16 text.
    private static string PrepInstructions(PrepOptions o,string kind,string[] exclude,int position)
    {
        var text=PlanCards.EffectiveInstructions(kind=="song"?"songbook":kind,o.Instructions);
        if(o.Category!="") text+="\nCategoria: "+o.Category;
        if(o.Subcategory!="") text+="\nSottocategoria: "+o.Subcategory;
        if(o.Age!="") text+="\nFascia di età: "+o.Age;
        if(o.Language!="") text+="\nContesto linguistico: "+o.Language;
        if(kind=="song")
            text+=$"\nRispetta genere ed epoca richiesti. Preferisci un brano {(position%2==0?"italiano":"internazionale")} se compatibile.";
        else if(kind!="words")
        {
            var sep="\nEvita soggetti o domande già usati: ";
            foreach(var value in exclude.Take(40))
            {
                if(text.Length+sep.Length+value.Length>1200) continue;
                text+=sep+value;
                sep=", ";
            }
        }
        return text;
    }

    // Vary the starting point of a general quiz without changing the saved
    // topic or forcing a different subject on a specialised batch.
    private static readonly string[] QuizAreas = [
        "storia", "geografia", "scienze e natura", "letteratura", "arte e architettura",
        "cinema e musica", "sport", "tradizioni e cucina", "invenzioni e tecnologia"
    ];

    private static string QuizTopic(PrepJob job)
    {
        var o=job.Options;
        bool General(string value)=>string.IsNullOrWhiteSpace(value) ||
            value.Trim().Equals("Cultura generale",StringComparison.OrdinalIgnoreCase);
        var original=PlanCards.EffectiveInstructions("quiz",o.Instructions);
        if(!General(o.Topic) || !General(o.Category) || !General(o.Subcategory) ||
            original.Trim()!=PlanCards.DefaultInstructions("quiz"))
            return job.Attempts==0 ? o.Topic : o.Topic+" · Cambia esempi, fatti e prospettiva restando nel tema richiesto.";
        var start=(int)(((long)job.Produced+job.Generation+job.Attempts*2)%QuizAreas.Length);
        return "Cultura generale. Varia gli ambiti partendo da "+QuizAreas[start]+", "+
            QuizAreas[(start+1)%QuizAreas.Length]+" e "+QuizAreas[(start+2)%QuizAreas.Length]+
            ". Punta su fatti verificabili, senza enigmi o esercizi di logica.";
    }

    private async Task<(List<PreparedItem> Items,string Amazon,ReviewedDeck Result)> GeneratePrepared(
        PrepJob job,string[] exclude,AmazonCatalog catalog,CancellationToken ct,bool replacing=false)
    {
        var o=job.Options;
        o.Validate(job.Owner,job.Kind);
        var position=job.Produced;
        var song=job.Kind=="song";
        var game=song?"songbook":job.Kind;
        var upgraded=await chat.SupportsEditorial(job.Owner);
        var topic=o.Topic;
        var instructions=PrepInstructions(o,job.Kind,upgraded?[]:exclude,position);
        var decade=o.Decade;
        if(song)
        {
            var genre=o.Genre;
            if(!upgraded)
            {
                if(decade==0) decade=Eras[(position+job.Attempts)%Eras.Length];
                if(genre=="") genre=decade<1980?EarlyGenres[position%EarlyGenres.Length]:Genres[position%Genres.Length];
            }
            if(genre!="") topic=(topic+" · "+genre).Trim(' ','·');
            if(decade!=0) topic=(topic+$" · {decade}–{Math.Min(DateTime.UtcNow.Year,decade+9)}").Trim(' ','·');
        }
        // A replacement keeps its original level. All connectors share the same batch allocation.
        var (difficulty,left)=replacing ? (o.Difficulty,1) : job.Current;
        var profile=new PartyProfile(topic,difficulty,o.Audience).Checked();
        Task<ReviewedDeck> Generate(EditorialRequest? step)
        {
            var words=job.Kind=="words" ? new WordRequest(step?.Count ?? (replacing?1:Math.Min(left,WordRequest.GroupSize)),
                step==null?exclude:[]) : null;
            var context=game=="quiz" && !replacing && (step==null || step.PlanCount>0 || step.Direct)
                ? profile with {Topic=QuizTopic(job)} : profile;
            return chat.Generate(job.Owner,game,context,instructions,[],ct,
                songbook:song?new SongRequest(o.Model,step==null?exclude:[],decade):null,
                model:song?"":o.Model,words:words,editorial:step,background:!replacing);
        }
        EditorialRequest? assignment=null;
        if(job.Direct && !replacing)
            assignment=await DirectRequest(job.Owner,job.Batch,game,o.Target-position,job.Attempts,job.Remaining,exclude);
        else if(upgraded && !replacing)
        {
            int group=job.Kind switch {"song"=>1,"guillotine" or "order" or "person"=>4,
                "words"=>WordRequest.GroupSize,_=>EditorialRequest.MaxCount};
            assignment=await Reserve(job.Owner,job.Batch,job.Generation,game,difficulty,
                game=="guillotine" ? o.Target-position : left,group,job.Attempts,Generate,ct);
            if(job.Remaining!=null && assignment.Count>1)
                assignment=assignment with {ReturnRatings=true};
        }
        else if(upgraded)
        {
            await using var memoryDb=await pool.OpenConnectionAsync(ct);
            var memory=await ArchiveMemory(memoryDb,job.Owner.Id,game);
            assignment=new EditorialRequest(memory.Take(EditorialRequest.MaxMemory).ToArray(),[]);
        }
        var result=await Generate(assignment);
        if(o.Model!="" && o.Model!=result.Model) throw Fault.Invalid("Il modello ricevuto è diverso da quello scelto.");
        if(song)
        {
            var sheet=result.Song??throw Fault.Invalid("Nessuna scheda canzone ricevuta.");
            var item=ParsePrepared(job.Kind,Encode(sheet),difficulty);
            return ([item],Encode(await catalog.Check(sheet.Title,sheet.Artist,ct)),result);
        }
        if(result.Cards.Count==0) throw Fault.Invalid("Nessuna carta ricevuta.");
        return (result.Cards.Select((card,index)=>
        {
            var item=ParsePrepared(job.Kind,Encode(card),result.Ratings?[index]??difficulty);
            if(job.Kind!="quiz" || assignment==null || assignment.Direct) return item;
            var summary=assignment.Topics.FirstOrDefault(topic=>
                PersonSheet.Key(topic.Split('|')[2])==PersonSheet.Key(card.Answer));
            return item with {Summary=summary??""};
        }).ToList(),"{}",result);
    }

    // A replacement is generated outside the transaction. Until it has passed
    // validation and the optimistic UPDATE succeeds the previous card stays intact.
    private async Task<(PreparedItem Item,string Amazon)> RegeneratePrepared(
        Actor actor,string kind,PrepRow row,string oldKey,AmazonCatalog catalog,CancellationToken ct)
    {
        PrepJob job;
        string[] exclude;
        await using(var db=await pool.OpenConnectionAsync(ct))
        {
            if(await db.Scalar("""
                SELECT id FROM prepared_batches WHERE owner_id=$1 AND state='running'
                """,actor.Id)!=null) throw new Fault(409,"Metti prima in pausa il lotto in preparazione.");
            job=(await db.Rows("""
                SELECT options::text,generation,produced FROM prepared_batches
                WHERE id=$1 AND owner_id=$2 AND kind=$3
                """,r=>new PrepJob(row.Batch,actor,kind,Decode<PrepOptions>(r.GetString(0)) with
                    {Difficulty=row.Difficulty},r.GetInt32(1),r.GetInt32(2),0),row.Batch,actor.Id,kind))
                .SingleOrDefault()??throw Changed();
            exclude=await RecentTopics(db,job);
        }
        var (items,amazon,_)=await ReplaceInvalid(()=>GeneratePrepared(job,exclude,catalog,ct,replacing:true),ct);
        await using var verify=await pool.OpenConnectionAsync(ct);
        foreach(var item in items)
            if(item.Key!=oldKey && await verify.Scalar("""
                SELECT id FROM prepared_cards WHERE kind=$1 AND answer_key=$2 AND
                  (owner_id=$3 OR (scope='global' AND state='approved')) LIMIT 1
                """,kind,item.Key,actor.Id)==null) return (item,amazon);
        throw new Fault(409,"La proposta è un duplicato. La carta originale è ancora disponibile.");
    }
}
