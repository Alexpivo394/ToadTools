using Autodesk.Revit.DB.Mechanical;
using System.Globalization;
using System.Text.RegularExpressions;
using Aerodynamics.Core.Model;

namespace Aerodynamics.Revit;

/// <summary>Вид фасонной части: по PartType семейства, при неопределённом — по подстрокам имени (Р12).</summary>
internal static class FittingKindReader
{
    private static readonly Regex AngleInName = new(@"(\d+(?:[.,]\d+)?)\s*(?:°|град)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static FittingKind Read(FamilyInstance? instance, string familyName, string typeName, int connectorsWithArea)
    {
        var name = (string.IsNullOrWhiteSpace(familyName) ? typeName : familyName).ToLowerInvariant();
        if (name.Contains("объединение"))
            return FittingKind.Union;

        if (instance?.MEPModel is MechanicalFitting fitting)
        {
            var byPart = FromPartType(fitting.PartType);
            if (byPart is { } kind)
                return kind;
        }

        var byName = FromName(name);
        return byName == FittingKind.Other && connectorsWithArea <= 1 ? FittingKind.Cap : byName;
    }

    private static FittingKind? FromPartType(PartType part) => part switch
    {
        PartType.Elbow => FittingKind.Elbow,
        PartType.Tee or PartType.Wye or PartType.LateralTee or PartType.Pants => FittingKind.Tee,
        PartType.Transition => FittingKind.Transition,
        PartType.Cross or PartType.LateralCross => FittingKind.Cross,
        PartType.Cap or PartType.EndCap => FittingKind.Cap,
        PartType.Union or PartType.PipeFlange or PartType.PipeMechanicalCoupling => FittingKind.Union,
        PartType.TapPerpendicular or PartType.TapAdjustable or PartType.SpudPerpendicular or PartType.SpudAdjustable => FittingKind.Tap,
        _ => null
    };

    /// <summary>Подстроки имени семейства (01 §3.4); ниппели, разделители, муфты и фланцы — проходные.</summary>
    public static FittingKind FromName(string lower)
    {
        if (Has(lower, "тройник", "троник", "tee"))
            return FittingKind.Tee;
        if (Has(lower, "врез", "tap", "takeoff"))
            return FittingKind.Tap;
        if (Has(lower, "переход", "адаптер", "transition", "reducer", "adapter"))
            return FittingKind.Transition;
        if (Has(lower, "отвод", "elbow", "bend"))
            return FittingKind.Elbow;
        if (Has(lower, "заглуш", "end cap", "endcap", "duct cap", "plug", "blank") || (lower.Contains("cap") && !lower.Contains("capacity")))
            return FittingKind.Cap;
        if (Has(lower, "ниппел", "nipple", "разделител", "муфт", "coupling", "union", "фланец", "flange"))
            return FittingKind.Union;
        return FittingKind.Other;
    }

    public static string Text(FittingKind kind) => kind switch
    {
        FittingKind.Elbow => "Отвод",
        FittingKind.Transition => "Переход",
        FittingKind.Tee => "Тройник",
        FittingKind.Tap => "Врезка",
        FittingKind.Cross => "Крестовина",
        FittingKind.Cap => "Заглушка",
        FittingKind.Union => "Муфта",
        _ => "Соединительная деталь"
    };

    /// <summary>Угол из имени — только число с «°» или «град» (К5).</summary>
    public static double? AngleFromName(string text)
    {
        var m = AngleInName.Match(text);
        if (!m.Success)
            return null;
        var value = double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        return value is > 0 and <= 180 ? value : null;
    }

    private static bool Has(string text, params string[] words) => words.Any(text.Contains);
}
