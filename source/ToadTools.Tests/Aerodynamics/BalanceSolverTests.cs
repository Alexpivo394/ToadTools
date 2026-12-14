using Aerodynamics.Core.Balance;
using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Physics;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class BalanceSolverTests
{
    /// <summary>Дерево вручную: пары (ребёнок, родитель), корень 1; решётки — терминалы.</summary>
    private static BalanceGraph Tree(IEnumerable<(long Child, long Parent)> edges, params long[] terminals)
    {
        var g = new BalanceGraph { SourceId = 1 };
        g.Parent[1] = 0;
        g.Depth[1] = 0;
        g.Children[1] = [];
        foreach (var (c, p) in edges)
        {
            g.Parent[c] = p;
            g.Depth[c] = g.Depth[p] + 1;
            g.Children[c] = [];
            g.Children[p].Add(c);
        }
        g.Terminals.AddRange(terminals);
        foreach (var t in terminals)
            foreach (var id in g.PathTo(t))
            {
                if (!g.Downstream.TryGetValue(id, out var d))
                    g.Downstream[id] = d = [];
                d.Add(t);
            }
        return g;
    }

    private static BalancePathSeed Path(BalanceGraph g, long t, double basePa) => new(t, $"ВРУ {t}", t, 0.1, g.PathTo(t), basePa, 0);

    private static DamperSeed Damper(BalanceGraph g, long id, double pd = 10, bool rect = false)
    {
        g.Dampers.Add(id);
        return new DamperSeed(id, id, "Дроссель", "", rect, pd, 0.1);
    }

    private static BalanceGraph TwoBranches() => Tree([(2, 1), (3, 2), (4, 2), (5, 3)], 4, 5);

    [Test]
    public void ExactAngle_37()
    {
        foreach (var rect in new[] { false, true })
        {
            var need = (DamperCurve.Zeta(37, rect) - DamperCurve.Zeta(0, rect)) * 10;
            BalanceSolver.FindBestAngle(10, need, 0, rect).ShouldBe(37);
        }
    }

    [Test]
    public void Midpoint_37() =>
        BalanceSolver.FindBestAngle(10, ((DamperCurve.Zeta(37, false) + DamperCurve.Zeta(38, false)) / 2 - DamperCurve.Zeta(0, false)) * 10, 0, false).ShouldBe(37);

    [Test]
    public void Saturation_81() => BalanceSolver.FindBestAngle(10, 1e9, 0, true).ShouldBe(81);

    [Test]
    public void Hierarchical_33deg()
    {
        var g = TwoBranches();
        var r = BalanceSolver.Solve(g, [Path(g, 4, 100), Path(g, 5, 50)], [Damper(g, 3)], "П1");
        var d = r.Dampers.ShouldHaveSingleItem();
        d.Angle.ShouldBe(33);
        d.Zeta.ShouldBe(5.3034, 0.0001);
        d.AddedPa.ShouldBe(51.03, 0.01);
        d.Number.ShouldBe("ДК-1");
        r.Paths.Single(p => p.TerminalId == 5).FinalPa.ShouldBe(101.03, 0.01);
        r.Paths.Single(p => p.TerminalId == 5).IsCritical.ShouldBeTrue();
        r.Paths.Single(p => p.TerminalId == 4).Mismatch.ShouldBe(1.02, 0.01);
        r.MaxMismatch.ShouldBeLessThanOrEqualTo(3);
        r.Diagnostics.ShouldBeEmpty();
    }

    [Test]
    public void Symmetric_NoDiagnostics()
    {
        var g = TwoBranches();
        var r = BalanceSolver.Solve(g, [Path(g, 4, 100), Path(g, 5, 100)], [], "П1");
        r.CriticalPa.ShouldBe(100);
        r.MaxMismatch.ShouldBe(0, 1e-9);
        r.Diagnostics.ShouldBeEmpty();
    }

    [Test]
    public void MissingDamper_Warns_ZetaUndefined()
    {
        var g = TwoBranches();
        var r = BalanceSolver.Solve(g, [Path(g, 4, 100), Path(g, 5, 50)], [], "П1");
        var w = r.Diagnostics.ShouldHaveSingleItem();
        w.Level.ShouldBe(DiagnosticLevel.Warning);
        w.Message.ShouldContain("требуется ещё 50 Па");
        w.Message.ShouldContain("не определено");
        var p5 = r.Paths.Single(p => p.TerminalId == 5);
        p5.Mismatch.ShouldBe(50, 1e-9);
        p5.Status.ShouldBe("Нет дросселя на ветви");
        p5.RequiredZeta.ShouldBeNull();
    }

    [Test]
    public void Saturation_81_Insufficient()
    {
        var g = TwoBranches();
        var r = BalanceSolver.Solve(g, [Path(g, 4, 5000), Path(g, 5, 50)], [Damper(g, 3, pd: 0.05)], "П1");
        var d = r.Dampers.Single();
        d.Angle.ShouldBe(81);
        d.Saturated.ShouldBeTrue();
        d.PressurePa.ShouldBe(825, 0.01);
        var p5 = r.Paths.Single(p => p.TerminalId == 5);
        p5.FinalPa.ShouldBe(874.99, 0.01);
        p5.Insufficient.ShouldBeTrue();
        r.Diagnostics.ShouldContain(x => x.Message.StartsWith("Диапазона дросселей до 81° недостаточно: требуется ещё 4125"));
    }

    [Test]
    public void MultiLevel()
    {
        var g = Tree([(2, 1), (8, 2), (4, 2), (3, 8), (7, 3), (6, 3), (5, 7)], 4, 5, 6);
        var r = BalanceSolver.Solve(g, [Path(g, 4, 150), Path(g, 5, 50), Path(g, 6, 100)], [Damper(g, 7), Damper(g, 8)], "П1");
        r.Dampers.Single(d => d.ElementId == 7).Angle.ShouldBe(33);
        r.Dampers.Single(d => d.ElementId == 8).Angle.ShouldBe(33);
        r.CriticalPa.ShouldBe(152.07, 0.01);
        r.Paths.Single(p => p.TerminalId == 4).Mismatch.ShouldBe(1.36, 0.01);
        r.Paths.Single(p => p.TerminalId == 6).Mismatch.ShouldBe(0.68, 0.01);
    }

    [Test]
    public void IndividualDampersUnderSharedParent_35deg()
    {
        var g = Tree([(2, 1), (3, 2), (4, 2), (5, 3), (6, 4)], 5, 6);
        var r = BalanceSolver.Solve(g, [Path(g, 5, 100), Path(g, 6, 40)], [Damper(g, 4)], "П1");
        var d = r.Dampers.Single();
        d.Angle.ShouldBe(35);
        d.Zeta.ShouldBe(6.4983, 0.0001);
        r.Paths.Single(p => p.TerminalId == 6).FinalPa.ShouldBe(102.98, 0.01);
        r.Paths.Single(p => p.TerminalId == 5).Mismatch.ShouldBe(2.90, 0.01);
        r.Paths.Single(p => p.TerminalId == 6).NoDamper.ShouldBeFalse();
    }

    [Test]
    public void Fallback_OnlyBelowBranchNode()
    {
        // дроссель на 2 (выше узла разветвления 3) обслуживает обе ветви — для выравнивания ветви 6 не годится
        var g = Tree([(2, 1), (3, 2), (4, 3), (5, 4), (6, 3)], 5, 6);
        var r = BalanceSolver.Solve(g, [Path(g, 5, 100), Path(g, 6, 40)], [Damper(g, 2)], "П1");
        r.Dampers.Single().Angle.ShouldBe(0);
        r.Paths.Single(p => p.TerminalId == 6).Status.ShouldBe("Нет дросселя на ветви");
    }

    [Test]
    public void Branches_TruncatedWithCount()
    {
        var edges = new List<(long, long)> { (2, 1), (3, 2) };
        var terminals = new List<long>();
        for (long t = 10; t < 15; t++)
        {
            edges.Add((t, 3));
            terminals.Add(t);
        }
        edges.Add((20, 1));
        terminals.Add(20);
        var g = Tree(edges, [.. terminals]);
        var r = BalanceSolver.Solve(g, [.. terminals.Select(t => Path(g, t, t == 20 ? 200 : 100))], [Damper(g, 2)], "П1");
        r.Dampers.Single().Branches.ShouldBe("ВРУ 10, ВРУ 11, ВРУ 12 … и ещё 2");
    }

    [Test]
    public void MissingInputDoesNotBlock()
    {
        var g = new Graphs()
            .Add(1, AirElementKind.Equipment, 0.5, "Вентилятор", fan: true, neighbors: [2])
            .Duct(2, 0.5, 1, 3).Fitting(3, 0.5, 2, 4, 6)
            .Duct(4, 0.3, 3, 5).Terminal(5, 0.3, 4)
            .Add(6, AirElementKind.Accessory, 0.2, "Дроссель", area: 0.04, velocity: 5, neighbors: [3, 7])
            .Duct(7, 0.2, 6, 8).Terminal(8, 0.2, 7);
        var elements = g.Elements.Select(e => e.Id switch
        {
            1 => e.With(b => { }) is var x ? new AirElement { Id = 1, UniqueId = x.UniqueId, Kind = x.Kind, TypeName = x.TypeName, IsFan = true, FlowM3S = 0.5, DevicePressureLossPa = 10, SystemName = x.SystemName, SystemTypeName = x.SystemTypeName, Section = x.Section, Connectors = x.Connectors } : e,
            2 => e.With(b => b.RevitPressureDropPa = 8),
            4 => e.With(b => b.RevitPressureDropPa = 6),
            7 => e.With(b => b.RevitPressureDropPa = 3),
            5 or 8 => new AirElement { Id = e.Id, UniqueId = e.UniqueId, Kind = e.Kind, TypeName = e.TypeName, FlowM3S = e.FlowM3S, DevicePressureLossPa = 1, SystemName = e.SystemName, SystemTypeName = e.SystemTypeName, Section = e.Section, Connectors = e.Connectors },
            _ => e
        }).ToList();
        var net = NetworkBuilder.Build(elements, new NetworkDiagnostics());
        var calc = new SystemCalculator(AirProperties.FromTemperature(20), "по умолчанию", (_, _) => null);
        var sr = calc.Calculate("П1", net);
        var r = BalanceSolver.Solve(net, sr.Groups[0], sr.AllElements.ToDictionary(l => l.ElementId), AirProperties.FromTemperature(20), "П1");
        r.IsBlocked.ShouldBeFalse();
        r.HasMissingInput.ShouldBeTrue();
        r.Diagnostics.ShouldContain(d => d.Level == DiagnosticLevel.Warning && d.Message.Contains("исходные потери/КМС"));
        r.Paths.Count.ShouldBe(2);
        // наше ядро даёт дросселю скорость примыкающего воздуховода (2 м/с, а не 5, как в оценке MEKO):
        // ζ(0)·Pд меньше, ветвь легче — дроссель прикрывается, пути выравниваются
        r.Paths.Single(p => p.TerminalId == 5).BasePa.ShouldBe(25, 0.01);
        r.MaxMismatch.ShouldBeLessThanOrEqualTo(3);
    }
}
