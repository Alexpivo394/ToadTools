using Aerodynamics.Core.Balance;
using Shouldly;

namespace ToadTools.Tests.Aerodynamics;

public sealed class BalanceSheetTests
{
    [Test]
    public void SmallSchematic_NoTables_OnePage() =>
        BalanceSheet.Plan(0, 0, schematicWidth: 900, schematicHeight: 520).ShouldHaveSingleItem().Schematic.ShouldBeTrue();

    [Test]
    public void FewRows_TablesOnOneFollowingPage()
    {
        var pages = BalanceSheet.Plan(5, 7);
        pages.Count.ShouldBe(2);
        (pages[1].DamperCount, pages[1].PathCount).ShouldBe((5, 7));
    }

    [Test]
    public void Pdf_MultiPage_AllRowsDistributed()
    {
        var pages = BalanceSheet.Plan(30, 40);
        pages[0].Schematic.ShouldBeTrue();
        pages.Skip(1).ShouldAllBe(p => !p.Schematic);
        pages.Sum(p => p.DamperCount).ShouldBe(30);
        pages.Sum(p => p.PathCount).ShouldBe(40);
        pages.Skip(1).ShouldAllBe(p => BalanceSheet.EstimatedHeight(p, 0) <= BalanceSheet.SheetWidth * 595 / 842);
    }

    [Test]
    public void TallSheet_SchematicAloneOnFirstPage()
    {
        // схема 900×1200 при 18 дросселях и 18 путях не помещается в пропорции A4 альбомного
        var pages = BalanceSheet.Plan(18, 18, schematicWidth: 900, schematicHeight: 1200);
        pages[0].Schematic.ShouldBeTrue();
        (pages[0].DamperCount, pages[0].PathCount).ShouldBe((0, 0));
        pages.Sum(p => p.DamperCount).ShouldBe(18);
        pages.Sum(p => p.PathCount).ShouldBe(18);
    }

    [Test]
    public void ContinuationPages_FitA4Aspect()
    {
        var pages = BalanceSheet.Plan(60, 0, schematicWidth: 900, schematicHeight: 300);
        foreach (var p in pages.Skip(1))
            BalanceSheet.EstimatedHeight(p, 0).ShouldBeLessThanOrEqualTo(BalanceSheet.SheetWidth * 595 / 842);
    }
}
