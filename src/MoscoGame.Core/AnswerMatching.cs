using System.Globalization;
using System.Text;

namespace MoscoGame.Core;

internal static class AnswerMatching
{
    // Board solutions keep accents, punctuation and order. Normalize case,
    // Unicode composition, keyboard apostrophes and spaces between words.
    internal static bool Exact(string answer, string solution) =>
        string.Equals(Compact(answer), Compact(solution), StringComparison.OrdinalIgnoreCase);

    private static string Compact(string value) =>
        string.Join(' ', value.Normalize().Replace('’', '\'').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    internal static bool Matches(string answer, IEnumerable<string> acceptedAnswers)
    {
        var normalized = Normalize(answer);
        if (normalized.Length == 0) return false;
        var actual = normalized.Split(' ');
        var numeric = answer.Any(char.IsDigit);
        foreach (var candidate in acceptedAnswers)
        {
            // A sign or decimal separator can change the value of a number.
            if (numeric || candidate.Any(char.IsDigit))
            {
                if (Exact(answer, candidate)) return true;
                continue;
            }
            var expected = Normalize(candidate);
            if (normalized == expected) return true;
            var words = expected.Split(' ');
            if (words.Length != actual.Length) continue;
            var different = words.Zip(actual).Where(pair => pair.First != pair.Second).Take(2).ToArray();
            if (different.Length == 1 && different[0].First.Length >= 5 &&
                OneTypo(different[0].First, different[0].Second)) return true;
        }
        return false;
    }

    // At most one insertion, deletion, substitution or adjacent transposition.
    private static bool OneTypo(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        if (a.Length > b.Length) return OneTypo(b, a);
        if (b.Length - a.Length > 1) return false;
        var i = a.CommonPrefixLength(b);
        if (a.Length < b.Length) return a[i..].SequenceEqual(b[(i + 1)..]);
        if (i == a.Length) return true;
        return a[(i + 1)..].SequenceEqual(b[(i + 1)..])
            || (i + 1 < a.Length && a[i] == b[i + 1] && a[i + 1] == b[i]
                && a[(i + 2)..].SequenceEqual(b[(i + 2)..]));
    }

    internal static string Normalize(string value)
    {
        var result = new StringBuilder(value.Length);
        var separatorPending = false;

        foreach (var character in value.Normalize(NormalizationForm.FormD).EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(character))
            {
                if (separatorPending)
                {
                    result.Append(' ');
                    separatorPending = false;
                }

                result.Append(Rune.ToUpperInvariant(character).ToString());
            }
            else if (Rune.GetUnicodeCategory(character) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark))
            {
                separatorPending = result.Length > 0;
            }
        }

        return result.ToString();
    }
}
