namespace MoscoGame.Cards;

// Only bounded counts and these codes may cross the PC connector boundary.
public sealed record ReviewCounts(int Proposed,int Corrected,Dictionary<string,int> Reasons)
{
    public static string Label(string code) => code switch
    {
        "weak"=>"collegamenti deboli", "ambiguous"=>"risposte ambigue", "theme"=>"fuori tema o pubblico",
        "reveal"=>"soluzione svelata", "fact"=>"fatti incerti", "invalid"=>"formato non valido",
        "duplicate"=>"duplicati", "rating"=>"valutazione mancante o non valida", "level"=>"difficoltà diversa",
        "review"=>"respinte senza motivo specifico", "full"=>"quota già completa", _=>""
    };
    public bool Valid(int limit,int? delivered=null) =>
        Proposed>=1 && Proposed<=limit && Corrected>=0 && Corrected<=Proposed &&
        Reasons!=null && Reasons.Count<=12 && Reasons.All(p=>Label(p.Key)!="" && p.Value>0 && p.Value<=Proposed) &&
        Reasons.Values.Sum()<=Proposed-Corrected && (delivered==null || Proposed-Reasons.Values.Sum()==delivered);
    public string Describe() => string.Join(" · ",Reasons.Select(p=>$"{Label(p.Key)} {p.Value}"));
}
