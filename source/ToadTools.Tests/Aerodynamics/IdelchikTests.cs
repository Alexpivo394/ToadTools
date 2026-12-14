using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Physics;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class IdelchikTests
{
    private static readonly AirProperties Air = AirProperties.Default;

    [Test]
    [Arguments(1.0, 90.0, 1.0, 0.21, 1e-9)]
    [Arguments(1.0, 45.0, 1.0, 0.126, 1e-9)]
    [Arguments(1.5, 90.0, 1.0, 0.14, 1e-9)]
    [Arguments(0.7, 90.0, 2.6, 0.4335, 1e-9)]
    public void Elbow_ControlValues(double rOverD, double angle, double hOverB, double expected, double tolerance) =>
        IdelchikTables.ElbowZeta(rOverD, angle, hOverB).ShouldBe(expected, tolerance);

    [Test]
    public void Elbow_SmallRadius_UsesPowerLaw() =>
        IdelchikTables.ElbowZeta(0.3, 90, 1).ShouldBe(0.21 / Math.Pow(0.3, 2.5), 1e-9);

    [Test]
    public void SuddenExpansion_n4() => IdelchikTables.SuddenExpansion(4).ShouldBe(0.5625, 1e-9);

    [Test]
    public void SuddenContraction_n4() => IdelchikTables.SuddenContraction(4).ShouldBe(0.375, 1e-9);

    [Test]
    [Arguments(false, 20.0, 0.249747)]
    [Arguments(true, 20.0, 0.283497)]
    [Arguments(false, 180.0, 0.564844)]
    public void Diffuser_ControlValues(bool pyramidal, double angle, double expected) =>
        IdelchikTables.Diffuser(4, angle, pyramidal).ShouldBe(expected, 0.000001);

    [Test]
    [Arguments(30.0, 0.129056)]
    [Arguments(180.0, 0.377344)]
    public void Confuser_ControlValues(double angle, double expected) =>
        IdelchikTables.Confuser(4, angle).ShouldBe(expected, 0.000001);

    [Test]
    public void N_BelowOne_IsInverted() => IdelchikTables.SuddenExpansion(0.25).ShouldBe(0.5625, 1e-9);

    [Test]
    [Arguments(true, FlowMode.Branch, 0.5, 0.5, 1.0, 0.70)]
    [Arguments(true, FlowMode.Pass, 0.5, 1.0, 1.0, 0.10)]
    [Arguments(false, FlowMode.Branch, 0.5, 1.0, 1.0, 1.0625)]
    [Arguments(false, FlowMode.Pass, 0.5, 1.0, 1.0, 0.25)]
    [Arguments(false, FlowMode.Pass, 0.8, 1.0, 1.0, 0.64)]
    public void Tee_ControlValues(bool supply, FlowMode mode, double lo, double fo, double fn, double expected) =>
        IdelchikTables.TeeZeta(supply, mode, lo, fo, fn).ShouldBe(expected, 1e-9);

    [Test]
    public void Tee_ExhaustPass_SmallLo_NearZero() =>
        IdelchikTables.TeeZeta(false, FlowMode.Pass, 0.0086, 0.8, 1).ShouldBeLessThanOrEqualTo(0.005);

    [Test]
    public void Qualitative_Conditions()
    {
        IdelchikTables.ElbowZeta(1, 90, 1).ShouldBeGreaterThan(IdelchikTables.ElbowZeta(1, 45, 1));
        IdelchikTables.Diffuser(4, 20, true).ShouldBeGreaterThanOrEqualTo(IdelchikTables.Diffuser(4, 20, false) - 0.02);
        IdelchikTables.Diffuser(4, 8, false).ShouldBeLessThan(IdelchikTables.Diffuser(4, 20, false));
    }

    [Test]
    public void SelfCheck_DoesNotThrow() => Should.NotThrow(Idelchik.SelfCheck);

    [Test]
    [Arguments(0, false, 0.20)]
    [Arguments(40, false, 10.8)]
    [Arguments(81, true, 10300.0)]
    [Arguments(100, true, 10300.0)]
    public void Damper_TableNodes(double angle, bool rectangular, double expected) =>
        DamperCurve.Zeta(angle, rectangular).ShouldBe(expected, 1e-9);

    [Test]
    public void Damper_LogInterpolation()
    {
        // 15°, круглый: между 0,52 и 1,54 геометрически — √(0,52·1,54)
        DamperCurve.Zeta(15, false).ShouldBe(Math.Sqrt(0.52 * 1.54), 1e-9);
    }

    [Test]
    public void Damper_RoundSteeperThanRectAt40() => DamperCurve.Zeta(40, false).ShouldBeGreaterThan(DamperCurve.Zeta(40, true));

    [Test]
    public void ElementElbow_Round_R_Equals_D()
    {
        var s = Section.Round(0.2);
        var r = Idelchik.Elbow(Elements.Elbow(s, 90), FlowContext.Through(0.1, s, s), Air);
        r.Zeta.ShouldBe(0.21, 1e-9);
        r.Label.ShouldBe("Отвод круглый 90");
        r.Diagram.ShouldBe("Идельчик 6-1");
    }

    [Test]
    public void ElementElbow_InnerRadius_AddsHalfD()
    {
        // R = 0,05 < 0,4·D → по оси 0,05 + 0,1 = 0,15; R/D = 0,75 → A1 = (0,51 + 0,37)/2 = 0,44
        var s = Section.Round(0.2);
        Idelchik.Elbow(Elements.Elbow(s, 90, 0.05), FlowContext.Through(0.1, s, s), Air).Zeta.ShouldBe(0.44, 1e-9);
    }

    [Test]
    public void ElementTransition_NoAngle_IsSudden()
    {
        var a = Section.Round(0.1);
        var b = Section.Round(0.2);
        var r = Idelchik.Transition(Elements.Transition(a, b, angle: 0, length: 0), FlowContext.Through(0.01, a, b, FlowMode.Expansion), Air);
        r.Zeta.ShouldBe(0.5625, 1e-9);
        r.Label.ShouldBe("Переход расш круг");
        r.Diagram.ShouldBe("Идельчик 4-1");
        var v = 0.01 / a.Area;
        r.ReferenceDynamicPressurePa.ShouldBe(Air.Density * v * v / 2, 1e-9);
    }

    [Test]
    public void ElementTee_SupplyBranch_UsesRoles()
    {
        // ствол 1 м², ответвление 0,5 м²; Lo = 0,5, Fo = 0,5 → 0,70
        var big = Section.Rectangular(1, 1);
        var small = Section.Rectangular(1, 0.5);
        var tee = Elements.Tee(big);
        tee = tee.With(b => b.Connectors = [tee.Connectors[0], tee.Connectors[1], tee.Connectors[2] with { Section = small }]);
        var flows = new Dictionary<int, double> { [0] = 1, [1] = 0.5, [2] = 0.5 };
        var roles = new TeeRoles(0, 1, 2, FlowMode.Branch, TeeRoleSource.Geometry, false, true);
        var r = Idelchik.Tee(tee, roles, flows, Air);
        r.Zeta.ShouldBe(0.70, 1e-9);
        r.Label.ShouldBe("Тройник приток ветка");
        r.Diagram.ShouldBe("Идельчик 7-21");
        r.ReferenceDynamicPressurePa.ShouldBe(Air.Density / 2, 1e-9);
    }
}
