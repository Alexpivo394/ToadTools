using Aerodynamics.Core.Model;
using Aerodynamics.Core.Physics;

namespace Aerodynamics.Core.Fittings;

/// <summary>Переходы: Flakt Veloduct 1997 (по умолчанию) и таблицы ВСН.</summary>
public static class TransitionMethods
{
    public const string ExpansionRoundLabel = "Переход расш круг";
    public const string ExpansionRectLabel = "Переход расш прямоуг";
    public const string ContractionLabel = "Переход сужение";

    /// <summary>Размерная формула Flakt по разности скоростей, пересчитанная в КМС.</summary>
    public static ZetaResult Flakt(AirElement e, FlowContext c, AirProperties air)
    {
        var (reference, velocity, displayFlow) = Display(e, c, air);
        var expansion = IsExpansion(c);
        var label = Label(e, c, expansion);

        var q = Positive.Min(c.InFlow, c.OutFlow);
        if (q <= 0)
            q = Positive.Max(c.InFlow, c.OutFlow, e.FlowM3S);
        var small = Positive.Min(c.InArea, c.OutArea, e.MinConnectorArea());
        var big = Positive.Max(c.InArea, c.OutArea, e.MaxConnectorArea());
        if (q <= 0 || small <= 0 || big <= 0 || reference <= 0)
            return ZetaResult.None(reference, velocity, displayFlow);

        var dv = Math.Abs(q / small - q / big);
        if (dv <= 0)
            return ZetaResult.None(reference, velocity, displayFlow);

        var dp = expansion
            ? 0.864 * Math.Pow(dv, 1.8) * (air.Density / 1.2)
            : 0.146 * Math.Pow(dv, 1.9) * (air.Density / 1.2);
        return new ZetaResult(dp / reference, reference, velocity, displayFlow, label);
    }

    /// <summary>Таблицы ВСН: расширение по отношению площадей и углу, сужение по l/D и углу.</summary>
    public static ZetaResult Vsn(AirElement e, FlowContext c, AirProperties air)
    {
        var (reference, velocity, displayFlow) = Display(e, c, air);
        var expansion = IsExpansion(c);
        var label = Label(e, c, expansion);
        var angle = e.FittingAngleDeg;

        double zeta;
        if (expansion)
        {
            double ratio;
            if (c.InArea > 0 && c.OutArea > 0)
                ratio = Math.Min(c.InArea, c.OutArea) / Math.Max(c.InArea, c.OutArea);
            else
            {
                var min = e.MinConnectorArea();
                var max = e.MaxConnectorArea();
                ratio = min > 0 && max > 0 ? min / max : 1;
            }
            ratio = Math.Max(0.05, Math.Min(1, ratio));

            zeta = label == ExpansionRectLabel
                ? Table2D.Interpolate(VsnTables.ExpansionRectAreaRatios, VsnTables.ExpansionRectAngles, VsnTables.ExpansionRect, ratio, angle)
                : Table2D.Interpolate(VsnTables.ExpansionRoundAreaRatios, VsnTables.ExpansionRoundAngles, VsnTables.ExpansionRound, ratio, angle);
        }
        else
        {
            var length = e.FittingLengthM > 0 ? e.FittingLengthM : e.LengthM;
            var d = c.OutArea > 0 ? Math.Sqrt(4 * c.OutArea / Math.PI) : e.Section.HydraulicDiameter;
            var relative = length > 0 && d > 0 ? length / d : 0.15;
            zeta = Table2D.Interpolate(VsnTables.ContractionRelativeLengths, VsnTables.ContractionAngles, VsnTables.Contraction, relative, angle);
        }

        return new ZetaResult(zeta, reference, velocity, displayFlow, label);
    }

    private static bool IsExpansion(FlowContext c) =>
        c.InArea > 0 && c.OutArea > 0 && Math.Abs(c.OutArea - c.InArea) > 0
            ? c.OutArea > c.InArea
            : c.Mode == FlowMode.Expansion;

    /// <summary>Метка учитывает форму сечения, обращённого к следующему элементу пути.</summary>
    private static string Label(AirElement e, FlowContext c, bool expansion)
    {
        if (!expansion)
            return ContractionLabel;
        var shape = c.OutSection is { Shape: not SectionShape.Unknown } outSection ? outSection.Shape : e.Section.Shape;
        return shape == SectionShape.Rectangular ? ExpansionRectLabel : ExpansionRoundLabel;
    }

    /// <summary>Опорное Pд по наибольшей скорости, отображаемые скорость и расход перехода.</summary>
    private static (double Reference, double Velocity, double Flow) Display(AirElement e, FlowContext c, AirProperties air)
    {
        var flow = Positive.Min(c.InFlow, c.OutFlow);
        if (flow <= 0)
            flow = e.FlowM3S;

        double area;
        if (c.InFlow > 0 && c.OutFlow > 0)
            area = c.InFlow <= c.OutFlow ? c.InArea : c.OutArea;
        else
            area = 0;
        if (area <= 0)
            area = Positive.Min(c.InArea, c.OutArea);

        var velocity = flow > 0 && area > 0 ? flow / area : e.Velocity;
        var vMax = Math.Max(Positive.Velocity(c.InFlow, c.InArea), Positive.Velocity(c.OutFlow, c.OutArea));
        if (vMax <= 0)
            vMax = velocity;
        return (air.Density * vMax * vMax / 2, velocity, flow);
    }
}
