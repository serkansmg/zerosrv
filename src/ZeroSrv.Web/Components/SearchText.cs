using System.Globalization;
using System.Text;

namespace ZeroSrv.Web.Components;

/// <summary>Search in lists. Ignores case and accents, so that "adsiz" also finds "Adsız".</summary>
public static class SearchText
{
    public static bool Matches(string term, params IEnumerable<string?> texts)
    {
        if (term.Length == 0) return true;
        var folded = Fold(term);
        return texts.Any(t => t is not null && Fold(t).Contains(folded, StringComparison.Ordinal));
    }

    private static string Fold(string text)
    {
        var folded = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            // The dotless ı is a letter of its own, not an i with an accent.
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                folded.Append(c == 'ı' ? 'i' : char.ToLowerInvariant(c));
        }
        return folded.ToString();
    }
}
