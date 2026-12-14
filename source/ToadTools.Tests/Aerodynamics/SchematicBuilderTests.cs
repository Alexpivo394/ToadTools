using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Physics;
using Aerodynamics.Core.Results;
using Aerodynamics.Core.Schematic;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class SchematicBuilderTests
{
    internal static (SchematicModel Model, PathResult Main, AirNetwork Net) Build(NetworkFixture f, double reserve = 10)
    {
        var net = NetworkBuilder.Build(f.Build(), new NetworkDiagnostics());
        var r = new SystemCalculator(AirProperties.Default, "по умолчанию", (_, _) => null).Calculate("П1", net);
        var main = r.Groups[0].MainChain!;
        return (SchematicBuilder.Build(main, net, "Аэродинамика: П1 — схема", "П1", reserve), main, net);
    }

    private static double Distance(Point3 a, Point3 b) => a.DistanceTo(b);

    [Test]
    [Arguments("3.2", 3)]
    [Arguments("3", 3)]
    [Arguments("12.1", 12)]
    [Arguments("", 0)]
    [Arguments("x", 0)]
    [Arguments("0.4", 0)]
    public void SectionOf_ParsesSameEverywhere(string text, int expected) => SchematicBuilder.SectionOf(text).ShouldBe(expected);

    [Test]
    public void Symbols_ByKind()
    {
        var (m, _, _) = Build(Systems.SupplyTee());
        m.Main.Select(n => n.Symbol).ShouldBe([SymbolKind.Equipment, SymbolKind.None, SymbolKind.Dot, SymbolKind.None, SymbolKind.AirTerminal]);
        m.Main.Select(n => n.Section).ShouldBe([1, 2, 2, 3, 3]);
        m.Main.ShouldAllBe(n => n.AirLeavesSystem);
    }

    [Test]
    public void Continuity_EachNodeStartsAtPreviousEnd()
    {
        var (m, _, _) = Build(Systems.SupplyTee());
        m.Main.ShouldAllBe(n => n.Path.Count >= 2);
        for (var i = 1; i < m.Main.Count; i++)
            Distance(m.Main[i].Path[0], m.Main[i - 1].Path[^1]).ShouldBeLessThan(1e-6);
    }

    [Test]
    public void Stub_FromTee_Is0_6m_AlongBranchConnector()
    {
        var (m, _, _) = Build(Systems.SupplyTee());
        var stub = m.Stubs.ShouldHaveSingleItem();
        stub.ElementId.ShouldBe(3);
        stub.Parent.ShouldBe(2);
        stub.Section.ShouldBe(2);
        Distance(stub.Path[0], stub.Path[^1]).ShouldBe(0.6, 1e-9);
        var d = stub.Path[^1] - stub.Path[0];
        d.Y.ShouldBe(0.6, 1e-9);
    }

    [Test]
    public void Stub_TeeWithoutBranchNeighbor_UsesConnector()
    {
        var f = new NetworkFixture()
            .Device(100, AirElementKind.Equipment, (-0.4, 0, 0), 0.4, 600, fan: true, connectors: 2)
            .Duct(1, (-0.2, 0, 0), (4.9, 0, 0), 0.4, 600)
            .Tee(10, (5, 0, 0), 0.4, (0, 0, 1))
            .Duct(2, (5.1, 0, 0), (15, 0, 0), 0.315, 600)
            .Terminal(20, (15, 0, 0), 0.315, 600, pressurePa: 30)
            .Link(100, 1, 1, 0).Link(1, 1, 10, 0).Link(10, 1, 2, 0).Link(2, 1, 20, 0);
        var (m, _, _) = Build(f);
        var stub = m.Stubs.ShouldHaveSingleItem();
        stub.ElementId.ShouldBe(10);
        (stub.Path[^1] - stub.Path[0]).Z.ShouldBe(0.6, 1e-9);
        // данных ответвления нет — подсказка не выдаёт расход и сечение магистрали за ответвление
        stub.Hover.Title.ShouldBe("Ответвление");
        stub.Hover.Size.ShouldBe("D400");
        stub.Hover.Flow.ShouldBe("—");
        stub.Hover.Velocity.ShouldBe("—");
    }

    [Test]
    public void TransitionTip_TowardsSmallerSection()
    {
        var big = Section.Round(0.4);
        var f = new NetworkFixture()
            .Device(100, AirElementKind.Equipment, (-0.4, 0, 0), 0.4, 600, fan: true, connectors: 2)
            .Duct(1, (-0.2, 0, 0), (3, 0, 0), 0.4, 600)
            .Fitting(5, FittingKind.Transition, big, ((3, 0, 0), (-1, 0, 0)), ((3.3, 0, 0), (1, 0, 0)))
            .Duct(2, (3.3, 0, 0), (8, 0, 0), 0.2, 600)
            .Terminal(20, (8, 0, 0), 0.2, 600, pressurePa: 30)
            .Link(100, 1, 1, 0).Link(1, 1, 5, 0).Link(5, 1, 2, 0).Link(2, 1, 20, 0);
        var (m, _, _) = Build(f);
        var t = m.Main.Single(n => n.ElementId == 5);
        t.Symbol.ShouldBe(SymbolKind.Transition);
        t.TipAlongPath.ShouldBeTrue();
    }

    [Test]
    public void Terminal_FaceIsMinusConnectorDirection()
    {
        var (m, _, _) = Build(Systems.SupplyTee());
        var terminal = m.Main[^1];
        terminal.FaceOutward.X.ShouldBe(1, 1e-9);
        terminal.PathRunsTowardTerminal.ShouldBeTrue();
        Distance(terminal.Path[0], terminal.Path[^1]).ShouldBe(0.12, 1e-9);
    }

    [Test]
    public void Totals_AndReserve()
    {
        var (m, main, _) = Build(Systems.SupplyTee(), reserve: 10);
        m.TotalPa.ShouldBe(main.TotalPa, 1e-9);
        m.TotalWithReservePa.ShouldBe(main.TotalPa * 1.1, 1e-9);
        m.Title.ShouldBe("Аэродинамика: П1 — схема");
        m.Main[2].Hover.Title.ShouldBe("Тройник");
        m.Main[1].Hover.Flow.ShouldBe("1\u00A0000 м³/ч");
    }

    [Test]
    public void ReversedDuctAxis_IsDrawnForward_NoBacktracking()
    {
        // ось воздуховода 2 в модели идёт от решётки к тройнику
        var f = Systems.SupplyTee().Change(2, e => e.With(b => b.AxisPoints = [e.AxisPoints[1], e.AxisPoints[0]]));
        var (m, _, _) = Build(f);
        var duct = m.Main.Single(n => n.ElementId == 2);
        duct.Path[^1].X.ShouldBe(15, 1e-6);
        var tee = m.Main.Single(n => n.ElementId == 10);
        tee.Path.Max(p => p.X).ShouldBeLessThan(5.2);
        for (var i = 1; i < m.Main.Count; i++)
            Distance(m.Main[i].Path[0], m.Main[i - 1].Path[^1]).ShouldBeLessThan(1e-6);
    }
}
