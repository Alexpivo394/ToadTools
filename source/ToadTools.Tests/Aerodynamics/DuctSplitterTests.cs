using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class DuctSplitterTests
{
    /// <summary>Магистраль 10 м D400 на 1000 м³/ч: вентилятор в начале, заглушка в конце, врезки по заданным точкам.</summary>
    private static NetworkFixture MainDuct(double? frictionPaPerM = null, double roughness = 0.0001)
    {
        var f = new NetworkFixture()
            .Device(100, AirElementKind.Equipment, (-0.2, 0, 0), 0.4, 1000, fan: true, connectors: 2)
            .Duct(1, (0, 0, 0), (10, 0, 0), 0.4, 1000, roughness, frictionPaPerM)
            .Fitting(101, FittingKind.Cap, Section.Round(0.4), ((10, 0, 0), (-1, 0, 0)))
            .Link(100, 1, 1, 0).Link(101, 0, 1, 1);
        return f;
    }

    private static NetworkFixture WithTap(NetworkFixture f, long tapId, double x, double branchFlow, long branchId)
    {
        f.Tap(tapId, (x, 0.2, 0), (0, 1, 0), 0.2)
            .Duct(branchId, (x, 0.3, 0), (x, 3, 0), 0.2, branchFlow)
            .Link(tapId, 0, 1).Link(tapId, 1, branchId, 0);
        return f;
    }

    private static List<AirElement> Segments(AirNetwork net, long physical) =>
        net.Elements.Values.Where(e => e.SourceElementId == physical).OrderBy(e => e.SegmentIndex).ToList();

    [Test]
    public void Duct_WithTwoTaps_SplitIntoThreeSegments_WithDecreasingFlow()
    {
        var f = MainDuct();
        WithTap(f, 2, 3, 300, 3);
        WithTap(f, 4, 6, 200, 5);
        var net = NetworkBuilder.Build(f.Build(), new NetworkDiagnostics());

        net.Elements.ContainsKey(1).ShouldBeFalse();
        var seg = Segments(net, 1);
        seg.Select(s => Math.Round(s.FlowM3S * 3600)).ShouldBe([1000.0, 700.0, 500.0]);
        seg.Select(s => s.SegmentIndex).ShouldBe([0, 1, 2]);
        seg.ShouldAllBe(s => s.SegmentCount == 3);
        seg.Select(s => s.Id).ShouldBe([-1L, -2L, -3L]);
        seg.Select(s => Math.Round(s.LengthM, 6)).ShouldBe([3.0, 3.0, 4.0]);
        seg[0].VelocityMS!.Value.ShouldBe(1000 / 3600.0 / Section.Round(0.4).Area, 1e-9);
        seg[0].UniqueId.ShouldBe("duct-1");
        seg[0].DisplayElementId.ShouldBe(1);

        net.Neighbors(100).ShouldContain(-1);
        net.Neighbors(-1).ShouldContain(2);
        net.Neighbors(-2).ShouldContain(2);
        net.Neighbors(-2).ShouldContain(4);
        net.Neighbors(-3).ShouldContain(4);
        net.Neighbors(-3).ShouldContain(101);
        net.Neighbors(-1).ShouldContain(-2);
        net.Neighbors(3).ShouldBe([2]);
    }

    [Test]
    public void TapBranch_ThroughDamper_FlowFound()
    {
        var f = MainDuct()
            .Tap(2, (5, 0.2, 0), (0, 1, 0), 0.2)
            .Device(3, AirElementKind.Accessory, (5, 0.3, 0), 0.2, 0, connectors: 2)
            .Duct(4, (5.2, 0.3, 0), (5.2, 3, 0), 0.2, 300)
            .Link(2, 0, 1).Link(2, 1, 3, 0).Link(3, 1, 4, 0);
        var net = NetworkBuilder.Build(f.Build(), new NetworkDiagnostics());
        Segments(net, 1).Select(s => Math.Round(s.FlowM3S * 3600)).ShouldBe([1000.0, 700.0]);
    }

    [Test]
    public void Segment_NoRoughness_ScalesRevitFriction()
    {
        // участок 7…10 м: L = 3 м, Q = 500 из 1000 → 2·3·0,5² = 1,5 Па
        var f = MainDuct(frictionPaPerM: 2, roughness: 0);
        WithTap(f, 2, 7, 500, 3);
        var net = NetworkBuilder.Build(f.Build(), new NetworkDiagnostics());
        var seg = Segments(net, 1);
        seg[1].RevitPressureDropPa!.Value.ShouldBe(1.5, 1e-9);
        seg[0].RevitPressureDropPa!.Value.ShouldBe(2 * 7, 1e-9);
    }

    [Test]
    public void TwoTapsCloserThan0_006_Merge_FlowsSummed()
    {
        var f = MainDuct();
        WithTap(f, 2, 5, 300, 3);
        WithTap(f, 4, 5.03, 200, 5);
        var net = NetworkBuilder.Build(f.Build(), new NetworkDiagnostics());
        var seg = Segments(net, 1);
        seg.Select(s => Math.Round(s.FlowM3S * 3600)).ShouldBe([1000.0, 500.0]);
        net.Neighbors(4).ShouldContain(seg[0].Id);
        net.Neighbors(4).ShouldContain(seg[1].Id);
    }

    [Test]
    public void LargerFlowAtEnd_SegmentsGrowAlongAxis()
    {
        // вентилятор на конце оси, заглушка в начале
        var f = new NetworkFixture()
            .Fitting(101, FittingKind.Cap, Section.Round(0.4), ((0, 0, 0), (-1, 0, 0)))
            .Duct(1, (0, 0, 0), (10, 0, 0), 0.4, 1000)
            .Device(100, AirElementKind.Equipment, (10.2, 0, 0), 0.4, 1000, fan: true, connectors: 2)
            .Link(101, 0, 1, 0).Link(100, 0, 1, 1);
        WithTap(f, 2, 4, 400, 3);
        var net = NetworkBuilder.Build(f.Build(), new NetworkDiagnostics());
        Segments(net, 1).Select(s => Math.Round(s.FlowM3S * 3600)).ShouldBe([600.0, 1000.0]);
    }

    [Test]
    public void BranchDuct_OfTap_IsNotSplit()
    {
        var f = MainDuct();
        WithTap(f, 2, 3, 300, 3);
        var net = NetworkBuilder.Build(f.Build(), new NetworkDiagnostics());
        net.Elements.ContainsKey(3).ShouldBeTrue();
    }

    [Test]
    public void OpenConnector_StaysOnItsSegment()
    {
        // без заглушки: открытый конец в точке 10 м → последний участок
        var f = new NetworkFixture()
            .Device(100, AirElementKind.Equipment, (-0.2, 0, 0), 0.4, 1000, fan: true, connectors: 2)
            .Duct(1, (0, 0, 0), (10, 0, 0), 0.4, 1000)
            .Link(100, 1, 1, 0);
        WithTap(f, 2, 3, 300, 3);
        var net = NetworkBuilder.Build(f.Build(), new NetworkDiagnostics());
        var seg = Segments(net, 1);
        seg[0].HasOpenConnector.ShouldBeFalse();
        seg[1].HasOpenConnector.ShouldBeTrue();
    }
}
