using Aerodynamics.Core.Schematic;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class SchematicHitTestTests
{
    private static SchematicLayout Layout() => SchematicLayouter.Layout(SchematicBuilderTests.Build(Systems.SupplyTee()).Model);

    private static Polyline Line(SchematicLayout l, long id, bool branch = false) => l.Lines.Single(x => x.Node.ElementId == id && x.IsBranch == branch);

    [Test]
    public void Hit_SymbolRadius14()
    {
        var l = Layout();
        var tee = Line(l, 10);
        var hit = SchematicHitTest.Hit(l, new Point2(tee.SymbolCenter.X + 13, tee.SymbolCenter.Y)).ShouldNotBeNull();
        hit.ElementId.ShouldBe(10);
        hit.Anchor.ShouldBe(new Point2(tee.SymbolCenter.X + 14, tee.SymbolCenter.Y - 10));
    }

    [Test]
    public void Hit_LineThreshold9()
    {
        var l = Layout();
        var duct = Line(l, 2);
        var mid = SchematicLayouter.PointAt(duct.Points, SchematicLayouter.PolyLength(duct.Points) / 2);
        var n = new Point2(-duct.Tangent.Y, duct.Tangent.X);
        SchematicHitTest.Hit(l, new Point2(mid.X + n.X * 8, mid.Y + n.Y * 8))!.ElementId.ShouldBe(2);
        SchematicHitTest.Hit(l, new Point2(mid.X + n.X * 60, mid.Y + n.Y * 60))?.ElementId.ShouldNotBe(2);
    }

    [Test]
    public void Hit_BadgeFirst()
    {
        var l = Layout();
        var badge = l.Badges[0];
        var hit = SchematicHitTest.Hit(l, badge.Center).ShouldNotBeNull();
        hit.IsBadge.ShouldBeTrue();
        hit.Section.ShouldBe(badge.Section);
        hit.Hover.Title.ShouldBe($"Участок {badge.Section}");
    }

    [Test]
    public void Selection_Element_vs_CtrlSection()
    {
        var l = Layout();
        var tee = Line(l, 10);
        var hit = SchematicHitTest.Hit(l, tee.SymbolCenter)!;
        SchematicHitTest.Selection(l, hit, wholeSection: false).ShouldBe([10L]);
        SchematicHitTest.Selection(l, hit, wholeSection: true).ShouldBe([1L, 10L]);
    }

    [Test]
    public void Selection_Badge_WholeSection()
    {
        var l = Layout();
        var badge = l.Badges.Single(b => b.Section == 3);
        SchematicHitTest.Selection(l, SchematicHitTest.Hit(l, badge.Center)!, wholeSection: false).ShouldBe([2L, 20L]);
    }

    [Test]
    public void Selection_Stub_IsBranchElement()
    {
        var l = Layout();
        var stub = Line(l, 3, branch: true);
        var hit = SchematicHitTest.Hit(l, stub.Points[^1])!;
        hit.IsBranch.ShouldBeTrue();
        SchematicHitTest.Selection(l, hit, wholeSection: true).ShouldBe([3L]);
    }

    [Test]
    public void Miss_ReturnsNull() => SchematicHitTest.Hit(Layout(), new Point2(1, 1)).ShouldBeNull();
}
