namespace MoscoGame.Cards;

// Only recognised reasons and small counts may travel in a diagnostic.
// In particular, never persist the reviewer's free text or a proposed solution.
public sealed record GuillotineIssue(string Rule, int Easy=0, int Medium=0, int Hard=0,
    int Invalid=0, int Subject=0, string? InvalidRule=null)
{
    public static GuillotineIssue Review(string? reason, bool planning) => new(reason switch
    {
        "weak" or "ambiguous" or "duplicate" or "theme" or "reveal" => reason,
        _ => planning ? "planRejected" : "review"
    });

    public bool IsValid()
    {
        int[] counts = [Easy,Medium,Hard,Invalid,Subject];
        if(counts.Any(n=>n<0 || n>EditorialRequest.MaxCount)) return false;
        if(Rule=="group")
            return counts.Sum() is >=1 and <=EditorialRequest.MaxCount &&
                (InvalidRule==null || Invalid>0 && new CardIssue(InvalidRule).IsValid());
        return counts.Sum()==0 && InvalidRule==null && Rule is
            "plan" or "planRejected" or "review" or "weak" or "ambiguous" or "duplicate" or "theme" or "reveal" or "ratings";
    }

    public string Describe() => Rule switch
    {
        "plan"=>"nessuna nuova soluzione utilizzabile nel piano",
        "planRejected"=>"piano respinto senza un motivo specifico",
        "weak"=>"il revisore ha trovato collegamenti forzati fra indizi e soluzione",
        "ambiguous"=>"il revisore ha trovato più soluzioni per l’insieme dei cinque indizi",
        "duplicate"=>"il revisore ha rilevato soluzioni già usate",
        "theme"=>"le proposte non rispettano tema o pubblico",
        "reveal"=>"un indizio svela la soluzione",
        "ratings"=>"valutazioni mancanti, fuori scala o non allineate alle carte",
        "group"=>string.Join(" · ", new[] {
            Easy+Medium+Hard>0 ? $"livelli non disponibili per questo gruppo (facili {Easy}, medie {Medium}, difficili {Hard})" : null,
            Invalid>0 ? $"carte non valide {Invalid}" + (InvalidRule==null ? "" : $" · {new CardIssue(InvalidRule).Describe()}") : null,
            Subject>0 ? $"soluzioni ripetute o fuori piano {Subject}" : null
        }.Where(s=>s!=null)),
        _=>"il revisore ha respinto le proposte senza indicare il motivo"
    };
}
