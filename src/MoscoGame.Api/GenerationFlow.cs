using MoscoGame.Cards;
using MoscoGame.Core;
using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MoscoGame.Api;

public sealed record PartyProfile(string Topic = "", int Difficulty = 2, string Audience = "Famiglie",
    bool AdultsOnly = false, bool ExplicitContent = false)
{
    internal PartyProfile Checked()
    {
        if (Topic is not { Length: <=300 } || Topic.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(Audience) || Audience.Length>100 || Audience.Any(char.IsControl) ||
            Difficulty is <0 or >3 || (ExplicitContent && !AdultsOnly))
            throw Fault.Invalid("Controlla tema, pubblico e difficoltà. Il linguaggio esplicito richiede una platea di soli maggiorenni.");
        return this with { Topic = Topic.Trim(), Audience = Audience.Trim() };
    }
}

public sealed record SettingsChange(PartyProfile? Profile, Dictionary<string,string>? Instructions);
internal sealed record MusicChoice(string Id,string Title,string Artist);
internal sealed record ReviewedDeck(List<Card> Cards,string Model,PersonSheet[]? People=null, PlanReport? Report=null,
    PersonIssue[]? Skipped=null, SongSheet? Song=null);

public sealed partial class Rooms
{
    private static readonly string[] Games = ["words","quiz","draw","lips","discover","music","guillotine","mime","person","order"];
    private sealed record Settings(PartyProfile Profile,Dictionary<string,string> Instructions)
    {
        public string For(string game) => Instructions.GetValueOrDefault(game) ?? PlanCards.DefaultInstructions(game);
    }
    private sealed record Source(string SourceName,string Message,string Model,bool RequestedAI,PlanReport? Report=null)
    {
        public object Public() => new { source=SourceName,Message,Model,RequestedAI,Report };
    }
    private sealed record RoundDeck(PartyProfile Profile,Source? Result,string[]? Selected=null,RequestInfo? Repeat=null,int? WordDifficulty=null,Dictionary<string,GameSource>? Preferences=null);
    private sealed record Preparation(RoundDeck Deck,Card? Card,string PhotoId="");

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

    private static PartyProfile Resolve(PartyProfile? input,string? topic,int? difficulty,PartyProfile saved)
    {
        if (input!=null) return input.Checked();
        return (saved with { Topic=topic ?? saved.Topic,Difficulty=difficulty ?? saved.Difficulty }).Checked();
    }

    private static void RequireSubscription(string game,string? provider)
    {
        if (!Games.Contains(game) || provider is not (null or "chatgpt"))
            throw Fault.Invalid("Seleziona un gioco supportato e il tuo abbonamento ChatGPT.");
    }

    // Batch workers persist their own counter. Interactive requests have no
    // batch, so bound the entire operation to three reviewed proposals here.
    private static async Task<T> ReplaceInvalid<T>(Func<Task<T>> generate,CancellationToken ct)
    {
        for(int attempt=1;;attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try { return await generate(); }
            catch(Fault f) when(attempt<3 && f.Report?.CanReplace()==true) { }
        }
    }

    private async Task<Preparation> Prepare(Actor actor,Match? match,string game,PartyProfile profile,
        string instructions,List<MusicChoice> choices,CancellationToken ct,bool echoSong=false)
    {
        if(match!=null && game=="words")
            throw Fault.Invalid("Prepara le carte di Parole vietate in archivio prima della partita.");
        // The model only sees ephemeral positions in this request, never stable player keys.
        var aliases = choices.Select((choice,i)=>choice with { Id=$"t{i+1}" }).ToList();
        if(profile.Difficulty==0) profile=profile with {Difficulty=Random.Shared.Next(1,4)};
        var result = await ReplaceInvalid(() =>
            chat.Generate(actor,echoSong?"echoSong":game,profile,instructions,aliases,ct),ct);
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
        var source = new Source("chatgpt",echoSong ? "Brano scelto e revisionato con ChatGPT per Echo." : "Carta generata e revisionata con ChatGPT.",result.Model,true,result.Report);
        return new(new(profile,source),usable[0]);
    }

    private async Task<JsonObject> Preview(Actor actor,Generation input,CancellationToken ct)
    {
        RequireSubscription(input.Game,input.Provider);
        if (input.Game=="music") throw Fault.Invalid("La prova musicale richiede il catalogo di un lettore in partita.");
        Settings settings;
        await using (var read = await pool.OpenConnectionAsync(ct)) settings = await ReadSettings(read,actor.Id);
        var profile = Resolve(input.Profile,input.Topic,input.Difficulty,settings.Profile);
        var prepared = await Prepare(actor,null,input.Game,profile,settings.For(input.Game),[],ct);
        var card = prepared.Card!;
        var json = JsonSerializer.SerializeToNode(card,Db.Json)!.AsObject();
        json["generationResult"]=JsonSerializer.SerializeToNode(prepared.Deck.Result!.Public(),Db.Json);
        return json;
    }

    private static async Task<Card?> NextWord(NpgsqlConnection db,Match m)
    {
        var deck=await ReadDeck(db,m);
        // The current turn is already counted. Leave at least one distinct
        // word for each later team even after repeated passes or verdicts.
        int later=m.Board?.Schedule.Skip(m.Turn).Count(game=>game=="words") ?? 0;
        return await DrawCard(db,m,"words",deck.Profile,deck.Selected??[],later+1,preference:deck.WordDifficulty);
    }
}
