using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;

namespace ToadTools.Tests.Aerodynamics.Fixtures;

/// <summary>Сети, заданные списками соседей (фикстуры 05 §14.3): элемент с одним коннектором, связанным со всеми соседями.</summary>
public sealed class Graphs
{
    private readonly List<AirElement> elements = [];

    public Graphs Add(long id, AirElementKind kind, double flowM3S, string type = "", bool fan = false, FittingKind fitting = FittingKind.Other,
        double area = 0.1, double? velocity = null, params long[] neighbors)
    {
        elements.Add(new AirElement
        {
            Id = id,
            UniqueId = $"g-{id}",
            Kind = kind,
            FittingKind = kind == AirElementKind.Fitting ? fitting : FittingKind.None,
            TypeName = type,
            IsFan = fan,
            FlowM3S = flowM3S,
            VelocityMS = velocity,
            Section = Section.Rectangular(Math.Sqrt(area), Math.Sqrt(area)),
            SystemName = "П1",
            SystemTypeName = "Приточная система",
            // элементы разнесены на метр: вентилятор не цепляется ко всем по близости
            Connectors = [new AirConnector(0, new Point3(id, 0, 0), default, Section.None, flowM3S, neighbors.Length == 0, neighbors)]
        });
        return this;
    }

    public Graphs Fan(long id, double flow, params long[] n) => Add(id, AirElementKind.Equipment, flow, "Вентилятор", fan: true, neighbors: n);
    public Graphs Duct(long id, double flow, params long[] n) => Add(id, AirElementKind.Duct, flow, "Воздуховод", neighbors: n);
    public Graphs Fitting(long id, double flow, params long[] n) => Add(id, AirElementKind.Fitting, flow, "Фитинг", neighbors: n);
    public Graphs Terminal(long id, double flow, params long[] n) => Add(id, AirElementKind.Terminal, flow, "ВРУ", neighbors: n);

    public AirNetwork Build() => NetworkBuilder.Build(elements, new NetworkDiagnostics());

    public IReadOnlyList<AirElement> Elements => elements;
}
