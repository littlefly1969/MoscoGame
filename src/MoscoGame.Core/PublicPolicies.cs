namespace MoscoGame.Core;

public sealed record PublicPolicy
{
    public int PenaltyPoints { get; set; } = 1;
    public int SkipWindows { get; set; }
    public int FinalSeconds { get; set; }
    public bool ReadmitFinal { get; set; }
}

public sealed class PublicPolicies
{
    public PublicPolicy Defaults { get; set; } = new();
    public Dictionary<string, PublicPolicy> Overrides { get; set; } = [];
}

public static partial class Engine
{
    private static PublicPolicies CopyPolicies(PublicPolicies policies) => new()
    {
        Defaults = policies.Defaults with { },
        Overrides = policies.Overrides.ToDictionary(p => p.Key, p => p.Value with { })
    };

    public static PublicPolicies ValidatePolicies(PublicPolicies? policies)
    {
        static bool Valid(PublicPolicy? rule) => rule is
        {
            PenaltyPoints: >= 0 and <= 10,
            SkipWindows: >= 0 and <= 10,
            FinalSeconds: >= 0 and <= 60
        };

        if (policies is null || !Valid(policies.Defaults) || policies.Overrides is null ||
            policies.Overrides.Any(pair => !Valid(pair.Value) || !Games.Any(g => g.Public && g is not SimultaneousModule && g.Key == pair.Key)))
            throw new InvalidOperationException("Regole non valide. Per le prove comuni scegli da 0 a 10 punti, da 0 a 10 riaperture e da 0 a 60 secondi finali.");
        return CopyPolicies(policies);
    }

    private static void ConfigurePolicies(Match match, PublicPolicies policies)
    {
        match.Policies = policies;
        match.PoliciesConfigured = true;
    }

    private static PublicPolicy ActivePolicy(Match match) =>
        match.Policies.Overrides.GetValueOrDefault(match.Game) ?? match.Policies.Defaults;

    private static void BeginPublicRound(Match match, GameModule module, Move move, int seconds)
    {
        ClearSkips(match);
        match.FinalPhase = false;
        match.FinalSeconds = 0;
        match.FrameCount = module.Key == "morph" ? seconds : 0;
        match.Skip = false;
        if (!module.Public || module is SimultaneousModule) return;

        if (!match.PoliciesConfigured)
        {
            // Pre-policy clients send only a boolean; their rounds have no extra time.
            match.Policies = new PublicPolicies { Defaults = new PublicPolicy { SkipWindows = move.Skip ? 1 : 0 } };
        }
        var rule = ActivePolicy(match);
        match.Skip = rule.SkipWindows > 0;
        match.FinalSeconds = module.Key == "morph" ? rule.FinalSeconds : Math.Min(rule.FinalSeconds, seconds);
    }

    private static int FrameCount(Match match) => match.Game == "zoom" ? match.Card?.Frames.Count ?? 0 : match.Game != "morph" ? 0 :
        match.FrameCount > 0 ? match.FrameCount : match.Card?.Frames.Count ?? 0;

    // Relative to ClockStartedAt, just like TotalTicks. During a pause no deadline is scheduled.
    public static long? UntilFinalTicks(Match match) =>
        match.Phase == "playing" && match.ClockStartedAt.HasValue && !match.FinalPhase && match.FinalSeconds > 0
            ? Math.Max(0, match.TotalTicks - match.FinalSeconds * TimeSpan.TicksPerSecond)
            : null;

    private static void EnterFinal(Match match)
    {
        match.FinalPhase = true;
        if (ActivePolicy(match).ReadmitFinal) ClearSkips(match);
    }

    private static void ClearSkips(Match match)
    {
        match.SkippedTeamId = "";
        match.SkipRemaining.Clear();
        match.SkipOrder.Clear();
    }

    private static Dictionary<string, int> VisibleSkips(Match match)
    {
        if (IsClosed(match.Phase)) return [];
        // Pre-policy persisted matches carried at most a single exclusion.
        if (match.SkipRemaining.Count == 0 && match.SkippedTeamId.Length > 0)
            return new() { [match.SkippedTeamId] = 1 };
        return new(match.SkipRemaining);
    }

    internal static void Penalize(Match match, string teamId, string reason, string actorId)
    {
        var policy = ActivePolicy(match);
        if (policy.PenaltyPoints > 0)
            AddScore(match, teamId, -policy.PenaltyPoints, reason, actorId, isResult: true);

        // Only a confirmed failed attempt consumes a window for the excluded
        // teams. A pause, a vote, a duplicate notification or a restore cannot.
        match.SkippedTeamId = "";
        foreach (var team in match.SkipOrder.ToArray())
        {
            if (--match.SkipRemaining[team] > 0) continue;
            match.SkipRemaining.Remove(team);
            match.SkipOrder.Remove(team);
        }

        int windows = match.PoliciesConfigured ? policy.SkipWindows : match.Skip ? 1 : 0;
        if (windows == 0) return;
        match.SkipRemaining[teamId] = windows;
        match.SkipOrder.Add(teamId);
        if (match.Teams.All(t => match.SkipRemaining.ContainsKey(t.Id)))
        {
            match.SkipRemaining.Remove(match.SkipOrder[0]);
            match.SkipOrder.RemoveAt(0);
        }
        if (match.SkipRemaining.Count == 1) match.SkippedTeamId = match.SkipOrder[0];
    }
}
