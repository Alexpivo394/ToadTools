using Aerodynamics.Core.Balance;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Physics;
using Aerodynamics.Core.Schematic;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class BalanceLayoutTests
{
    /// <summary>Вентилятор 1 → воздуховод 2 → тройник 3 → {воздуховод 4 → решётка 5; дроссель 6 → воздуховод 7 → решётка 8}.</summary>
    internal static (BalanceResult Result, AirNetwork Net) Solved()
    {
        var net = NetworkBuilder.Build(Elements(), new NetworkDiagnostics());
        var air = AirProperties.Default;
        var sr = new SystemCalculator(air, "по умолчанию", (_, _) => null).Calculate("П1", net);
        return (BalanceSolver.Solve(net, sr.Groups[0], sr.AllElements.ToDictionary(l => l.ElementId), air, "П1"), net);
    }

    internal static List<AirElement> Elements()
    {
        var g = new Graphs()
            .Fan(1, 0.5, 2).Duct(2, 0.5, 1, 3).Fitting(3, 0.5, 2, 4, 6)
            .Duct(4, 0.3, 3, 5).Terminal(5, 0.3, 4)
            .Add(6, AirElementKind.Accessory, 0.2, "Дроссель", area: 0.04, velocity: 5, neighbors: [3, 7])
            .Duct(7, 0.2, 6, 8).Terminal(8, 0.2, 7);
        var elements = g.Elements.Select(e => e.Id switch
        {
            2 => e.With(b => b.RevitPressureDropPa = 8),
            4 => e.With(b => b.RevitPressureDropPa = 30),
            7 => e.With(b => b.RevitPressureDropPa = 3),
            _ => e
        }).ToList();
        return elements;
    }

    [Test]
    public void Tree_LeavesStep58_DepthStep76()
    {
        var (r, net) = Solved();
        var c = BalanceLayouter.Layout(r, net, BalanceView.Tree);
        var node = c.Nodes.ToDictionary(n => n.ElementId);
        node[1].Center.ShouldBe(new Point2(55, (node[5].Center.Y + node[8].Center.Y) / 2));
        Math.Abs(node[5].Center.Y - node[8].Center.Y).ShouldBe(58);
        node[2].Center.X.ShouldBe(55 + 76);
        node[1].Kind.ShouldBe(BalanceNodeKind.Source);
        node[6].Kind.ShouldBe(BalanceNodeKind.Damper);
        node[5].Kind.ShouldBe(BalanceNodeKind.Terminal);
        node[3].Kind.ShouldBe(BalanceNodeKind.Branch);
        c.Width.ShouldBeGreaterThanOrEqualTo(900);
        c.Height.ShouldBeGreaterThanOrEqualTo(520);
    }

    [Test]
    public void Iso_FallsBackToTreeWithoutPoints()
    {
        var (r, net) = Solved();
        var iso = BalanceLayouter.Layout(r, net, BalanceView.Isometric);
        var tree = BalanceLayouter.Layout(r, net, BalanceView.Tree);
        // у фикстуры есть только начала коннекторов — изометрия строится по ним, а не падает
        iso.Nodes.Count.ShouldBe(tree.Nodes.Count);
    }

    [Test]
    public void Heat_Stops()
    {
        BalanceLayouter.Heat(0).ShouldBe(new Rgb(61, 126, 166));
        BalanceLayouter.Heat(0.35).ShouldBe(new Rgb(47, 163, 107));
        BalanceLayouter.Heat(0.7).ShouldBe(new Rgb(224, 179, 58));
        BalanceLayouter.Heat(1).ShouldBe(new Rgb(211, 84, 69));
    }

    [Test]
    public void State_Progress0_IsBase_1_IsFinal()
    {
        var (r, _) = Solved();
        var damper = r.Dampers.Single();
        damper.Angle.ShouldBeGreaterThan(0);
        var before = BalanceState.At(r, 0);
        var after = BalanceState.At(r, 1);
        before.DamperAngles[damper.ElementId].ShouldBe(0);
        after.DamperAngles[damper.ElementId].ShouldBe(damper.Angle);
        before.CriticalPa.ShouldBe(r.Paths.Max(p => p.BasePa), 1e-9);
        after.CriticalPa.ShouldBe(r.CriticalPa, 1e-9);
        after.MaxMismatch.ShouldBe(r.MaxMismatch, 1e-9);
        before.MaxMismatch.ShouldBeGreaterThan(after.MaxMismatch);
        before.LinePressure[8].ShouldBe(r.Paths.Single(p => p.TerminalId == 8).BasePa, 1e-9);
        after.LinePressure[8].ShouldBe(r.Paths.Single(p => p.TerminalId == 8).FinalPa, 1e-9);
    }

    [Test]
    public void Filter_Dampers_KeepsLinesToDampers()
    {
        var (r, _) = Solved();
        var state = BalanceState.At(r, 1);
        state.IsHighlighted(6, BalanceFilter.Dampers).ShouldBeTrue();
        state.IsHighlighted(3, BalanceFilter.Dampers).ShouldBeTrue();
        state.IsHighlighted(4, BalanceFilter.Dampers).ShouldBeFalse();
        state.IsHighlighted(4, BalanceFilter.All).ShouldBeTrue();
    }
}
