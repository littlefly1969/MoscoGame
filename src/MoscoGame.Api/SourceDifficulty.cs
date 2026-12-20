namespace MoscoGame.Api;

// These codes belong to a per-game source, not a card. Only individual levels
// ever reach the model. In a party profile, zero means no preferred level.
internal static class SourceDifficulty
{
    internal const int Profile=0, Easy=1, Medium=2, Hard=3, EasyMedium=4, MediumHard=5, All=6;
    private const int LegacyAll=-1;

    internal static bool Valid(int level) => level is LegacyAll or >=Profile and <=All;
    internal static int Normalize(int level) => level==LegacyAll ? All : level;

    // Freeze the effective archive preference when starting a round or board.
    internal static int Archive(int level,int fallback) =>
        level==Profile ? (fallback==0 ? All : fallback) : Normalize(level);

    internal static int Target(int level,int fallback) => Normalize(level) switch {
        Profile=>fallback, All=>0, EasyMedium=>Random.Shared.Next(Easy,Medium+1),
        MediumHard=>Random.Shared.Next(Medium,Hard+1), _=>level
    };

    internal static (int Low,int High) Bounds(int level) => Normalize(level) switch {
        Profile or All=>(0,Hard), EasyMedium=>(Easy,Medium), MediumHard=>(Medium,Hard), _=>(level,level)
    };

    internal static int Distance(int value,int level)
    {
        var (low,high)=Bounds(level);
        return Math.Max(0,Math.Max(low-value,value-high));
    }
}
