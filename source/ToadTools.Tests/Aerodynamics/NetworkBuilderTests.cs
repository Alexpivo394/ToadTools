using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class NetworkBuilderTests
{
    [Test]
    public void Coupling_IsRemoved_NeighborsJoined()
    {
        var f = new NetworkFixture()
            .Duct(1, (0, 0, 0), (2, 0, 0), 0.2, 500)
            .Fitting(2, FittingKind.Union, Section.Round(0.2), ((2, 0, 0), (-1, 0, 0)), ((2, 0, 0), (1, 0, 0)))
            .Duct(3, (2, 0, 0), (4, 0, 0), 0.2, 500)
            .Link(1, 1, 2, 0).Link(3, 0, 2, 1);
        var net = NetworkBuilder.Build(f.Build(), new NetworkDiagnostics());
        net.Elements.ContainsKey(2).ShouldBeFalse();
        net.Neighbors(1).ShouldBe([3]);
        net.Neighbors(3).ShouldBe([1]);
    }

    [Test]
    public void EquipmentWithin1mm_IsLinked_FanWithin150mm_IsLinked()
    {
        var f = new NetworkFixture()
            .Duct(1, (0.0005, 0, 0), (2, 0, 0), 0.2, 500)
            .Device(2, AirElementKind.Equipment, (0, 0, 0), 0.2, 500)
            .Duct(3, (5.1, 0, 0), (8, 0, 0), 0.2, 500)
            .Device(4, AirElementKind.Equipment, (5, 0, 0), 0.2, 500, fan: true)
            .Duct(5, (10.1, 0, 0), (12, 0, 0), 0.2, 500)
            .Device(6, AirElementKind.Equipment, (10, 0, 0), 0.2, 500);
        var net = NetworkBuilder.Build(f.Build(), new NetworkDiagnostics());
        net.Neighbors(2).ShouldContain(1);
        net.Neighbors(4).ShouldContain(3);
        net.Neighbors(6).ShouldBeEmpty();
    }

    [Test]
    public void DirectLinks_AreUndirected()
    {
        var f = new NetworkFixture()
            .Duct(1, (0, 0, 0), (2, 0, 0), 0.2, 500)
            .Terminal(2, (2, 0, 0), 0.2, 500)
            .Link(2, 0, 1);
        var net = NetworkBuilder.Build(f.Build(), new NetworkDiagnostics());
        net.Neighbors(1).ShouldBe([2]);
        net.Neighbors(2).ShouldBe([1]);
    }
}
