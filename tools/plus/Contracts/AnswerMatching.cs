// SPDX-License-Identifier: GPL-3.0-only
// Adapted for standalone use on 2026-12-15 from MoscoGame 7412e6e.
using System.Globalization;
using System.Text;

namespace MoscoGame.Core;

internal static class AnswerMatching
{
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
