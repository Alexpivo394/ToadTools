using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class TeeRolesTests
{
    private static readonly Dictionary<int, double> Flows = new() { [0] = 1000 / 3600.0, [1] = 600 / 3600.0, [2] = 400 / 3600.0 };

    [Test]
    public void SupplyPass_EntersRunExitsRun()
    {
        var r = TeeRoleResolver.Resolve(Elements.Tee(), 0, 1, isSupply: true, Flows);
        r.ShouldBe(new TeeRoles(0, 1, 2, FlowMode.Pass, TeeRoleSource.Geometry, false, true));
    }

    [Test]
    public void SupplyBranch_ExitsSide()
    {
        var r = TeeRoleResolver.Resolve(Elements.Tee(), 0, 2, isSupply: true, Flows);
        r.Mode.ShouldBe(FlowMode.Branch);
        r.TrunkIndex.ShouldBe(0);
        r.BranchIndex.ShouldBe(2);
        r.PassIndex.ShouldBe(1);
    }

    [Test]
    public void SupplyBranch_BranchFlowBiggerThanPass_StillGeometric()
    {
        var flows = new Dictionary<int, double> { [0] = 1000 / 3600.0, [1] = 200 / 3600.0, [2] = 800 / 3600.0 };
        var r = TeeRoleResolver.Resolve(Elements.Tee(), 0, 2, isSupply: true, flows);
        r.Mode.ShouldBe(FlowMode.Branch);
        r.TrunkIndex.ShouldBe(0);
        r.BranchIndex.ShouldBe(2);
        r.Source.ShouldBe(TeeRoleSource.Geometry);
    }

    [Test]
    public void ExhaustPass_TrunkIsExit()
    {
        var r = TeeRoleResolver.Resolve(Elements.Tee(), 1, 0, isSupply: false, Flows);
        r.Mode.ShouldBe(FlowMode.Pass);
        r.TrunkIndex.ShouldBe(0);
        r.PassIndex.ShouldBe(1);
        r.IsSupply.ShouldBeFalse();
    }

    [Test]
    public void ExhaustBranch_TrunkIsExit_BranchIsSide()
    {
        var r = TeeRoleResolver.Resolve(Elements.Tee(), 2, 0, isSupply: false, Flows);
        r.Mode.ShouldBe(FlowMode.Branch);
        r.TrunkIndex.ShouldBe(0);
        r.BranchIndex.ShouldBe(2);
        r.Reversed.ShouldBeFalse();
    }

    [Test]
    public void Reversed_TrunkIsSide()
    {
        var r = TeeRoleResolver.Resolve(Elements.Tee(), 2, 0, isSupply: true, Flows);
        r.Mode.ShouldBe(FlowMode.Branch);
        r.TrunkIndex.ShouldBe(2);
        r.BranchIndex.ShouldBe(0);
        r.Reversed.ShouldBeTrue();
    }

    [Test]
    public void YTee_PicksWidestPair()
    {
        var c30 = Math.Cos(Math.PI / 6);
        var tee = Elements.Tee(null, new Vector3(-1, 0, 0), new Vector3(c30, 0.5, 0), new Vector3(c30, -0.5, 0));
        var r = TeeRoleResolver.Resolve(tee, 0, 1, isSupply: true, Flows);
        r.Source.ShouldBe(TeeRoleSource.Geometry);
        r.Mode.ShouldBe(FlowMode.Pass);
        r.BranchIndex.ShouldBe(2);
    }

    [Test]
    public void NoClearRun_FallsBackToFlow()
    {
        var s = Math.Sin(Math.PI * 2 / 3);
        var tee = Elements.Tee(null, new Vector3(1, 0, 0), new Vector3(-0.5, s, 0), new Vector3(-0.5, -s, 0));
        var r = TeeRoleResolver.Resolve(tee, 0, 2, isSupply: true, Flows);
        r.Source.ShouldBe(TeeRoleSource.FlowFallback);
        r.TrunkIndex.ShouldBe(0);
        r.Mode.ShouldBe(FlowMode.Branch);
    }

    [Test]
    public void UnknownPathConnector_FallsBackToFlow() =>
        TeeRoleResolver.Resolve(Elements.Tee(), -1, 1, isSupply: true, Flows).Source.ShouldBe(TeeRoleSource.FlowFallback);
}
