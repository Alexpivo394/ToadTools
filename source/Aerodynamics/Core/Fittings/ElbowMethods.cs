using Aerodynamics.Core.Model;
using Aerodynamics.Core.Physics;

namespace Aerodynamics.Core.Fittings;

/// <summary>Отводы по методике по умолчанию: Краснов для круглых, Посохин для прямоугольных.</summary>
public static class ElbowMethods
{
    private const double Round45 = 0.23;
    private const double Round90 = 0.35;
    private const double Rect45Factor = 0.708;

    public static ZetaResult Default(AirElement e, FlowContext c, AirProperties air)
    {
        var angle = e.FittingAngleDeg <= 0 ? 90 : Math.Max(45, Math.Min(90, e.FittingAngleDeg));
        var rectangular = e.Section.Shape == SectionShape.Rectangular && e.Section.WidthM > 0 && e.Section.HeightM > 0;

        double zeta45, zeta90;
        if (rectangular)
        {
            var b = e.Section.WidthM;
            var h = e.Section.HeightM;
            var rc = (e.FittingRadiusM > 0 ? e.FittingRadiusM : b) + b / 2;
            var x = 1.07 * Math.Exp(2 / (2 * rc / b + 1)) - 1;
            zeta90 = Math.Max(0.01, Math.Min(5, 0.25 * Math.Pow(b / h, 0.25) * x * x));
            zeta45 = Rect45Factor * zeta90;
        }
        else
        {
            zeta45 = Round45;
            zeta90 = Round90;
        }

        var (zeta, suffix) = Math.Abs(angle - 45) <= 0.01 ? (zeta45, "45")
            : Math.Abs(angle - 90) <= 0.01 ? (zeta90, "90")
            : (zeta45 + (zeta90 - zeta45) * (angle - 45) / 45, "интерп");

        var flow = Positive.Min(c.InFlow, c.OutFlow);
        if (flow <= 0)
            flow = e.FlowM3S;
        var area = Positive.Min(c.InArea, c.OutArea);
        if (area <= 0)
            area = e.Section.Area;
        var velocity = area > 0 && flow > 0 ? flow / area : e.Velocity;

        var label = rectangular ? $"Отвод прямоуг {suffix}" : $"Отвод круглый {suffix}";
        return new ZetaResult(zeta, air.Density * velocity * velocity / 2, velocity, flow, label);
    }
}
