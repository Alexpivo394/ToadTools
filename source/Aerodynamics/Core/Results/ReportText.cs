using System.Globalization;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Physics;

namespace Aerodynamics.Core.Results;

/// <summary>Тексты и форматы отчёта (русская культура, округление — половина от нуля).</summary>
public static class ReportText
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("ru-RU");

    public static double Round(double value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero);

    /// <summary>«12,3 Па».</summary>
    public static string Pa(double value) => Round(value, 1).ToString("N1", Culture) + " Па";

    /// <summary>Потери: 1 знак, а если ненулевое значение округляется до 0,0 — 2 знака.</summary>
    public static string Loss(double value)
    {
        if (Math.Abs(value) <= 1e-12)
            return 0.0.ToString("N1", Culture);
        var one = Round(value, 1);
        return one == 0 ? Round(value, 2).ToString("N2", Culture) : one.ToString("N1", Culture);
    }

    public static double FlowM3H(double flowM3S) => Round(flowM3S * 3600, 0);

    public static string Flow(double flowM3S) => FlowM3H(flowM3S).ToString("N0", Culture);

    public static string Velocity(double v) => Round(v, 2).ToString("N2", Culture);

    public static string Zeta(double? zeta) => zeta is { } z ? z.ToString("0.###", Culture) : "";

    public static string Percent(double p) => p.ToString("0.##", Culture);

    public static string Temperature(double celsius) => celsius.ToString("0.#", Culture) + " °C";

    public static string Density(double rho) => rho.ToString("0.000", Culture);

    /// <summary>«1,81·10⁻⁵».</summary>
    public static string Viscosity(double mu)
    {
        var exponent = (int)Math.Floor(Math.Log10(mu));
        var mantissa = mu / Math.Pow(10, exponent);
        return $"{mantissa.ToString("0.00", Culture)}·10{Superscript(exponent)}";
    }

    /// <summary>Подсказка под полем температуры: «ρ = 1,204 кг/м³, μ = 1,81·10⁻⁵ Па·с».</summary>
    public static string AirHint(AirProperties air) => $"ρ = {Density(air.Density)} кг/м³, μ = {Viscosity(air.Viscosity)} Па·с";

    /// <summary>Тип элемента для таблиц; у участка — с номером «[уч.2/3]».</summary>
    public static string TypeText(AirElement e)
    {
        var name = string.IsNullOrWhiteSpace(e.TypeName) ? e.FamilyName : e.TypeName;
        if (string.IsNullOrWhiteSpace(name))
            name = e.CategoryName;
        if (e.Kind == AirElementKind.Fitting && !string.IsNullOrWhiteSpace(e.FittingKindText) && name != e.FittingKindText)
            name = $"{e.FittingKindText} · {name}";
        return e.SourceElementId != 0 ? $"{name} [уч.{e.SegmentIndex + 1}/{e.SegmentCount}]" : name;
    }

    public static string LengthText(AirElement e) => e.IsDuct ? Round(e.LengthM, 2).ToString("N2", Culture) : "-";

    /// <summary>Число основных участков: различные N в номерах «N.M».</summary>
    public static int SectionCount(PathResult? main) =>
        main is null || main.Items.Count == 0 ? 0 : Math.Max(1, main.Items.Select(i => i.SectionNumber.Split('.')[0]).Distinct().Count());

    /// <summary>Строка сводки отчёта (02 §9.7, М1, О12).</summary>
    public static string Summary(SystemResult r, PathResult? main, string? manualRange = null)
    {
        var chains = r.Groups.Sum(g => g.AllChains.Count);
        var maxFlow = r.AllElements.Select(l => l.FlowM3S).DefaultIfEmpty(0).Max();
        var prefix = manualRange is null ? "" : $"Ручной участок: {manualRange}; ";
        return prefix +
               $"Типов системы: {Math.Max(1, r.Groups.Count)}; цепочек: {chains}; основных участков: {SectionCount(main)}; элементов: {r.AllElements.Count}; " +
               $"температура: {Temperature(r.Air.TemperatureC)}; плотность: {Density(r.Air.Density)} кг/м3; макс. расход: {Flow(maxFlow)} м3/ч";
    }

    private static string Superscript(int value)
    {
        const string digits = "⁰¹²³⁴⁵⁶⁷⁸⁹";
        var text = Math.Abs(value).ToString(CultureInfo.InvariantCulture);
        var result = string.Concat(text.Select(c => digits[c - '0']));
        return value < 0 ? "⁻" + result : result;
    }
}
