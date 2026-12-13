using System.Globalization;
using System.Text;

namespace MoscoGame.Core;

internal static class AnswerMatching
{
    internal static bool Matches(string? answer, IEnumerable<string> acceptedAnswers)
    {
        if (string.IsNullOrWhiteSpace(answer))
        {
            return false;
        }

        var normalized = Normalize(answer);
        return normalized.Length > 0 && acceptedAnswers.Any(candidate => Normalize(candidate) == normalized);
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
