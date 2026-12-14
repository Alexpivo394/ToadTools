using Aerodynamics.Core.Balance;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Results;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class BalanceGraphTests
{
    private static BalanceGraph Build(Graphs g)
    {
        var net = g.Build();
        return BalanceGraphBuilder.Build(net, net.Elements.Keys.ToList(), new Dictionary<long, ElementLoss>(), null);
    }

    private static bool HasCycleError(BalanceGraph g) => g.Diagnostics.Any(d => d.Level == DiagnosticLevel.Error && d.Message.Contains("цикл"));

    [Test]
    public void TapChord_NoCycle()
    {
        var g = Build(new Graphs()
            .Fan(1, 0.5, 2).Duct(2, 0.5, 1, 3, 4).Fitting(3, 0.5, 2, 4, 6).Duct(4, 0.3, 3, 2, 5).Terminal(5, 0.3, 4)
            .Duct(6, 0.2, 3, 7).Terminal(7, 0.2, 6));
        g.Diagnostics.ShouldNotContain(d => d.Message.Contains("цикл"));
        g.IsBlocked.ShouldBeFalse();
        g.Terminals.ShouldBe([5L, 7]);
    }

    [Test]
    public void JoinThenOneTerminal_Warning()
    {
        var g = Build(new Graphs()
            .Fan(101, 0.4, 102).Duct(102, 0.4, 101, 103, 104).Duct(103, 0.2, 102, 105).Duct(104, 0.2, 102, 105)
            .Fitting(105, 0.4, 103, 104, 106).Terminal(106, 0.4, 105));
        HasCycleError(g).ShouldBeFalse();
        g.Diagnostics.ShouldContain(d => d.Level == DiagnosticLevel.Warning && d.Message.Contains("несколько воздуховодов"));
    }

    [Test]
    public void TrueLoop_Blocks()
    {
        var g = Build(new Graphs()
            .Fan(201, 0.4, 202).Duct(202, 0.4, 201, 203, 204).Duct(203, 0.2, 202, 205).Duct(204, 0.2, 202, 205)
            .Fitting(205, 0.4, 203, 204, 206, 207).Terminal(206, 0.2, 205).Terminal(207, 0.2, 205));
        HasCycleError(g).ShouldBeTrue();
        g.IsBlocked.ShouldBeTrue();
    }

    [Test]
    public void TwoDuctsOneTerminal_NotBlocked()
    {
        var g = Build(new Graphs()
            .Fan(1, 0.4, 2).Duct(2, 0.4, 1, 3, 6).Duct(3, 0.2, 2, 4).Duct(4, 0.2, 3, 5).Terminal(5, 0.4, 4, 7)
            .Duct(6, 0.2, 2, 7).Duct(7, 0.2, 6, 5));
        g.IsBlocked.ShouldBeFalse();
        HasCycleError(g).ShouldBeFalse();
        g.Terminals.ShouldContain(5);
        g.Diagnostics.ShouldContain(d => d.Level == DiagnosticLevel.Warning && d.Message.Contains("несколько воздуховодов"));
    }

    [Test]
    public void ThreeDuctsOneTerminal_NotBlocked()
    {
        var g = Build(new Graphs()
            .Fan(11, 0.6, 12).Duct(12, 0.6, 11, 13, 15, 17)
            .Duct(13, 0.2, 12, 14).Duct(14, 0.2, 13, 19).Duct(15, 0.2, 12, 16).Duct(16, 0.2, 15, 19).Duct(17, 0.2, 12, 18).Duct(18, 0.2, 17, 19)
            .Fitting(19, 0.6, 14, 16, 18, 20).Terminal(20, 0.6, 19));
        g.IsBlocked.ShouldBeFalse();
        HasCycleError(g).ShouldBeFalse();
    }

    [Test]
    public void Source_SingleFan_TreeOriented()
    {
        var g = Build(new Graphs().Fan(1, 0.5, 2).Duct(2, 0.5, 1, 3).Terminal(3, 0.5, 2));
        g.SourceId.ShouldBe(1);
        g.Depth[3].ShouldBe(2);
        g.Downstream[1].ShouldBe([3L]);
    }

    [Test]
    public void TwoFans_Block()
    {
        var g = Build(new Graphs().Fan(1, 0.5, 2).Duct(2, 0.5, 1, 3, 4).Terminal(3, 0.5, 2).Fan(4, 0.5, 2));
        g.IsBlocked.ShouldBeTrue();
        g.Diagnostics.ShouldContain(d => d.Message == "Найдено несколько вентиляторов/источников. Балансировка одной системой неоднозначна.");
    }

    [Test]
    public void FireDamper_IsNotBalancing()
    {
        BalanceGraphBuilder.IsBalancingDamper(new AirElement { Kind = AirElementKind.Accessory, TypeName = "Клапан огнезадерживающий (damper)" }).ShouldBeFalse();
        BalanceGraphBuilder.IsBalancingDamper(new AirElement { Kind = AirElementKind.Accessory, FamilyName = "Fire Damper" }).ShouldBeFalse();
        BalanceGraphBuilder.IsBalancingDamper(new AirElement { Kind = AirElementKind.Accessory, FamilyName = "Дроссель-клапан" }).ShouldBeTrue();
        BalanceGraphBuilder.IsBalancingDamper(new AirElement { Kind = AirElementKind.Terminal, FamilyName = "Дроссель" }).ShouldBeFalse();
    }

    [Test]
    public void LoopWithoutTerminals_Warns()
    {
        // кольцо 2-3-4-5 без решёток за ним, решётка 7 отдельно
        var g = Build(new Graphs()
            .Fan(1, 0.5, 2).Duct(2, 0.5, 1, 3, 4, 6).Duct(3, 0.1, 2, 5).Duct(4, 0.1, 2, 8).Duct(8, 0.1, 4, 5).Fitting(5, 0.1, 3, 8)
            .Duct(6, 0.4, 2, 7).Terminal(7, 0.4, 6));
        g.IsBlocked.ShouldBeFalse();
        g.Diagnostics.ShouldContain(d => d.Level == DiagnosticLevel.Warning && d.Message.Contains("кольцо"));
    }

    [Test]
    public void Diagnostic_TextPrefixes()
    {
        new BalanceDiagnostic(DiagnosticLevel.Error, "x", []).Text.ShouldBe("Ошибка: x");
        new BalanceDiagnostic(DiagnosticLevel.Warning, "y", []).Text.ShouldBe("Предупреждение: y");
    }

    [Test]
    public void FanOutsideGroup_DoesNotBlock()
    {
        // второй вентилятор в сети, но к элементам группы не примыкает
        var net = new Graphs().Fan(1, 0.5, 2).Duct(2, 0.5, 1, 3).Terminal(3, 0.5, 2).Fan(50, 0.3, 51).Duct(51, 0.3, 50).Build();
        var g = BalanceGraphBuilder.Build(net, [1, 2, 3, 50], new Dictionary<long, ElementLoss>(), null);
        g.IsBlocked.ShouldBeFalse();
        g.SourceId.ShouldBe(1);
    }
}
