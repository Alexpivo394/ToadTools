using Aerodynamics.Core.Balance;
using Shouldly;

namespace ToadTools.Tests.Aerodynamics;

public sealed class BalanceSheetTests
{
    [Test]
    public void FewRows_OnePage()
    {
        var page = BalanceSheet.Plan(5, 7).ShouldHaveSingleItem();
        page.Schematic.ShouldBeTrue();
        (page.DamperStart, page.DamperCount, page.PathStart, page.PathCount).ShouldBe((0, 5, 0, 7));
    }

    [Test]
    public void Pdf_MultiPage_PathsOnFirstPage()
    {
        var pages = BalanceSheet.Plan(30, 40);
        pages[0].Schematic.ShouldBeTrue();
        (pages[0].DamperCount, pages[0].PathCount).ShouldBe((18, 18));
        pages.Skip(1).ShouldAllBe(p => !p.Schematic);
        pages.Sum(p => p.DamperCount).ShouldBe(30);
        pages.Sum(p => p.PathCount).ShouldBe(40);
        pages.Skip(1).ShouldAllBe(p => p.DamperCount + p.PathCount <= 28);
        pages.Count.ShouldBe(3);
    }
}
