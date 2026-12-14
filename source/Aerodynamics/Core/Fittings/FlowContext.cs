using Aerodynamics.Core.Model;

namespace Aerodynamics.Core.Fittings;

/// <summary>Как воздух проходит фасонную часть на расчётном пути.</summary>
public enum FlowMode
{
    Pass,
    Branch,
    Expansion,
    Contraction
}

/// <summary>
/// Контекст фасонной части на конкретном пути: расходы и сечения входа, выхода и ответвления.
/// Строится на каждый путь отдельно и не меняет элемент.
/// </summary>
public sealed record FlowContext(
    double InFlow,
    double OutFlow,
    double BranchFlow,
    Section? InSection,
    Section? OutSection,
    Section? BranchSection,
    FlowMode Mode,
    bool IsSupply)
{
    /// <summary>Сквозной проход одного расхода от сечения <paramref name="from"/> к <paramref name="to"/>.</summary>
    public static FlowContext Through(double flow, Section from, Section to, FlowMode mode = FlowMode.Pass, bool isSupply = true) =>
        new(flow, flow, 0, from, to, null, mode, isSupply);

    public double InArea => InSection?.Area ?? 0;
    public double OutArea => OutSection?.Area ?? 0;
    public double BranchArea => BranchSection?.Area ?? 0;
}

/// <summary>Минимум и максимум среди положительных значений (0, если положительных нет).</summary>
public static class Positive
{
    public static double Min(params double[] values)
    {
        var result = 0.0;
        foreach (var v in values)
            if (v > 0 && (result == 0 || v < result))
                result = v;
        return result;
    }

    public static double Max(params double[] values)
    {
        var result = 0.0;
        foreach (var v in values)
            if (v > result)
                result = v;
        return result;
    }

    /// <summary>Q/A, если обе величины положительны, иначе 0.</summary>
    public static double Velocity(double flow, double area) => flow > 0 && area > 0 ? flow / area : 0;
}

/// <summary>Площади коннекторов элемента.</summary>
public static class ConnectorAreas
{
    public static double MinConnectorArea(this AirElement e) => Positive.Min(e.Connectors.Select(c => c.Section.Area).ToArray());

    public static double MaxConnectorArea(this AirElement e) => Positive.Max(e.Connectors.Select(c => c.Section.Area).ToArray());
}
