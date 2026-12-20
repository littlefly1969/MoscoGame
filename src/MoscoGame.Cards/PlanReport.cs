using MoscoGame.Core;

namespace MoscoGame.Cards;

// Only bounded counters and recognised codes cross the connector boundary.
// They describe the last failed group, never the text or a guessed reason.
public sealed record QuizIssue(string Rule,int Level=0,int Invalid=0,int Subject=0)
{
    public bool IsValid() => Rule=="group"
        ? Level is >=0 and <=8 && Invalid is >=0 and <=8 && Subject is >=0 and <=8 &&
          Level+Invalid+Subject is >=1 and <=EditorialRequest.MaxCount
        : Level==0 && Invalid==0 && Subject==0 && Rule is "plan" or "planRejected" or "ratings" or "review";

    public string Describe() => Rule switch
    {
        "plan"=>"nessun nuovo soggetto utilizzabile nel piano",
        "planRejected"=>"piano respinto dal revisore",
        "ratings"=>"valutazioni di difficoltà mancanti o non allineate alle domande",
        "group"=>string.Join(" · ", new[] {
            Level>0 ? $"difficoltà diversa dal livello richiesto · {Level}" : null,
            Invalid>0 ? $"domande non valide · {Invalid}" : null,
            Subject>0 ? $"risposte fuori piano o ripetute · {Subject}" : null
        }.Where(v=>v!=null)),
        _=>"il revisore ha respinto la proposta senza indicare il motivo"
    };
}

// Shared by the private worker and the optional PC connector. Never forward a
// provider's raw error, prompt, output, account identifier or request headers.
public sealed record PlanReport(string Model, string Stage, string Reason,
    long? GenerationMs, long? ReviewMs, long TotalMs, int? HttpStatus = null, string? ProviderCode = null)
{
    public PersonIssue? Issue { get; init; }
    public SketchIssue? DrawingIssue { get; init; }
    public WordIssue? WordIssue { get; init; }
    public CardIssue? CardIssue { get; init; }
    public QuizIssue? QuizIssue { get; init; }
    public GuillotineIssue? GuillotineIssue { get; init; }

    public ReviewCounts? Counts {get;init;}
    public string? ResponseModel {get;init;}
    public string? Effort {get;init;}
    public static bool ModelName(string? name) => name is {Length:>0 and <=100} &&
        name.All(c=>char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
    public static bool KnownEffort(string? effort) =>
        effort is "none" or "minimal" or "low" or "medium" or "high" or "xhigh" or "max" or "ultra";

    // Only completed content checks are eligible. Never retry transport or provider failures.
    public bool CanReplace() => Stage == "validate" && Reason is ("invalid" or "json" or "format" or "rejected") &&
        HttpStatus == null && ProviderCode == null;

    public static string? KnownCode(string? code) => code switch
    {
        "subscription_sharing_usage_limit_exceeded" or "subscription_sharing_user_not_eligible" or
        "subscription_sharing_usage_unavailable" or "subscription_sharing_unsupported_capability" or
        "subscription_sharing_route_not_supported" or "subscription_sharing_invalid_user" or
        "subscription_sharing_user_unavailable" or "chatpass_v2_scope_not_authorized" or
        "chatpass_v2_invalid_authorization_context" or "model_not_found" or "unsupported_model" or
        "invalid_request_error" or "unsupported_parameter" or "invalid_value" or "invalid_token" or
        "invalid_grant" or "invalid_client" or "invalid_refresh_token" or "token_expired" or
        "refresh_token_expired" or "refresh_token_invalidated" or "refresh_token_reused" or
        "rate_limit_exceeded" or "insufficient_quota" or "server_error" or "context_length_exceeded" or
        "max_output_tokens" or "content_filter" => code,
        _ => null
    };

    // The local connector is outside the trust boundary. Ignore invalid diagnostics,
    // never use telemetry as proof of a successful generation.
    public bool Matches(string model, bool success) =>
        (ResponseModel==null || ModelName(ResponseModel)) && (Effort==null || KnownEffort(Effort)) &&
        (Counts==null || Counts.Valid(12,success?null:0)) &&
        (GuillotineIssue == null || QuizIssue==null && !success && Stage=="validate" &&
            Reason=="rejected" && GuillotineIssue.IsValid()) &&
        (QuizIssue == null || !success && Stage=="validate" && Reason=="rejected" && QuizIssue.IsValid()) &&
        (Issue == null || !success && Stage == "validate" && Reason == "invalid" && Issue.IsValid()) &&
        (DrawingIssue == null || Issue==null && !success && Stage=="validate" && Reason=="invalid" && DrawingIssue.IsValid()) &&
        (WordIssue == null || Issue == null && DrawingIssue == null && !success && Stage == "validate" &&
            Reason == "invalid" && WordIssue.IsValid()) &&
        (CardIssue == null || Issue == null && DrawingIssue == null && WordIssue == null && !success &&
            Stage == "validate" && Reason == "invalid" && CardIssue.IsValid()) &&
        Model == model && TotalMs is >= 0 and <= 240000 &&
        GenerationMs is not < 0 && ReviewMs is not < 0 &&
        (GenerationMs ?? 0) <= TotalMs && (ReviewMs ?? 0) <= TotalMs - (GenerationMs ?? 0) &&
        (ReviewMs == null || GenerationMs != null) &&
        (HttpStatus is null or (>= 400 and <= 599) ||
            !success && Stage is ("generate" or "review") && HttpStatus is >= 200 and <= 299 &&
            Reason is ("stream" or "stream_html" or "stream_json" or "stream_empty" or "stream_error" or
                "quota" or "incomplete" or "empty" or "json")) && ProviderCode == KnownCode(ProviderCode) &&
        (success ? Stage == "done" && Reason == "ok" && GenerationMs != null && ReviewMs != null &&
            HttpStatus == null && ProviderCode == null :
            Stage is "setup" or "renew" or "models" or "generate" or "review" or "validate" or "delivery" &&
            Reason is "timeout" or "network" or "http" or "json" or "rejected" or "format" or "invalid" or
                "size" or "stream_size" or "event_size" or "text_size" or
                "incomplete" or "empty" or "stream" or "failed" or "login" or "quota" or "access" or
                "stream_html" or "stream_json" or "stream_empty" or "stream_error");

    public string Describe()
    {
        var phase = Stage switch
        {
            "renew" => "Rinnovo sessione", "models" => "Elenco modelli", "generate" => "Generazione",
            "review" => "Revisione", "validate" => "Controllo carta", "delivery" => "Consegna",
            _ => "Preparazione"
        };
        var detail = Reason switch
        {
            "timeout" => "tempo disponibile esaurito", "network" => "connessione interrotta",
            "login" => "rinnova l’accesso a ChatGPT", "access" => "accesso negato per questa operazione",
            "quota" => "limite di utilizzo raggiunto", "http" => "richiesta rifiutata dal servizio",
            "json" => "risposta JSON non leggibile", "size" => "risposta troppo grande",
            "stream_size" => "il flusso di eventi ChatGPT supera il limite complessivo",
            "event_size" => "un singolo evento ChatGPT supera il limite",
            "text_size" => "il testo prodotto supera il limite della prova",
            "stream" => "formato di risposta non riconosciuto",
            "stream_html" => "ricevuta una pagina HTML al posto degli eventi ChatGPT",
            "stream_json" => "ricevuto JSON senza il flusso di eventi ChatGPT",
            "stream_empty" => "il servizio non ha inviato dati",
            "stream_error" => "il servizio ha restituito un errore al posto degli eventi",
            "empty" => "risposta vuota",
            "incomplete" => "risposta interrotta o incompleta",
            "rejected" when Counts?.Valid(12,0)==true => Counts.Describe(),
            "rejected" when GuillotineIssue?.IsValid()==true => GuillotineIssue.Describe(),
            "rejected" when QuizIssue?.IsValid()==true => QuizIssue.Describe(),
            "rejected" => "carta respinta dal revisore",
            "format" => "la revisione non contiene una carta completa",
            "invalid" when Issue?.IsValid()==true => Issue.Describe(),
            "invalid" when DrawingIssue?.IsValid()==true => DrawingIssue.Describe(),
            "invalid" when WordIssue?.IsValid()==true => WordIssue.Describe(),
            "invalid" when CardIssue?.IsValid()==true => CardIssue.Describe(),
            "invalid" => "dati incompatibili con le regole della prova",
            _ => "operazione non riuscita"
        };
        var code = $"CHAT_{Stage}_{Reason}".ToUpperInvariant();
        if (HttpStatus != null) code += $" · HTTP {HttpStatus}";
        if (ProviderCode != null) code += $" · {ProviderCode}";
        return $"{phase} · {detail} ({code}).";
    }
}
