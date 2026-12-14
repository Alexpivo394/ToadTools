using Aerodynamics.Core.Model;
using Aerodynamics.Core.Physics;

namespace Aerodynamics.Core.Fittings;

/// <summary>Тройники и врезки по Flakt Veloduct 1997 (формулы в стиле MagiCAD, в Па).</summary>
public static class TeeMethods
{
    public const double MinZeta = 0.01;
    public const double MaxZeta = 8;

    /// <summary>
    /// Тройник: v₁ — скорость в стволе, v₂ — в проходе или ответвлении по режиму.
    /// Площадь — у коннектора тройника, расход — у участка, примыкающего к коннектору. Опорное Pд — по стволу.
    /// </summary>
    public static ZetaResult FlaktTee(AirElement e, TeeRoles r, IReadOnlyDictionary<int, double> flows, AirProperties air)
    {
        var trunkFlow = Flow(flows, r.TrunkIndex);
        var v1 = Velocity(e, r.TrunkIndex, trunkFlow);
        var v2 = Velocity(e, r.Mode == FlowMode.Pass ? r.PassIndex : r.BranchIndex, Flow(flows, r.Mode == FlowMode.Pass ? r.PassIndex : r.BranchIndex));
        var reference = air.Density * v1 * v1 / 2;
        var flow = trunkFlow > 0 ? trunkFlow : e.FlowM3S;
        var dp = Drop(r.IsSupply, r.Mode, v1, v2) * air.Density / 1.2;
        return Result(dp, reference, v1, flow, $"Тройник {Side(r.IsSupply)} {ModeText(r.Mode)}");
    }

    /// <summary>Врезка: vвх — по входу, vвых — по ответвлению или выходу по режиму.</summary>
    public static ZetaResult FlaktTap(AirElement e, FlowContext c, AirProperties air)
    {
        var branch = c.Mode == FlowMode.Branch;
        var vIn = Positive.Velocity(c.InFlow, c.InArea);
        if (vIn <= 0)
            vIn = e.Velocity;
        var vOut = branch ? Positive.Velocity(c.BranchFlow, c.BranchArea) : Positive.Velocity(c.OutFlow, c.OutArea);
        if (vOut <= 0)
            vOut = e.Velocity;

        double flow, area, reference;
        if (branch)
        {
            flow = c.BranchFlow;
            area = Positive.Min(c.BranchArea, e.MinConnectorArea());
            var qMax = Positive.Max(c.InFlow, c.OutFlow, c.BranchFlow, e.FlowM3S);
            var aMax = Positive.Max(c.InArea, c.OutArea, c.BranchArea, e.MaxConnectorArea());
            var vMax = Positive.Velocity(qMax, aMax);
            reference = air.Density * vMax * vMax / 2;
        }
        else
        {
            flow = Positive.Max(c.InFlow, c.OutFlow);
            area = Positive.Max(c.InArea, c.OutArea, e.MaxConnectorArea());
            var v = Positive.Velocity(c.InFlow, c.InArea);
            reference = air.Density * v * v / 2;
        }
        if (reference <= 0)
            reference = air.Density * vIn * vIn / 2;
        var velocity = Positive.Velocity(flow, area);

        if (vIn <= 0 || vOut <= 0)
            return ZetaResult.None(reference, velocity, flow);
        var dp = Drop(c.IsSupply, c.Mode, vIn, vOut) * air.Density / 1.2;
        return Result(dp, reference, velocity, flow, $"Врезка {Side(c.IsSupply)} {ModeText(c.Mode)}");
    }

    /// <summary>Потери при ρ = 1,2 кг/м³, Па.</summary>
    internal static double Drop(bool supply, FlowMode mode, double v1, double v2)
    {
        var pass = mode != FlowMode.Branch;
        if (supply && pass)
            return 0.025 * v2 * v2 + 0.25 * Square(v2 - (v1 + 0.05 * v2));
        if (!supply && pass)
            return 0.1 * v1 * v1 + 0.4 * Square(v1 - (v2 + 0.2 * v1));
        if (supply)
            return 0.6 * v1 * v1 + 0.12 * v2 * v2;
        return v2 <= v1 ? 0.58 * v1 * v1 : Math.Max(0, 0.58 * v1 * v1 - 0.5 * Square(v2 - v1));
    }

    private static ZetaResult Result(double dp, double reference, double velocity, double flow, string label)
    {
        if (reference <= 0 || dp <= 0)
            return ZetaResult.None(reference, velocity, flow);
        var zeta = Math.Max(MinZeta, Math.Min(MaxZeta, dp / reference));
        return new ZetaResult(zeta, reference, velocity, flow, label);
    }

    private static double Flow(IReadOnlyDictionary<int, double> flows, int index) =>
        flows.TryGetValue(index, out var q) && q > 0 ? q : 0;

    private static double Velocity(AirElement e, int index, double flow)
    {
        var area = e.Connectors.FirstOrDefault(c => c.Index == index)?.Section.Area ?? 0;
        var v = Positive.Velocity(flow, area);
        return v > 0 ? v : e.Velocity;
    }

    private static double Square(double x) => x * x;

    private static string Side(bool supply) => supply ? "приток" : "вытяжка";

    private static string ModeText(FlowMode mode) => mode == FlowMode.Branch ? "ветка" : "проход";
}
