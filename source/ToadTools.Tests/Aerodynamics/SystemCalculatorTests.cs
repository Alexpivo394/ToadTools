using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Physics;
using Aerodynamics.Core.Results;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class SystemCalculatorTests
{
    private static SystemResult Calculate(IReadOnlyCollection<AirElement> elements, Func<AirElement, FlowMode?, ManualInput?>? inputs = null)
    {
        var net = NetworkBuilder.Build(elements, new NetworkDiagnostics());
        var calc = new SystemCalculator(AirProperties.Default, "по умолчанию", inputs ?? ((_, _) => null));
        return calc.Calculate("П1", net);
    }

    private static IEnumerable<long> Ids(PathResult p) => p.Items.Select(i => i.Element.Id);

    [Test]
    public void Supply_FanTeeTwoTerminals_MainChainIsLongerBranch()
    {
        var r = Calculate(Systems.SupplyTee().Build());
        r.Groups.Count.ShouldBe(1);
        var main = r.Groups[0].MainChain.ShouldNotBeNull();
        Ids(main).ShouldBe([100L, 1, 10, 2, 20]);
        r.Groups[0].IsSupply.ShouldBeTrue();
        r.Groups[0].TotalPa.ShouldBe(main.Items.Sum(i => i.Loss.TotalPa), 1e-9);
        r.Groups[0].TotalPa.ShouldBe(r.Groups[0].LinearPa + r.Groups[0].LocalPa, 1e-9);
    }

    [Test]
    public void SectionNumbers_AreSequential()
    {
        var main = Calculate(Systems.SupplyTee().Build()).Groups[0].MainChain!;
        main.Items.Select(i => i.SectionNumber).ShouldBe(["1.1", "2.1", "2.2", "3.1", "3.2"]);
    }

    [Test]
    public void MainChain_IsIndependentOfTerminalOrder()
    {
        var elements = Systems.SupplyTee().Build();
        var a = Calculate(elements);
        var b = Calculate(elements.Reverse().ToList());
        Ids(b.Groups[0].MainChain!).ShouldBe(Ids(a.Groups[0].MainChain!));
        b.Groups[0].TotalPa.ShouldBe(a.Groups[0].TotalPa, 1e-12);
        b.Groups[0].AllChains.Select(c => c.TotalPa).ShouldBe(a.Groups[0].AllChains.Select(c => c.TotalPa));
    }

    [Test]
    public void AllChains_SortedByLoss_NamedUniquely()
    {
        var r = Calculate(Systems.SupplyTee().Build());
        var chains = r.Groups[0].AllChains;
        chains.Count.ShouldBe(2);
        chains[0].TotalPa.ShouldBeGreaterThanOrEqualTo(chains[1].TotalPa);
        chains.Select(c => c.Name).ShouldBe(["П1 · цепочка 1", "П1 · цепочка 2"]);
    }

    [Test]
    public void Groups_SupplyAndExhaust_TotalsPerGroup()
    {
        var f = Systems.SupplyTee();
        f.SystemName = "В1";
        f.SystemType = "Вытяжная система";
        f.Duct(4, (-2, 0, 0), (-0.6, 0, 0), 0.315, 800)
            .Terminal(40, (-2, 0, 0), 0.315, 800, pressurePa: 15)
            .Link(4, 1, 100, 0).Link(40, 0, 4, 0);
        var r = Calculate(f.Build());
        r.Groups.Count.ShouldBe(2);
        var exhaust = r.Groups.Single(g => !g.IsSupply);
        var supply = r.Groups.Single(g => g.IsSupply);
        Ids(exhaust.MainChain!).ShouldBe([40L, 4, 100]);
        Ids(supply.MainChain!).ShouldBe([100L, 1, 10, 2, 20]);
        exhaust.TotalPa.ShouldBe(exhaust.MainChain!.Items.Sum(i => i.Loss.TotalPa), 1e-9);
        supply.TotalPa.ShouldBe(supply.MainChain!.Items.Sum(i => i.Loss.TotalPa), 1e-9);
    }

    [Test]
    public void TeeOnMainAndBranch_HasDifferentZetaPerPath()
    {
        var r = Calculate(Systems.SupplyTee().Build());
        var main = r.Groups[0].MainChain!.Items.Single(i => i.Element.Id == 10);
        var branch = r.Groups[0].AllChains.Single(c => c.Items.Any(i => i.Element.Id == 30)).Items.Single(i => i.Element.Id == 10);
        main.Roles!.Mode.ShouldBe(FlowMode.Pass);
        branch.Roles!.Mode.ShouldBe(FlowMode.Branch);
        main.Roles.TrunkIndex.ShouldBe(0);
        branch.Roles.BranchIndex.ShouldBe(2);
        main.Loss.Zeta.ShouldNotBe(branch.Loss.Zeta);
    }

    [Test]
    public void ManualInputForBranchMode_NotAppliedOnPassPath()
    {
        var r = Calculate(Systems.SupplyTee().Build(), (e, mode) => e.Id == 10 && mode == FlowMode.Branch ? new ManualInput(5, null, null) : null);
        r.Groups[0].MainChain!.Items.Single(i => i.Element.Id == 10).Loss.Zeta.ShouldNotBe(5);
        r.Groups[0].AllChains.Single(c => c.Items.Any(i => i.Element.Id == 30)).Items.Single(i => i.Element.Id == 10).Loss.Zeta.ShouldBe(5);
    }

    [Test]
    public void AllElements_CoverEveryNetworkElement()
    {
        var r = Calculate(Systems.SupplyTee().Build());
        r.AllElements.Select(l => l.ElementId).OrderBy(x => x).ShouldBe([1L, 2, 3, 10, 20, 30, 100]);
    }

    [Test]
    public void NoMainChain_ThrowsWithExplanation()
    {
        var f = new NetworkFixture().Duct(1, (0, 0, 0), (5, 0, 0), 0.2, 300).Duct(2, (5, 0, 0), (9, 0, 0), 0.2, 300).Link(1, 1, 2, 0);
        var ex = Should.Throw<InvalidOperationException>(() => Calculate(f.Build()));
        ex.Message.ShouldContain("не найдена");
    }

    [Test]
    public void SupplyDetected_FromClassification_WhenTypeNameIsNeutral()
    {
        var elements = Systems.SupplyTee(type: "ПС1").Build()
            .Select(e => e.Kind == AirElementKind.Equipment ? e : new AirElement
            {
                Id = e.Id, UniqueId = e.UniqueId, Kind = e.Kind, FittingKind = e.FittingKind, Section = e.Section, LengthM = e.LengthM,
                RoughnessM = e.RoughnessM, FlowM3S = e.FlowM3S, DevicePressureLossPa = e.DevicePressureLossPa, AxisPoints = e.AxisPoints,
                Connectors = e.Connectors, SystemName = e.SystemName, SystemTypeName = e.SystemTypeName, SystemClassification = "SupplyAir"
            }).ToList();
        var r = Calculate(elements);
        r.Groups[0].IsSupply.ShouldBeTrue();
        r.Groups[0].MainChain!.Items[0].Element.Id.ShouldBe(100);
    }

    [Test]
    public void AllElements_OffMain_UseTheirHighestLossChain()
    {
        var r = Calculate(Systems.SupplyTee().Build());
        var branch = r.Groups[0].AllChains.Single(c => c.Items.Any(i => i.Element.Id == 30));
        r.AllElements.Single(l => l.ElementId == 3).ShouldBe(branch.Items.Single(i => i.Element.Id == 3).Loss);
        r.AllElements.Single(l => l.ElementId == 10).ShouldBe(r.Groups[0].MainChain!.Items.Single(i => i.Element.Id == 10).Loss);
    }

    [Test]
    public void GroupWithoutMainChain_IsExplained()
    {
        var f = Systems.SupplyTee();
        f.SystemName = "В1";
        f.SystemType = "Вытяжная система";
        f.Duct(4, (20, 0, 0), (25, 0, 0), 0.2, 300);
        var r = Calculate(f.Build());
        r.Groups.Single(g => !g.IsSupply).MainChain.ShouldBeNull();
        r.Missing.ShouldContain(m => m.Kind == MissingDataKind.NoMainChain && m.Text.Contains("Вытяжная система"));
    }

    [Test]
    public void MainChain_EndingAtOpenDuct_IsWarned()
    {
        // в середине притока воздуховод без системы не попал в расчёт: цепочка обрывается на открытом конце
        var f = new NetworkFixture()
            .Duct(1, (0, 0, 0), (5, 0, 0), 0.315, 600)
            .Terminal(20, (5, 0, 0), 0.315, 600, pressurePa: 30)
            .Link(1, 1, 20, 0);
        var r = Calculate(f.Build());
        r.Missing.ShouldContain(m => m.Kind == MissingDataKind.OpenEnd && m.ElementId == 1);
    }
}
