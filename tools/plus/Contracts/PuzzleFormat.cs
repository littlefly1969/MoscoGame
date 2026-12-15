// SPDX-License-Identifier: GPL-3.0-only
// Adapted for standalone use on 2026-12-15 from MoscoGame 7412e6e.
namespace MoscoGame.Core;

public static class PuzzleFormat
{
    public static bool IsValidLips(string answer) =>
        answer is { Length: > 0 and <= 48 } && answer.Split(' ') is { Length: <= 6 } words &&
        words.All(IsWord);

    public static bool IsValidDiscover(string prompt, string answer)
    {
        if (prompt is not { Length: > 0 and <= 60 } || answer is not { Length: > 0 and <= 55 }) return false;
        var words = answer.Split(' ');
        if (words.Length is < 3 or > 9 || words.Any(word => word.Length > 12 || !IsWord(word))) return false;
        if (answer.Where(IsLetter).Select(char.ToUpperInvariant).Distinct().Count() < 3) return false;

        // A short clue is allowed to share articles and prepositions with the phrase.
        var clue = AnswerMatching.Normalize(prompt);
        var phrase = AnswerMatching.Normalize(answer);
        return clue.Any(char.IsLetter) && !(" " + clue + " ").Contains(" " + phrase + " ", StringComparison.Ordinal);
    }

    private static bool IsWord(string word)
    {
        if (word.Length == 0 || !IsLetter(word[0])) return false;
        for (var index = 1; index < word.Length; index++)
        {
            if (IsLetter(word[index])) continue;
            if (index == word.Length - 1) return word[index] is '.' or ',' or '!' or '?' or '\'' or '’';
            if (word[index] is not ('\'' or '’' or '-') || !IsLetter(word[index + 1])) return false;
        }
        return true;
    }

    private static bool IsLetter(char c) =>
        char.IsAsciiLetter(c) || "àèéìòùÀÈÉÌÒÙ".Contains(c);
}
