using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Physics;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class ElbowTests
{
    private static ZetaResult Round(double angle)
    {
        var s = Section.Round(0.2);
        return ElbowMethods.Default(Elements.Elbow(s, angle), FlowContext.Through(0.1, s, s), AirProperties.Default);
    }

    [Test]
    public void RoundElbow_60_Interpolates()
    {
        var r = Round(60);
        r.Zeta.ShouldBe(0.27, 1e-9);
        r.Label.ShouldBe("Отвод круглый интерп");
    }

    [Test]
    public void RoundElbow_30_ClampsTo45()
    {
        var r = Round(30);
        r.Zeta.ShouldBe(0.23, 1e-9);
        r.Label.ShouldBe("Отвод круглый 45");
    }

    [Test]
    public void RoundElbow_NoAngle_Is90()
    {
        var r = Round(0);
        r.Zeta.ShouldBe(0.35, 1e-9);
        r.Label.ShouldBe("Отвод круглый 90");
    }

    [Test]
    public void RoundElbow_VelocityAndReference_FromFlow()
    {
        var r = Round(90);
        r.VelocityMS.ShouldBe(0.1 / 0.031416, 0.001);
        r.ReferenceDynamicPressurePa.ShouldBe(AirProperties.Default.Density * r.VelocityMS * r.VelocityMS / 2, 1e-9);
    }

    [Test]
    public void RectElbow_90_Posokhin()
    {
        var s = Section.Rectangular(0.4, 0.2);
        var r = ElbowMethods.Default(Elements.Elbow(s, 90), FlowContext.Through(0.1, s, s), AirProperties.Default);
        var rc = 0.4 + 0.4 / 2;
        var x = 1.07 * Math.Exp(2 / (2 * rc / 0.4 + 1)) - 1;
        r.Zeta.ShouldBe(0.25 * Math.Pow(0.4 / 0.2, 0.25) * x * x, 1e-9);
        r.Label.ShouldBe("Отвод прямоуг 90");
    }

    [Test]
    public void RectElbow_45_Is0_708OfZeta90()
    {
        var s = Section.Rectangular(0.4, 0.2);
        var z90 = ElbowMethods.Default(Elements.Elbow(s, 90), FlowContext.Through(0.1, s, s), AirProperties.Default).Zeta;
        ElbowMethods.Default(Elements.Elbow(s, 45), FlowContext.Through(0.1, s, s), AirProperties.Default).Zeta.ShouldBe(0.708 * z90, 1e-9);
    }
}
