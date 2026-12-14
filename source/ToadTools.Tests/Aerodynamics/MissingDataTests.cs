using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Physics;
using Aerodynamics.Core.Results;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class MissingDataTests
{
    private static SystemResult Calculate(NetworkFixture f) =>
        new SystemCalculator(AirProperties.Default, "по умолчанию", (_, _) => null)
            .Calculate("П1", NetworkBuilder.Build(f.Build(), new NetworkDiagnostics()));

    [Test]
    public void Calculate_WithMissingFlowAndOpenTee_ListsMissingData()
    {
        // тройник 10 без ответвления (коннектор 2 открыт), воздуховод 7 без расхода, решётка 50 без системы
        var f = new NetworkFixture { SystemName = "П1", SystemType = "Приточная система" }
            .Device(100, AirElementKind.Equipment, (-0.4, 0, 0), 0.4, 1000, fan: true, connectors: 2)
            .Duct(1, (-0.2, 0, 0), (4.9, 0, 0), 0.4, 1000)
            .Tee(10, (5, 0, 0), 0.4)
            .Duct(2, (5.1, 0, 0), (15, 0, 0), 0.315, 1000)
            .Terminal(20, (15, 0, 0), 0.315, 1000, pressurePa: 30)
            .Duct(7, (8, 0, 0), (8, 2, 0), 0.2, 0)
            .Link(100, 1, 1, 0).Link(1, 1, 10, 0).Link(10, 1, 2, 0).Link(2, 1, 20, 0).Link(7, 0, 2);
        f.SystemName = "";
        f.SystemType = "";
        f.Terminal(50, (30, 0, 0), 0.2, 100);

        var r = Should.NotThrow(() => Calculate(f));
        r.Missing.ShouldContain(m => m.ElementId == 7 && m.Kind == MissingDataKind.Duct);
        r.Missing.ShouldContain(m => m.ElementId == 10 && m.Kind == MissingDataKind.Fitting);
        r.Missing.ShouldContain(m => m.ElementId == 50 && m.Kind == MissingDataKind.Terminal);
    }

    [Test]
    public void DefaultedAngle_Listed()
    {
        var f = new NetworkFixture()
            .Device(100, AirElementKind.Equipment, (-0.4, 0, 0), 0.2, 300, fan: true, connectors: 2)
            .Duct(1, (-0.2, 0, 0), (2, 0, 0), 0.2, 300)
            .Fitting(5, FittingKind.Elbow, Section.Round(0.2), ((2, 0, 0), (-1, 0, 0)), ((2, 0, 0), (0, 1, 0)))
            .Change(5, e => new AirElement
            {
                Id = e.Id, UniqueId = e.UniqueId, Kind = e.Kind, FittingKind = e.FittingKind, Section = e.Section,
                SystemName = e.SystemName, SystemTypeName = e.SystemTypeName, FittingAngleDeg = 90, AngleDefaulted = true
            })
            .Duct(2, (2, 0, 0), (2, 3, 0), 0.2, 300)
            .Terminal(20, (2, 3, 0), 0.2, 300, pressurePa: 20)
            .Link(100, 1, 1, 0).Link(1, 1, 5, 0).Link(5, 1, 2, 0).Link(2, 1, 20, 0);
        var r = Calculate(f);
        var item = r.Missing.Where(m => m.Kind == MissingDataKind.AngleDefaulted).ShouldHaveSingleItem();
        item.Kind.ShouldBe(MissingDataKind.AngleDefaulted);
        item.ElementId.ShouldBe(5);
        item.Text.ShouldBe("Угол не задан, принят 90°");
    }

    [Test]
    public void OtherSystemElement_Listed()
    {
        var f = Systems.SupplyTee();
        var elements = f.Build().Select(e => e.Id == 30
            ? new AirElement { Id = 30, UniqueId = "x", Kind = AirElementKind.Terminal, Section = e.Section, FlowM3S = e.FlowM3S, DevicePressureLossPa = 10,
                SystemName = "П2", SystemTypeName = e.SystemTypeName, Connectors = e.Connectors }
            : e).ToList();
        var r = new SystemCalculator(AirProperties.Default, "по умолчанию", (_, _) => null).Calculate("П1", NetworkBuilder.Build(elements, new NetworkDiagnostics()));
        r.Missing.ShouldContain(m => m.ElementId == 30 && m.Kind == MissingDataKind.OtherSystem && m.Text.Contains("П2"));
    }

    [Test]
    public void OtherSystemCheck_CanBeTurnedOff()
    {
        var net = NetworkBuilder.Build(Systems.SupplyTee().Build(), new NetworkDiagnostics());
        var r = new SystemCalculator(AirProperties.Default, "по умолчанию", (_, _) => null).Calculate("Приточная система", net, flagOtherSystems: false);
        r.Missing.ShouldNotContain(m => m.Kind == MissingDataKind.OtherSystem);
    }
}
