using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Physics;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class TeeMethodsTests
{
    private static readonly AirProperties Air = AirProperties.FromTemperature(20);

    // Сечения 1 м²: расход в м³/с численно равен скорости.
    private static ZetaResult Tee(FlowMode mode, bool supply, double v1, double vPass, double vBranch)
    {
        var flows = new Dictionary<int, double> { [0] = v1, [1] = vPass, [2] = vBranch };
        var roles = new TeeRoles(0, 1, 2, mode, TeeRoleSource.Geometry, false, supply);
        return TeeMethods.FlaktTee(Elements.Tee(), roles, flows, Air);
    }

    [Test]
    public void FlaktSupplyPass_Numbers()
    {
        var r = Tee(FlowMode.Pass, true, 6, 4, 2);
        r.ReferenceDynamicPressurePa.ShouldBe(Air.Density * 36 / 2, 1e-9);
        (r.Zeta * r.ReferenceDynamicPressurePa).ShouldBe(1.61553, 0.0001);
        r.Label.ShouldBe("Тройник приток проход");
        r.VelocityMS.ShouldBe(6, 1e-9);
    }

    [Test]
    public void FlaktSupplyBranch_UsesBranchVelocity()
    {
        // ΔP = (0,6·36 + 0,12·9)·ρ/1,2
        var r = Tee(FlowMode.Branch, true, 6, 4, 3);
        (r.Zeta * r.ReferenceDynamicPressurePa).ShouldBe((0.6 * 36 + 0.12 * 9) * Air.Density / 1.2, 1e-9);
        r.Label.ShouldBe("Тройник приток ветка");
    }

    [Test]
    public void FlaktExhaustPass_Numbers()
    {
        // ΔP = 0,1·36 + 0,4·|6 − (4 + 1,2)|² = 3,6 + 0,256
        var r = Tee(FlowMode.Pass, false, 6, 4, 2);
        (r.Zeta * r.ReferenceDynamicPressurePa).ShouldBe(3.856 * Air.Density / 1.2, 1e-9);
        r.Label.ShouldBe("Тройник вытяжка проход");
    }

    [Test]
    public void Zeta_ClampedTo_0_01_and_8()
    {
        // приток, проход, v1 = 0,1, v2 = 10: ΔP намного больше 8·Pд
        Tee(FlowMode.Pass, true, 0.1, 10, 1).Zeta.ShouldBe(8);
        // вытяжка, ответвление, v2 > v1: 0,58·36 − 0,5·6,46² ≈ 0,014 Па → ζ ≈ 0,0007
        Tee(FlowMode.Branch, false, 6, 1, 12.46).Zeta.ShouldBe(0.01);
    }

    [Test]
    public void ExhaustBranch_NegativeDrop_NoZeta()
    {
        var r = Tee(FlowMode.Branch, false, 6, 1, 20);
        r.Zeta.ShouldBe(0);
        r.Label.ShouldBe("");
    }

    [Test]
    public void FlaktTap_SupplyBranch()
    {
        var main = Section.Round(0.4);
        var branch = Section.Round(0.2);
        var tap = Elements.Tee(main) ;
        var c = new FlowContext(0.5, 0.3, 0.2, main, main, branch, FlowMode.Branch, true);
        var r = TeeMethods.FlaktTap(tap, c, Air);
        var vin = 0.5 / main.Area;
        var vout = 0.2 / branch.Area;
        var reference = Air.Density * vin * vin / 2;
        r.ReferenceDynamicPressurePa.ShouldBe(reference, 1e-9);
        r.Zeta.ShouldBe((0.6 * vin * vin + 0.12 * vout * vout) * Air.Density / 1.2 / reference, 1e-9);
        r.Label.ShouldBe("Врезка приток ветка");
        r.FlowM3S.ShouldBe(0.2, 1e-12);
    }
}
