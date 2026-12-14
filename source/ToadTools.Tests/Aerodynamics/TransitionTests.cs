using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Physics;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class TransitionTests
{
    private static readonly AirProperties Air = AirProperties.FromTemperature(20);

    private static ZetaResult Flakt(Section from, Section to)
    {
        var mode = to.Area > from.Area ? FlowMode.Expansion : FlowMode.Contraction;
        return TransitionMethods.Flakt(Elements.Transition(from, to), FlowContext.Through(0.1, from, to, mode), Air);
    }

    [Test]
    public void Flakt_Expansion_D200toD300()
    {
        var r = Flakt(Section.Round(0.2), Section.Round(0.3));
        var vMax = 0.1 / Section.Round(0.2).Area;
        (r.Zeta * Air.Density * vMax * vMax / 2).ShouldBe(2.41903, 0.0001);
        r.ReferenceDynamicPressurePa.ShouldBe(Air.Density * vMax * vMax / 2, 1e-9);
        r.Label.ShouldBe("Переход расш круг");
    }

    [Test]
    public void Flakt_Contraction_D300toD200()
    {
        var r = Flakt(Section.Round(0.3), Section.Round(0.2));
        (r.Zeta * r.ReferenceDynamicPressurePa).ShouldBe(0.43275, 0.0001);
        r.Label.ShouldBe("Переход сужение");
    }

    [Test]
    public void Flakt_RectExpansion_LabelRect() =>
        Flakt(Section.Rectangular(0.3, 0.2), Section.Rectangular(0.5, 0.3)).Label.ShouldBe("Переход расш прямоуг");

    [Test]
    public void Flakt_NoFlow_ZeroZeta()
    {
        var a = Section.Round(0.2);
        var b = Section.Round(0.3);
        TransitionMethods.Flakt(Elements.Transition(a, b), FlowContext.Through(0, a, b, FlowMode.Expansion), Air).Zeta.ShouldBe(0);
    }

    [Test]
    public void Vsn_RoundExpansion_Bilinear()
    {
        // f = 0,3, α = 27: строки 0,25 и 0,40, столбцы 24 и 30.
        // строка 0,25: 0,28 + (0,37 − 0,28)·0,5 = 0,325; строка 0,40: 0,19 + (0,25 − 0,19)·0,5 = 0,22;
        // по f: 0,325 + (0,22 − 0,325)·(0,05/0,15) = 0,29
        var a = Section.Round(0.2);
        var b = Section.Round(Math.Sqrt(4 * (a.Area / 0.3) / Math.PI));
        var r = TransitionMethods.Vsn(Elements.Transition(a, b, angle: 27), FlowContext.Through(0.1, a, b, FlowMode.Expansion), Air);
        r.Zeta.ShouldBe(0.29, 1e-9);
        r.Label.ShouldBe("Переход расш круг");
    }

    [Test]
    public void Vsn_OutsideTable_ClampsToEdge()
    {
        // f = 0,01 → 0,05 → строка 0,20; α = 60 → столбец 40 → 0,61
        var a = Section.Round(0.1);
        var b = Section.Round(1.0);
        TransitionMethods.Vsn(Elements.Transition(a, b, angle: 60), FlowContext.Through(0.1, a, b, FlowMode.Expansion), Air).Zeta.ShouldBe(0.61, 1e-9);
    }

    [Test]
    public void Vsn_RectExpansion_UsesRectTable()
    {
        // f = 0,4 (0,24 → 0,6 м²), α = 20 → 0,18
        var a = Section.Rectangular(0.4, 0.6);
        var b = Section.Rectangular(1.0, 0.6);
        var r = TransitionMethods.Vsn(Elements.Transition(a, b, angle: 20), FlowContext.Through(0.1, a, b, FlowMode.Expansion), Air);
        r.Zeta.ShouldBe(0.18, 1e-9);
        r.Label.ShouldBe("Переход расш прямоуг");
    }

    [Test]
    public void Vsn_Contraction_ByRelativeLength()
    {
        // D300 → D200, l = 0,03 м, D = 0,2 → l/D = 0,15; α = 20 → 0,29
        var a = Section.Round(0.3);
        var b = Section.Round(0.2);
        var r = TransitionMethods.Vsn(Elements.Transition(a, b, angle: 20, length: 0.03), FlowContext.Through(0.1, a, b, FlowMode.Contraction), Air);
        r.Zeta.ShouldBe(0.29, 1e-9);
        r.Label.ShouldBe("Переход сужение");
    }

    [Test]
    public void Table2D_InterpolatesAndClamps()
    {
        double[] rows = [0, 1];
        double[] cols = [0, 10];
        double[,] values = { { 0, 10 }, { 100, 110 } };
        Table2D.Interpolate(rows, cols, values, 0.5, 5).ShouldBe(55, 1e-9);
        Table2D.Interpolate(rows, cols, values, 2, 20).ShouldBe(110, 1e-9);
        Table2D.Interpolate(rows, cols, values, -1, -5).ShouldBe(0, 1e-9);
    }
}
