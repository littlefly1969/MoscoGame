namespace MoscoGame.Core;

// Only reusable rules belong here. Players, sources, consent and victory
// conditions are choices for a particular match.
public sealed record BoardSettings(int Interval = 8, int Countdown = 3, string Confirmation = "executor", bool Variety = true);

public sealed record GameSettings(BoardSettings Board, PublicPolicies Policies,
    Dictionary<string, TrialRule> Trials, Dictionary<string, List<VisibilityRule>> Visibility, long Revision = 0);

public static partial class Engine
{
    // Use the ordinary engine validators both when saving and when copying a
    // profile into a new room. Existing rooms never read the live profile.
    public static void ApplyGameSettings(Match match, GameSettings settings)
    {
        if (match.Phase != "lobby" || match.Turn != 0 ||
            settings.Board is not { Interval: >= 2 and <= 60, Countdown: >= 1 and <= 10, Confirmation: "executor" or "all" } ||
            settings.Visibility is null || settings.Trials is null)
            throw new InvalidOperationException("Controlla i tempi e le modalità di avvio del tabellone.");
        match.BoardSettings = settings.Board;
        ConfigurePolicies(match, ValidatePolicies(settings.Policies));
        foreach (var (game, rule) in settings.Trials)
        {
            if (rule is null) throw new InvalidOperationException("Regola della prova mancante.");
            SetTrials(match, new Move { Type = "start", Game = game, Trials = new() { [game] = rule } });
        }
        foreach (var (game, rules) in settings.Visibility)
            ChangeVisibility(match, new Move { Type = "visibility", Game = game, Rules = rules });
    }
}
