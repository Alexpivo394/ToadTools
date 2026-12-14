using Aerodynamics.Core.Model;

namespace ToadTools.Tests.Aerodynamics.Fixtures;

/// <summary>
/// Построитель тестовых сетей: элементы с коннекторами, связи задаются <see cref="Link"/>.
/// Расходы — в м³/ч, координаты и размеры — в метрах.
/// </summary>
public sealed class NetworkFixture
{
    private readonly Dictionary<long, Draft> drafts = new();

    public string SystemName { get; set; } = "П1";
    public string SystemType { get; set; } = "Приточная система";

    private sealed class Draft
    {
        public required AirElement Element;
        public readonly List<(Point3 Origin, Vector3 Direction, Section Section, double Flow, List<long> Links)> Connectors = [];
    }

    public NetworkFixture Duct(long id, (double X, double Y, double Z) from, (double X, double Y, double Z) to, double diameter, double flowM3H,
        double roughness = 0.0001, double? frictionPaPerM = null, double? revitDrop = null)
    {
        var a = new Point3(from.X, from.Y, from.Z);
        var b = new Point3(to.X, to.Y, to.Z);
        var section = Section.Round(diameter);
        var axis = b - a;
        var dir = axis * (1 / axis.Length);
        var d = Add(id, new AirElement
        {
            Id = id,
            UniqueId = $"duct-{id}",
            Kind = AirElementKind.Duct,
            Section = section,
            LengthM = axis.Length,
            RoughnessM = roughness,
            FlowM3S = flowM3H / 3600,
            RevitFrictionPaPerM = frictionPaPerM,
            RevitPressureDropPa = revitDrop,
            AxisPoints = [a, b]
        });
        d.Connectors.Add((a, dir * -1, section, flowM3H / 3600, []));
        d.Connectors.Add((b, dir, section, flowM3H / 3600, []));
        return this;
    }

    /// <summary>Врезка в точке <paramref name="at"/> на магистрали: коннектор 0 к магистрали, 1 — в сторону ответвления.</summary>
    public NetworkFixture Tap(long id, (double X, double Y, double Z) at, (double X, double Y, double Z) branchDirection, double diameter) =>
        Fitting(id, FittingKind.Tap, Section.Round(diameter), (at, (-branchDirection.X, -branchDirection.Y, -branchDirection.Z)),
            ((at.X + branchDirection.X * 0.1, at.Y + branchDirection.Y * 0.1, at.Z + branchDirection.Z * 0.1), branchDirection));

    /// <summary>Тройник в точке: коннекторы 0 (−X), 1 (+X), 2 (направление ответвления).</summary>
    public NetworkFixture Tee(long id, (double X, double Y, double Z) at, double diameter, (double X, double Y, double Z)? branch = null)
    {
        var br = branch ?? (0, 1, 0);
        return Fitting(id, FittingKind.Tee, Section.Round(diameter),
            ((at.X - 0.1, at.Y, at.Z), (-1, 0, 0)),
            ((at.X + 0.1, at.Y, at.Z), (1, 0, 0)),
            ((at.X + br.X * 0.1, at.Y + br.Y * 0.1, at.Z + br.Z * 0.1), br));
    }

    public NetworkFixture Fitting(long id, FittingKind kind, Section section, params ((double X, double Y, double Z) Origin, (double X, double Y, double Z) Direction)[] connectors)
    {
        var d = Add(id, new AirElement { Id = id, UniqueId = $"fit-{id}", Kind = AirElementKind.Fitting, FittingKind = kind, Section = section });
        foreach (var (o, dir) in connectors)
            d.Connectors.Add((new Point3(o.X, o.Y, o.Z), new Vector3(dir.X, dir.Y, dir.Z), section, 0, []));
        return this;
    }

    public NetworkFixture Device(long id, AirElementKind kind, (double X, double Y, double Z) at, double diameter, double flowM3H,
        double? pressurePa = null, bool fan = false, int connectors = 1)
    {
        var section = Section.Round(diameter);
        var d = Add(id, new AirElement
        {
            Id = id,
            UniqueId = $"dev-{id}",
            Kind = kind,
            Section = section,
            FlowM3S = flowM3H / 3600,
            DevicePressureLossPa = pressurePa,
            IsFan = fan
        });
        for (var i = 0; i < connectors; i++)
            d.Connectors.Add((new Point3(at.X + i * 0.2, at.Y, at.Z), new Vector3(i == 0 ? -1 : 1, 0, 0), section, flowM3H / 3600, []));
        return this;
    }

    public NetworkFixture Terminal(long id, (double X, double Y, double Z) at, double diameter, double flowM3H, double? pressurePa = null) =>
        Device(id, AirElementKind.Terminal, at, diameter, flowM3H, pressurePa);

    /// <summary>Связь: коннектор <paramref name="aConnector"/> элемента a подключён к b (и наоборот, если задан bConnector).</summary>
    public NetworkFixture Link(long a, int aConnector, long b, int? bConnector = null)
    {
        drafts[a].Connectors[aConnector].Links.Add(b);
        if (bConnector is { } bc)
            drafts[b].Connectors[bc].Links.Add(a);
        return this;
    }

    public NetworkFixture Change(long id, Func<AirElement, AirElement> change)
    {
        drafts[id].Element = change(drafts[id].Element);
        return this;
    }

    public IReadOnlyList<AirElement> Build() => drafts.Values.Select(d => d.Element.With(b =>
        b.Connectors = d.Connectors.Select((c, i) => new AirConnector(i, c.Origin, c.Direction, c.Section, c.Flow, c.Links.Count == 0, c.Links.ToList())).ToList()))
        .ToList();

    private Draft Add(long id, AirElement element)
    {
        var withSystem = new AirElement
        {
            Id = element.Id, UniqueId = element.UniqueId, Kind = element.Kind, FittingKind = element.FittingKind, Section = element.Section,
            LengthM = element.LengthM, RoughnessM = element.RoughnessM, FlowM3S = element.FlowM3S, RevitFrictionPaPerM = element.RevitFrictionPaPerM,
            RevitPressureDropPa = element.RevitPressureDropPa, DevicePressureLossPa = element.DevicePressureLossPa, IsFan = element.IsFan,
            AxisPoints = element.AxisPoints, SystemName = SystemName, SystemTypeName = SystemType
        };
        var d = new Draft { Element = withSystem };
        drafts[id] = d;
        return d;
    }
}
