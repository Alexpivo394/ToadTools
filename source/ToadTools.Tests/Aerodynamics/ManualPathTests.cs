using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Physics;
using Aerodynamics.Core.Results;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class ManualPathTests
{
    private static AirNetwork Net(NetworkFixture f) => NetworkBuilder.Build(f.Build(), new NetworkDiagnostics());

    private static SystemCalculator Calculator() => new(AirProperties.Default, "по умолчанию", (_, _) => null);

    [Test]
    public void ShortestPath_ByLength()
    {
        var f = new NetworkFixture()
            .Terminal(1, (0, 0, 0), 0.2, 300)
            .Duct(2, (0, 0, 0), (1, 0, 0), 0.2, 300)
            .Duct(3, (0, 0, 0), (0, 10, 0), 0.2, 300)
            .Terminal(5, (1, 0, 0), 0.2, 300)
            .Link(1, 0, 2, 0).Link(1, 0, 3, 0).Link(2, 1, 5, 0).Link(3, 1, 5, 0);
        ManualPathFinder.Find(Net(f), 1, 5, out var relaxed).ShouldBe([1L, 2, 5]);
        relaxed.ShouldBeFalse();
    }

    [Test]
    public void PickedCoupling_MapsToNeighbor()
    {
        var f = new NetworkFixture()
            .Terminal(1, (0, 0, 0), 0.2, 300)
            .Duct(2, (0, 0, 0), (2, 0, 0), 0.2, 300)
            .Fitting(3, FittingKind.Union, Section.Round(0.2), ((2, 0, 0), (-1, 0, 0)), ((2, 0, 0), (1, 0, 0)))
            .Duct(4, (2, 0, 0), (4, 0, 0), 0.2, 300)
            .Terminal(5, (4, 0, 0), 0.2, 300)
            .Link(1, 0, 2, 0).Link(2, 1, 3, 0).Link(4, 0, 3, 1).Link(4, 1, 5, 0);
        var path = ManualPathFinder.Find(Net(f), 3, 5, out _).ShouldNotBeNull();
        path[^1].ShouldBe(5);
        path[0].ShouldBeOneOf(2L, 4L);
    }

    [Test]
    public void PickedSplitDuct_MapsToClosestSegment()
    {
        var f = Systems.SupplyTee();
        f.Tap(50, (10, 0.2, 0), (0, 1, 0), 0.2).Duct(51, (10, 0.3, 0), (10, 3, 0), 0.2, 200).Terminal(52, (10, 3, 0), 0.2, 200)
            .Link(50, 0, 2).Link(50, 1, 51, 0).Link(51, 1, 52, 0);
        var net = Net(f);
        net.Contains(2).ShouldBeFalse();
        var path = ManualPathFinder.Find(net, 2, 52, out _).ShouldNotBeNull();
        net.Get(path[0]).SourceElementId.ShouldBe(2);
        path.Count.ShouldBe(4);
    }

    [Test]
    public void SupplyManualPath_OrientedFromHigherFlow()
    {
        var net = Net(Systems.SupplyTee());
        var ab = Calculator().CalculateManualPath("П1", net, 20, 100);
        var ba = Calculator().CalculateManualPath("П1", net, 100, 20);
        var ids = ab.Groups.Single().MainChain!.Items.Select(i => i.Element.Id).ToList();
        ids.ShouldBe([100L, 1, 10, 2, 20]);
        ba.Groups.Single().MainChain!.Items.Select(i => i.Element.Id).ShouldBe(ids);
        ab.Groups.Single().MainChain!.Name.ShouldBe("Ручной участок");
        ab.AllElements.Count.ShouldBe(5);
    }

    [Test]
    public void ExhaustManualPath_OrientedFromLowerFlow()
    {
        var net = Net(Systems.SupplyTee(type: "Вытяжная система"));
        var r = Calculator().CalculateManualPath("В1", net, 100, 20);
        r.Groups.Single().MainChain!.Items.Select(i => i.Element.Id).ShouldBe([20L, 2, 10, 1, 100]);
    }

    [Test]
    public void DifferentTypes_PathFoundWithRelaxedFlag()
    {
        var f = new NetworkFixture { SystemName = "П1", SystemType = "Приточная" }.Terminal(1, (0, 0, 0), 0.2, 300);
        f.SystemName = "В9";
        f.SystemType = "Прочая";
        f.Duct(2, (0, 0, 0), (2, 0, 0), 0.2, 300);
        f.SystemName = "В1";
        f.SystemType = "Вытяжная";
        f.Terminal(3, (2, 0, 0), 0.2, 300).Link(1, 0, 2, 0).Link(2, 1, 3, 0);
        var net = Net(f);
        ManualPathFinder.Find(net, 1, 3, out var relaxed).ShouldBe([1L, 2, 3]);
        relaxed.ShouldBeTrue();
        Calculator().CalculateManualPath("П1", net, 1, 3).Missing.ShouldContain(m => m.Kind == MissingDataKind.TypeFilterRelaxed);
    }

    [Test]
    public void NoPath_GivesNoGroups()
    {
        var f = new NetworkFixture().Terminal(1, (0, 0, 0), 0.2, 300).Terminal(2, (5, 0, 0), 0.2, 300);
        Calculator().CalculateManualPath("П1", Net(f), 1, 2).Groups.ShouldBeEmpty();
    }
}
