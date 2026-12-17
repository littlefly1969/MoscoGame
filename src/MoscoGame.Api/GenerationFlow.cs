using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MoscoGame.Api;

public sealed record PartyProfile(string Topic = "", int Difficulty = 2, string Audience = "Famiglie",
    bool AdultsOnly = false, bool ExplicitContent = false, bool Fallback = true)
{
    internal PartyProfile Checked()
    {
        if (Topic is not { Length: <=300 } || Topic.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(Audience) || Audience.Length>100 || Audience.Any(char.IsControl) ||
            Difficulty is <1 or >3 || (ExplicitContent && !AdultsOnly))
            throw Fault.Invalid("Controlla tema, pubblico e difficoltà. Il linguaggio esplicito richiede una platea di soli maggiorenni.");
        return this with { Topic = Topic.Trim(), Audience = Audience.Trim() };
    }
}

public sealed record SettingsChange(PartyProfile? Profile, Dictionary<string,string>? Instructions);
internal sealed record MusicChoice(string Id,string Title,string Artist);
internal sealed record ReviewedDeck(List<Card> Cards,string Model,PersonSheet[]? People=null, PlanReport? Report=null,
    PersonIssue[]? Skipped=null);

public sealed partial class Rooms
{
    private static readonly string[] Games = ["words","quiz","draw","lips","discover","morph","music","guillotine","zoom","mime","person","order"];
    private sealed record Settings(PartyProfile Profile,Dictionary<string,string> Instructions)
    {
        public string For(string game) => Instructions.GetValueOrDefault(game) ?? PlanCards.DefaultInstructions(game);
    }
    private sealed record Source(string SourceName,string Message,string Model,bool RequestedAI,PlanReport? Report=null)
    {
        public object Public() => new { source=SourceName,Message,Model,RequestedAI,Report };
    }
    private sealed record RoundDeck(PartyProfile Profile,Source? Result,List<Card> Remaining);
    private sealed record Preparation(RoundDeck Deck,Card? Card,string MaskId="",string PhotoId="");

    private static async Task<Settings> ReadSettings(NpgsqlConnection db,string owner,bool locked=false)
    {
        var raw = await db.Scalar("SELECT generation_settings::text FROM accounts WHERE id=$1" +
            (locked ? " FOR UPDATE" : ""),owner);
        return raw == null ? new(new(),[]) : JsonSerializer.Deserialize<Settings>(raw,Db.Json)!;
    }

    private async Task<object> Preferences(Actor actor,SettingsChange? input)
    {
        if (actor.Role!="user") throw Fault.Denied();
        await using var db = await pool.OpenConnectionAsync();
        await using var tx = await db.BeginTransactionAsync();
        var settings = await ReadSettings(db,actor.Id,input!=null);
        if (input!=null)
        {
            if (input.Profile!=null) settings = settings with { Profile=input.Profile.Checked() };
            if (input.Instructions!=null)
            {
                foreach (var (game,value) in input.Instructions)
                {
                    if (!Games.Contains(game) || value is not { Length: <=1200 } ||
                        value.Any(c=>char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
                        throw Fault.Invalid("Istruzioni non valide. Sono consentiti fino a 1200 caratteri per gioco.");
                    if (string.IsNullOrWhiteSpace(value) || value.Trim()==PlanCards.DefaultInstructions(game))
                        settings.Instructions.Remove(game);
                    else settings.Instructions[game]=value.Trim();
                }
            }
            await db.Exec("UPDATE accounts SET generation_settings=$2::jsonb WHERE id=$1",
                actor.Id,JsonSerializer.Serialize(settings,Db.Json));
        }
        await tx.CommitAsync();
        return new { settings.Profile,defaults=Games.ToDictionary(g=>g,PlanCards.DefaultInstructions),
            instructions=Games.ToDictionary(g=>g,settings.For) };
    }

    private static async Task<RoundDeck> ReadDeck(NpgsqlConnection db,Match m)
    {
        var raw = await db.Scalar("SELECT generation::text FROM rooms WHERE id=$1",m.Id);
        if (raw!=null) return JsonSerializer.Deserialize<RoundDeck>(raw,Db.Json)!;
        return new((await ReadSettings(db,m.OwnerId)).Profile,null,[]);
    }

    private static Task<int> SaveDeck(NpgsqlConnection db,string id,RoundDeck deck) =>
        db.Exec("UPDATE rooms SET generation=$2::jsonb WHERE id=$1",id,JsonSerializer.Serialize(deck,Db.Json));

    // The automatic reserve is the reviewed, family-friendly deck. Private imports
    // have no audience classification and are only used by explicit selection.
    private static async Task<Card?> Reserve(NpgsqlConnection db,Match? m,string game,PartyProfile profile,int keep=0)
    {
        if (game=="morph") throw Fault.Invalid("Il Morphing richiede immagini già preparate.");
        var candidates = await db.Rows("""
            SELECT data::text FROM starter_cards WHERE game=$1
            ORDER BY abs(difficulty-$2), CASE WHEN $3<>'' AND
                (position(lower(theme) in lower($3))>0 OR position(lower($3) in lower(theme))>0)
                THEN 0 ELSE 1 END, random()
            """,r=>r.GetString(0),game,profile.Difficulty,profile.Topic);
        Card? preferred=null;
        foreach (var json in candidates)
        {
            var card = JsonSerializer.Deserialize<Card>(json,Db.Json)!;
            if (m==null || Engine.CardAvailable(m,card))
            {
                preferred??=card;
                if(keep--<=0) return preferred;
            }
        }
        return null;
    }

    private static async Task<Card?> ReservePerson(NpgsqlConnection db,Match? match,string owner,PartyProfile profile)
    {
        // Only approved, currently active records. Never inspect drafts or other
        // owners' private sheets, and never send a list of names to clients.
        var candidates=await db.Rows("""
            SELECT p.person_id,p.sheet::text FROM people p
            WHERE (p.scope='global' OR p.owner_id=$1)
              AND EXISTS(SELECT 1 FROM portraits r WHERE r.person_id=p.person_id AND r.owner_id=p.owner_id
                  AND r.scope=p.scope AND r.active AND NOT r.mask)
            ORDER BY CASE WHEN $3<>'' AND position(lower($3) in lower(concat_ws(' ',p.sheet->>'category',
                p.sheet->>'profession',p.sheet->>'nationality',p.sheet->>'era')))>0 THEN 0 ELSE 1 END,
                abs(CASE WHEN p.sheet->>'difficulty' IN ('1','2') THEN 1
                         WHEN p.sheet->>'difficulty'='3' THEN 2 ELSE 3 END-$2), random()
            LIMIT 512
            """,r=>(Id:r.GetString(0),Sheet:r.GetString(1)),owner,profile.Difficulty,profile.Topic);
        foreach (var candidate in candidates)
        {
            try
            {
                var sheet=JsonSerializer.Deserialize<PersonSheet>(candidate.Sheet,Db.Json);
                if (sheet==null) continue;
                sheet.Validate();
                var card=CardService.ParseImport(JsonSerializer.Serialize(new Card
                {
                    Game="person",Prompt=PartyGameRules.PersonPrompt,Answer=sheet.Name,
                    Items=[..sheet.Clues],Variants=[..sheet.Aliases],Explanation=sheet.Biography
                },Db.Json));
                card.Id="person-"+candidate.Id;
                if (match==null || Engine.CardAvailable(match,card)) return card;
            }
            catch (Exception e) when (e is InvalidOperationException or JsonException or ArgumentException)
            { /* An incompatible approved sheet is skipped, never exposed in an error. */ }
        }
        return null;
    }

    private static Source Backup(string reason,string game,PlanReport? report=null) => new("fallback",
        reason+(game=="music" ? " Scelta dal catalogo del lettore." :
            " Uso il catalogo per famiglie con la difficoltà disponibile più vicina."),report?.Model??"",true,report);

    private static PartyProfile Resolve(PartyProfile? input,string? topic,int? difficulty,PartyProfile saved)
    {
        // Old clients had no consent to silently substitute a card on failure.
        if (input!=null) return input.Checked();
        return (saved with { Topic=topic ?? saved.Topic,Difficulty=difficulty ?? saved.Difficulty,Fallback=false }).Checked();
    }

    private static void RequireSubscription(string game,string? provider)
    {
        if (!Games.Contains(game) || provider is not (null or "chatgpt"))
            throw Fault.Invalid("Seleziona un gioco supportato e il tuo abbonamento ChatGPT.");
    }

    private async Task<Preparation> Prepare(Actor actor,Match? match,string game,PartyProfile profile,
        string instructions,List<MusicChoice> choices,CancellationToken ct,bool echoSong=false)
    {
        Source source;
        try
        {
            // The model only sees ephemeral positions in this request, never stable player keys.
            var aliases = choices.Select((choice,i)=>choice with { Id=$"t{i+1}" }).ToList();
            var result = await chat.Generate(actor,echoSong?"echoSong":game,profile,instructions,aliases,ct);
            if (echoSong)
            {
                // A server-issued key distinguishes this round from saved tracks at restore.
                result.Cards[0].Id="ai-"+Identity.Id();
            }
            else if (game=="music")
            {
                var index = aliases.FindIndex(c=>c.Id==result.Cards[0].Id);
                if (index<0) throw new Fault(503,"La selezione musicale non è valida.");
                result.Cards[0].Id = choices[index].Id;
            }
            var usable = result.Cards.Where(c=>match==null || (game=="music" && !echoSong) || Engine.CardAvailable(match,c)).ToList();
            if (usable.Count==0) throw new Fault(503,"La carta è già uscita in questa partita.");
            source = new("chatgpt",echoSong ? "Brano scelto e revisionato con ChatGPT per Echo." : "Carta generata e revisionata con ChatGPT.",result.Model,true,result.Report);
            return new(new(profile,source,usable.Skip(1).ToList()),usable[0]);
        }
        catch (Fault error) when (profile.Fallback && error.Status is 403 or 503 or 504 && !ct.IsCancellationRequested)
        {
            source = Backup(error.Message,game,error.Report);
        }
        // Never hold a PostgreSQL connection while waiting for the local connector.
        return new(new(profile,source,[]),null);
    }

    private async Task<JsonObject> Preview(Actor actor,Generation input,CancellationToken ct)
    {
        RequireSubscription(input.Game,input.Provider);
        if (input.Game=="morph") throw Fault.Invalid("Prepara i volti nell’archivio o importa una sequenza PNG.");
        if (input.Game=="music") throw Fault.Invalid("La prova musicale richiede il catalogo di un lettore in partita.");
        Settings settings;
        await using (var read = await pool.OpenConnectionAsync(ct)) settings = await ReadSettings(read,actor.Id);
        var profile = Resolve(input.Profile,input.Topic,input.Difficulty,settings.Profile);
        var prepared = await Prepare(actor,null,input.Game,profile,settings.For(input.Game),[],ct);
        var card = prepared.Card;
        if (card==null)
        {
            await using var db = await pool.OpenConnectionAsync(ct);
            if (input.Game=="person")
            {
                card=await ReservePerson(db,null,actor.Id,profile);
                if (card!=null) prepared=prepared with { Deck=prepared.Deck with { Result=new("fallback",
                    prepared.Deck.Result!.Message+" Indizi dall’archivio dei personaggi approvati.",
                    prepared.Deck.Result.Model,true,prepared.Deck.Result.Report) } };
            }
            card ??= await Reserve(db,null,input.Game,profile) ?? throw Fault.Invalid("Nessuna carta di riserva.");
        }
        var json = JsonSerializer.SerializeToNode(card,Db.Json)!.AsObject();
        json["generationResult"]=JsonSerializer.SerializeToNode(prepared.Deck.Result!.Public(),Db.Json);
        return json;
    }

    private static async Task<Card?> NextWord(NpgsqlConnection db,Match m)
    {
        var deck = await ReadDeck(db,m);
        while (deck.Remaining.Count>0)
        {
            var card = deck.Remaining[0];
            deck.Remaining.RemoveAt(0);
            if (!Engine.CardAvailable(m,card)) continue;
            await SaveDeck(db,m.Id,deck);
            return card;
        }
        if (deck.Result?.SourceName=="chatgpt")
        {
            if (!deck.Profile.Fallback) return null;
            await SaveDeck(db,m.Id,deck with { Result=Backup("Carte ChatGPT del turno esaurite.","words") });
        }
        // Do not consume the minimum one-card allocation of a later team.
        int keep=m.Board?.Schedule.Skip(m.Turn).Count(game=>game=="words") ?? 0;
        return await Reserve(db,m,"words",deck.Profile,keep);
    }
}
