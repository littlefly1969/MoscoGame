using System.Text.RegularExpressions;

namespace MoscoGame.Core;

internal sealed class MusicModule() : ProgressiveModule("music", 45, 25)
{
    public override bool Matches(Card card, string submission) => MatchesTitle(card, submission);

    internal static bool MatchesTitle(Card card, string submission)
    {
        var response = AnswerMatching.Normalize(submission);
        // A near-match or an erroneous alias must not make the artist a valid title.
        if (response == AnswerMatching.Normalize(card.Explanation) &&
            response != AnswerMatching.Normalize(card.Answer)) return false;
        if (AnswerMatching.Matches(submission, card.Variants.Prepend(card.Answer))) return true;

        // Only a player's title may gain or lose one leading Italian article.
        // Keep the original text so numeric signs and decimal separators stay significant.
        var shorter = WithoutArticle(submission);
        foreach (var title in card.Variants.Prepend(card.Answer))
        {
            var target = WithoutArticle(title);
            if (shorter is null && target is not null && AnswerMatching.Matches(submission, [target])) return true;
            if (shorter is not null && target is null && AnswerMatching.Matches(shorter, [title])) return true;
        }
        return false;
    }

    private static string? WithoutArticle(string value)
    {
        var prefix = Regex.Match(value, @"^\s*(?:(?:il|lo|la|i|gli|le|un|uno|una)\s+|(?:l|un)['’]\s*)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return prefix.Success ? value[prefix.Length..] : null;
    }


    // Audio state changes are asynchronous. All transitions into a running
    // clock, including restore and the end of a voted pause, go through here.
    internal static string Barrier(string previous, string target) => (previous, target) switch
    {
        ("lobby" or "roundEnd" or "countdown" or "manualCountdown", "playing") => "musicStart",
        ("musicStart" or "musicResume", "playing") => "playing",
        (_, "playing") => "musicResume",
        ("playing", "pauseVote") => "musicPause",
        ("playing" or "suspended", "answering") => "musicPause",
        _ => target,
    };
}

public static partial class Engine
{
    // The transport verifies the track and expected playback state first.
    // Window changes on every transition, fencing stale or duplicate replies.
    public static bool ConfirmMusic(Match match, string window, DateTimeOffset now,
        string? playbackTitle=null, string? playbackArtist=null)
    {
        if (match.Game != "music" || window != match.Window ||
            match.MusicPendingSince is not { } since || now < since) return false;
        var target = match.Phase switch
        {
            "musicStart" or "musicResume" => "playing",
            "musicPause" when match.PauseVote is not null => "pauseVote",
            "musicPause" when match.AnswerTeamId.Length > 0 => "answering",
            _ => null,
        };
        if (target is null) return false;
        if (playbackTitle!=null || playbackArtist!=null)
        {
            // Only the first verified PLAYING can replace a song. The opaque card
            // ID remains the transport key through buzz, restore and stop.
            if (match.Phase!="musicStart" || match.Card is not {Game:"music",MusicSubstituted:false} card ||
                playbackTitle is null || !MusicLabel(playbackTitle) ||
                !string.IsNullOrEmpty(playbackArtist) && !MusicLabel(playbackArtist)) return false;
            card.Answer=playbackTitle.Trim();
            card.Explanation=playbackArtist?.Trim() ?? "";
            card.MusicSubstituted=true;
            card.Variants.Clear();
            card.SongFacts=null;
            card.ArchiveSongId=null;
            card.Items.Clear();
            var key=CardKey(card);
            if(!match.UsedCardKeys.Contains(key)) match.UsedCardKeys.Add(key);
        }
        SetPhase(match, target, now);
        return true;
    }

    private static bool MusicLabel(string label) => label.Length is >0 and <=200 &&
        !label.Contains("://") && !label.Contains("data:",StringComparison.OrdinalIgnoreCase) &&
        !label.Any(c=>c is '<' or '>' || char.IsControl(c) ||
            char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format) &&
        AnswerMatching.Normalize(label).Length>0;

    public static bool HoldMusic(Match match, string window, DateTimeOffset now)
    {
        if (match.Game != "music" || window != match.Window ||
            match.Phase is "suspended" or "lobby" || IsClosed(match.Phase)) return false;
        Suspend(match, now);
        return true;
    }
}
