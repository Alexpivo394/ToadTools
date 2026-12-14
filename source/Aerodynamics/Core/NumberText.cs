using System.Globalization;

namespace Aerodynamics.Core;

/// <summary>Числа из полей ввода: принимаются и «,», и «.» (О9).</summary>
public static class NumberText
{
    public static bool TryParse(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var normalized = text!.Trim().Replace(" ", "").Replace(" ", "").Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
