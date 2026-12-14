using Aerodynamics.Core.Model;
using Aerodynamics.Core.Results;
using Aerodynamics.Core.Schematic;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class SchematicLayoutTests
{
    private static SchematicLayout Layout(NetworkFixture? f = null, double reserve = 10) =>
        SchematicLayouter.Layout(SchematicBuilderTests.Build(f ?? Systems.SupplyTee(), reserve).Model);

    private static SchematicModel Empty(params SchematicNode[] main) => new("T", "П1", main, [], 0, 10, 0);

    [Test]
    public void Project_SwIsometric()
    {
        var p = SchematicLayouter.Project(new Point3(1, 0, 0));
        p.X.ShouldBe(Math.Sqrt(3) / 2, 1e-12);
        p.Y.ShouldBe(0.5, 1e-12);
        SchematicLayouter.Project(new Point3(0, 0, 2)).Y.ShouldBe(2, 1e-12);
    }

    [Test]
    public void Scale_LongSide_780to1600()
    {
        var l = Layout();
        var xs = l.Lines.Where(x => !x.IsBranch).SelectMany(x => x.Points).ToList();
        var span = Math.Max(xs.Max(p => p.X) - xs.Min(p => p.X), xs.Max(p => p.Y) - xs.Min(p => p.Y));
        span.ShouldBeGreaterThanOrEqualTo(780 * 0.9);
        span.ShouldBeLessThanOrEqualTo(1600 + 1);
    }

    [Test]
    public void Layout_NoMain_ShowsMessage()
    {
        var l = SchematicLayouter.Layout(Empty());
        l.Message.ShouldBe("Нет элементов основной магистрали");
        l.Width.ShouldBe(620);
        l.Height.ShouldBe(400);
    }

    [Test]
    public void Layout_NoGeometry_ShowsMessage()
    {
        var hover = new HoverInfo("x", "—", "0", "0", "0");
        var node = new SchematicNode(1, 1, 1, SymbolKind.Dot, [], false, true, default, true, true, hover, -1);
        SchematicLayouter.Layout(Empty(node)).Message.ShouldBe("Нет геометрии для построения схемы");
    }

    [Test]
    public void Badges_OnePerSection_RoundAndNotOverlapping()
    {
        var l = Layout();
        l.Badges.Select(b => b.Section).ShouldBe([1, 2, 3]);
        foreach (var a in l.Badges)
        foreach (var b in l.Badges.Where(b => b != a))
            Math.Sqrt(Math.Pow(a.Center.X - b.Center.X, 2) + Math.Pow(a.Center.Y - b.Center.Y, 2)).ShouldBeGreaterThan(a.Diameter / 2 + b.Diameter / 2);
    }

    [Test]
    public void Badges_DoNotCoverLinesOrSymbols()
    {
        var l = Layout();
        foreach (var b in l.Badges)
        foreach (var line in l.Lines)
        {
            for (var i = 1; i < line.Points.Count; i++)
                SchematicLayouter.DistanceToSegment(b.Center, line.Points[i - 1], line.Points[i]).ShouldBeGreaterThan(b.Diameter / 2);
            if (line.Node.Symbol != SymbolKind.None)
                SchematicLayouter.Distance(b.Center, line.SymbolCenter).ShouldBeGreaterThan(b.Diameter / 2 + 10);
        }
    }

    [Test]
    public void Badges_NeverLeftOfCanvas()
    {
        var l = Layout();
        l.Badges.ShouldAllBe(b => b.Center.X - b.Diameter / 2 >= 0);
        l.Lines.SelectMany(x => x.Points).ShouldAllBe(p => p.X >= 0 && p.Y >= 0);
        l.Badges.ShouldAllBe(b => b.Center.X + b.Diameter / 2 <= l.Width);
    }

    [Test]
    public void Stubs_AttachToParentSymbol_AtLeast8px()
    {
        var l = Layout();
        var stub = l.Lines.Single(x => x.IsBranch);
        var parent = l.Lines.Single(x => !x.IsBranch && x.Node.ElementId == 10);
        stub.Points[0].ShouldBe(parent.SymbolCenter);
        SchematicLayouter.Distance(stub.Points[0], stub.Points[^1]).ShouldBeGreaterThanOrEqualTo(8);
    }

    [Test]
    public void Profile_FollowsTraceOrder_EndsWithTotal()
    {
        var (m, main, _) = SchematicBuilderTests.Build(Systems.SupplyTee());
        var l = SchematicLayouter.Layout(m);
        l.Profile.Select(p => p.Label).ShouldBe(["1", "2", "3", "конец"]);
        l.Profile[0].CumulativePa.ShouldBe(0);
        l.Profile[^1].CumulativePa.ShouldBe(main.TotalPa, 1e-9);
        l.Profile.Select(p => p.CumulativePa).ShouldBeInOrder();
    }

    [Test]
    public void NoSections_NoBadges_ProfilePerElement()
    {
        var (m, _, _) = SchematicBuilderTests.Build(Systems.SupplyTee());
        var plain = m with { Main = m.Main.Select(n => n with { Section = 0 }).ToList(), Stubs = [] };
        var l = SchematicLayouter.Layout(plain);
        l.Badges.ShouldBeEmpty();
        l.Profile[0].Label.ShouldBe("старт");
        l.Profile.Count.ShouldBe(plain.Main.Count + 1);
    }

    [Test]
    public void Footer_AndTitles()
    {
        var (m, _, _) = SchematicBuilderTests.Build(Systems.SupplyTee(), 10);
        var l = SchematicLayouter.Layout(m);
        l.FooterLine1.ShouldBe($"{ReportText.Pa(m.TotalPa)}|10%");
        l.FooterLine2.ShouldBe($"{ReportText.Pa(m.TotalWithReservePa)}|ЮЗ изометрия");
        l.Subtitle.ShouldBe("Система: П1");
        l.Title.ShouldBe("Аэродинамика: П1 — схема");
        l.Sparkline.Y.ShouldBeGreaterThan(l.Lines.SelectMany(x => x.Points).Max(p => p.Y));
        l.Footer.Y.ShouldBeGreaterThan(l.Sparkline.Y + l.Sparkline.Height);
        l.Height.ShouldBeGreaterThanOrEqualTo(l.Footer.Y + l.Footer.Height);
    }

    [Test]
    public void Palette_Cycles12()
    {
        SchematicPalette.Section(1).ShouldBe(new Rgb(31, 111, 181));
        SchematicPalette.Section(13).ShouldBe(SchematicPalette.Section(1));
        SchematicPalette.Section(0).ShouldBe(new Rgb(0x2B, 0x3A, 0x4E));
    }

    [Test]
    public void BadgeHover_UsesLongestDuct_NotBridge()
    {
        HoverInfo H(string size) => new("t", size, "1", "1", "1");
        var fan = new SchematicNode(1, 1, 1, SymbolKind.Equipment, [new Point3(0, 0, 0), new Point3(10, 0, 0)], false, true, default, true, true, H("вентилятор"), -1, 5);
        var duct = new SchematicNode(2, 2, 1, SymbolKind.None, [new Point3(10, 0, 0), new Point3(12, 0, 0)], false, true, default, true, true, H("D200"), -1, 1);
        var l = SchematicLayouter.Layout(new SchematicModel("T", "П1", [fan, duct], [], 6, 10, 6.6));
        l.Badges.Single().Hover.Size.ShouldBe("D200");
    }
}
