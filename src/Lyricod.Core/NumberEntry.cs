using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Lyricod.Core;

/// <summary>A number typed in place of a slider's value, with or without its unit ("90", "90%", "90 %").</summary>
public static partial class NumberEntry
{
    /// <summary>The number, kept to the slider's range and steps, or null for text that isn't one. Full-width digits (an input method's) count.</summary>
    public static double? Parse(string text, double min, double max, double step)
    {
        // Pasted text can hold what isn't Unicode (half of a surrogate pair), and normalising that throws.
        try { text = text.Normalize(NormalizationForm.FormKC); } catch (ArgumentException) { return null; }
        var match = Number().Match(text);
        if (!match.Success || !double.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            return null;
        return Fit(value, min, max, step);
    }

    public static double Fit(double value, double min, double max, double step) =>
        Math.Clamp(min + Math.Round((Math.Clamp(value, min, max) - min) / step, MidpointRounding.AwayFromZero) * step, min, max);

    [GeneratedRegex(@"^\s*([+-]?\d{1,9}(?:[.,]\d{1,9})?)\s*(?:%|pt)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Number();
}
