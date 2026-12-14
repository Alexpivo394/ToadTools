using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Results;

namespace Aerodynamics.Core.Schematic;

/// <summary>
/// Модель схемы по главной ветви (04 §3): знаки, непрерывная трасса (фасонные части — мостики между воздуховодами),
/// отростки ответвлений по направлению коннектора ответвления (С15, С16), направление острия перехода.
/// </summary>
public static class SchematicBuilder
{
    public const double StubLength = 0.6;
    private const double TerminalFace = 0.12;
    private const double Tiny2 = 1e-10;

    public static SchematicModel Build(PathResult main, AirNetwork network, string title, string systemName, double reservePercent)
    {
        var items = main.Items;
        var supply = PathContextBuilder.IsSupply(items.Select(i => i.Element.Id).ToList(), network);
        var nodes = new List<Node>();
        for (var i = 0; i < items.Count; i++)
            nodes.Add(new Node(items[i], Symbol(items[i].Element), FaceOf(items[i].Element, network)));

        Orient(nodes);
        Extend(nodes);
        Stitch(nodes);
        var mainNodes = nodes.Select((n, i) => n.ToRecord(supply, TipAlongPath(nodes, i))).ToList();
        var stubs = Stubs(nodes, network, supply);

        var reserve = Math.Max(0, reservePercent);
        var total = items.Sum(i => i.Loss.TotalPa);
        return new SchematicModel(string.IsNullOrWhiteSpace(title) ? "Принципиальная схема" : title, systemName, mainNodes, stubs,
            total, reserve, total * (1 + reserve / 100));
    }

    /// <summary>Номер участка из «N.M» или «N» (С12: одно правило везде); не число или ≤ 0 — 0.</summary>
    public static int SectionOf(string? sectionNumber)
    {
        var head = (sectionNumber ?? "").Split('.')[0].Trim();
        return int.TryParse(head, out var n) && n > 0 ? n : 0;
    }

    private sealed class Node(PathItem item, SymbolKind symbol, Vector3 face)
    {
        public PathItem Item { get; } = item;
        public AirElement Element => Item.Element;
        public SymbolKind Symbol { get; } = symbol;
        public Vector3 Face { get; } = face;
        public List<Point3> Path { get; set; } = item.Element.AxisPoints.ToList();
        public bool TowardTerminal { get; set; } = true;

        public bool IsBridge => Symbol != SymbolKind.AirTerminal && (Symbol != SymbolKind.None || Element.Kind is AirElementKind.Fitting or AirElementKind.Equipment);

        public Point3 Fallback =>
            Element.Connectors.Count > 0
                ? Mean(Element.Connectors.Select(c => c.Origin))
                : Path.Count > 0 ? Mean(Path) : default;

        public SchematicNode ToRecord(bool supply, bool tip) => new(
            Element.Id, Element.DisplayElementId, SectionOf(Item.SectionNumber), Symbol, Path, Element.Kind == AirElementKind.FlexDuct,
            supply, Face, TowardTerminal, tip, Hover(Element, Item.Loss), -1, Item.Loss.TotalPa);
    }

    private static SymbolKind Symbol(AirElement e) => e.Kind switch
    {
        AirElementKind.Terminal => SymbolKind.AirTerminal,
        AirElementKind.Equipment => SymbolKind.Equipment,
        AirElementKind.Accessory => SymbolKind.Accessory,
        AirElementKind.Fitting when e.FittingKind == FittingKind.Transition => SymbolKind.Transition,
        AirElementKind.Fitting => SymbolKind.Dot,
        _ => SymbolKind.None
    };

    /// <summary>Лицо решётки: минус направление коннектора к сети; без коннектора — вниз.</summary>
    private static Vector3 FaceOf(AirElement e, AirNetwork network)
    {
        if (e.Kind != AirElementKind.Terminal)
            return default;
        var c = e.Connectors.FirstOrDefault(x => x.ConnectedElementIds.Count > 0) ?? e.Connectors.FirstOrDefault();
        if (c is null || c.Direction.Length <= 1e-9)
            return new Vector3(0, 0, -1);
        return c.Direction * (-1 / c.Direction.Length);
    }

    /// <summary>
    /// Сначала все трассы из нескольких точек разворачиваются по ходу воздуха: начало — ближе к предыдущему узлу
    /// (у первого узла — дальше от следующего). Мостики потом строятся уже к правильным концам.
    /// </summary>
    private static void Orient(List<Node> nodes)
    {
        Point3? Anchor(int j)
        {
            var n = nodes[j];
            if (n.Path.Count >= 2)
                return n.Path[^1];
            if (n.Path.Count == 1)
                return n.Path[0];
            return n.Element.Connectors.Count > 0 ? n.Fallback : null;
        }

        for (var i = 0; i < nodes.Count; i++)
        {
            var path = nodes[i].Path;
            if (path.Count < 2)
                continue;
            Point3? before = null;
            for (var j = i - 1; j >= 0 && before is null; j--)
                before = Anchor(j);
            if (before is { } b)
            {
                if (path[^1].DistanceTo(b) + 1e-9 < path[0].DistanceTo(b))
                    path.Reverse();
                continue;
            }
            Point3? after = null;
            for (var j = i + 1; j < nodes.Count && after is null; j++)
                after = nodes[j].Path.Count > 0 ? Mean(nodes[j].Path) : nodes[j].Element.Connectors.Count > 0 ? nodes[j].Fallback : null;
            if (after is { } a && path[0].DistanceTo(a) + 1e-9 < path[^1].DistanceTo(a))
                path.Reverse();
        }
    }

    /// <summary>Шаг A: трассы без точек достраиваются по соседям; решётка — короткий отрезок по лицу.</summary>
    private static void Extend(List<Node> nodes)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            Point3? prevEnd = i > 0 && nodes[i - 1].Path.Count > 0 ? nodes[i - 1].Path[^1] : null;
            Point3? nextStart = i < nodes.Count - 1 && nodes[i + 1].Path.Count > 0 ? nodes[i + 1].Path[0] : null;

            if (n.Symbol == SymbolKind.AirTerminal)
            {
                if (prevEnd is { } p)
                    n.Path = [p, p + n.Face * TerminalFace];
                else if (nextStart is { } s)
                {
                    n.Path = [s + n.Face * TerminalFace, s];
                    n.TowardTerminal = false;
                }
                else
                {
                    var c = n.Fallback;
                    n.Path = [c, c + n.Face * TerminalFace];
                }
                continue;
            }

            if (n.Path.Count == 0)
                n.Path = Distinct([prevEnd, n.Element.Connectors.Count > 0 ? n.Fallback : null, nextStart]);
            else if (n.Path.Count == 1)
                n.Path = Distinct([prevEnd, n.Path[0], nextStart]);
            else if (prevEnd is { } p && n.Path[^1].DistanceTo(p) + 1e-9 < n.Path[0].DistanceTo(p))
                n.Path.Reverse();

            if (n.Path.Count == 1)
                n.Path.Add(n.Path[0] + new Vector3(0.0762, 0, 0));
        }
    }

    /// <summary>Шаги B и C: каждый узел начинается в конце предыдущего, мостик тянется до начала следующего.</summary>
    private static void Stitch(List<Node> nodes)
    {
        for (var i = 1; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (nodes[i - 1].Path.Count == 0 || n.Path.Count == 0)
                continue;
            var e = nodes[i - 1].Path[^1];
            if (n.IsBridge && i + 1 < nodes.Count && nodes[i + 1].Path.Count > 0)
            {
                var s = nodes[i + 1].Path[0];
                if (s.DistanceTo(e) > 1e-5)
                {
                    if (n.Element.Kind == AirElementKind.Equipment)
                        n.Path = [e, s];
                    else
                        n.Path[^1] = s;
                }
            }
            n.Path[0] = e;
            n.Path = Distinct(n.Path.Select(p => (Point3?)p));
            if (n.Path.Count < 2)
                n.Path = [e, e + new Vector3(0.06096, 0, 0)];
        }
    }

    /// <summary>
    /// Отростки: для каждого коннектора тройника, врезки или крестовины, не обращённого к соседям по ходу, — отрезок 0,6 м
    /// от середины трассы по направлению коннектора (С15). Без соседа-ответвления — тот же отрезок с id самой фасонной части (С16).
    /// </summary>
    private static List<SchematicNode> Stubs(List<Node> nodes, AirNetwork network, bool supply)
    {
        var result = new List<SchematicNode>();
        var mainIds = nodes.Select(n => n.Element.Id).ToHashSet();
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (n.Element.Kind != AirElementKind.Fitting || n.Element.FittingKind is not (FittingKind.Tee or FittingKind.Tap or FittingKind.Cross))
                continue;
            var prev = i > 0 ? nodes[i - 1].Element : null;
            var next = i < nodes.Count - 1 ? nodes[i + 1].Element : null;
            var inC = prev is null ? null : PathContextBuilder.ConnectorFor(n.Element, prev, network);
            var outC = next is null ? null : PathContextBuilder.ConnectorFor(n.Element, next, network);
            var junction = Midpoint(n.Path);
            foreach (var c in n.Element.Connectors.Where(c => c != inC && c != outC))
            {
                var dir = c.Direction.Length > 1e-9 ? c.Direction * (1 / c.Direction.Length) : new Vector3(1, 0, 0);
                var neighbor = network.Neighbors(n.Element.Id).Select(network.Get)
                    .FirstOrDefault(x => !mainIds.Contains(x.Id) && network.Touches(c, x.Id));
                var e = neighbor ?? n.Element;
                // без соседа — только данные самого коннектора: расход магистрали за расход ответвления не выдаём
                var hover = neighbor is null
                    ? new HoverInfo("Ответвление", string.IsNullOrEmpty(c.Section.SizeText) ? "—" : c.Section.SizeText,
                        c.FlowM3S > 0 ? ReportText.Flow(c.FlowM3S) + " м³/ч" : "—", "—", "—")
                    : new HoverInfo(TitleOf(neighbor), Size(neighbor), ReportText.Flow(neighbor.FlowM3S) + " м³/ч", ReportText.Velocity(neighbor.Velocity) + " м/с", "—");
                result.Add(new SchematicNode(e.Id, e.DisplayElementId, SectionOf(n.Item.SectionNumber), SymbolKind.None,
                    [junction, junction + dir * StubLength], false, supply, default, true, true, hover, i));
            }
        }
        return result;
    }

    /// <summary>Острие перехода — к меньшему сечению соседних воздуховодов, иначе по своим площадям, иначе по режиму.</summary>
    private static bool TipAlongPath(List<Node> nodes, int i)
    {
        var n = nodes[i];
        if (n.Symbol != SymbolKind.Transition)
            return true;
        double AreaAt(int j) => nodes[j].Element.Kind is AirElementKind.Duct or AirElementKind.FlexDuct or AirElementKind.Equipment
            ? nodes[j].Element.Kind == AirElementKind.Equipment ? nodes[j].Element.MaxConnectorAreaFor() : nodes[j].Element.Section.Area
            : 0;
        double before = 0, after = 0;
        for (var j = i - 1; j >= 0 && before <= 0; j--)
            before = AreaAt(j);
        for (var j = i + 1; j < nodes.Count && after <= 0; j++)
            after = AreaAt(j);
        if (before > 0 && after > 0 && Math.Abs(before - after) > 1e-9)
            return after < before;
        var c = n.Item.Context;
        if (c is { InArea: > 0, OutArea: > 0 } && Math.Abs(c.InArea - c.OutArea) > 1e-9)
            return c.OutArea < c.InArea;
        return c?.Mode != Fittings.FlowMode.Expansion;
    }

    private static double MaxConnectorAreaFor(this AirElement e) =>
        e.Connectors.Count == 0 ? e.Section.Area : e.Connectors.Max(c => c.Section.Area);

    private static HoverInfo Hover(AirElement e, ElementLoss loss) => new(
        TitleOf(e), Size(e), ReportText.Flow(loss.FlowM3S) + " м³/ч", ReportText.Velocity(loss.VelocityMS) + " м/с", ReportText.Pa(loss.TotalPa));

    private static string Size(AirElement e) => string.IsNullOrEmpty(e.Section.SizeText) ? "—" : e.Section.SizeText;

    /// <summary>Тип для подсказки: без хвоста « ID …»; пусто — вид элемента.</summary>
    private static string TitleOf(AirElement e)
    {
        var text = ReportText.TypeText(e);
        var at = text.LastIndexOf(" ID ", StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
            text = text.Substring(0, at);
        text = text.Trim();
        if (text.Length > 0)
            return text;
        return e.Kind switch
        {
            AirElementKind.Fitting => e.FittingKind switch
            {
                FittingKind.Tee => "Тройник",
                FittingKind.Tap => "Врезка",
                FittingKind.Elbow => "Отвод",
                FittingKind.Transition => "Переход",
                FittingKind.Cross => "Крестовина",
                FittingKind.Cap => "Заглушка",
                _ => "Фасонная часть"
            },
            AirElementKind.Duct or AirElementKind.FlexDuct => "Воздуховод",
            AirElementKind.Terminal => "Воздухораспределитель",
            AirElementKind.Accessory => "Арматура",
            AirElementKind.Equipment => "Оборудование",
            _ => "Элемент"
        };
    }

    private static Point3 Midpoint(IReadOnlyList<Point3> path)
    {
        if (path.Count == 0)
            return default;
        var total = 0.0;
        for (var i = 1; i < path.Count; i++)
            total += path[i].DistanceTo(path[i - 1]);
        var half = total / 2;
        for (var i = 1; i < path.Count; i++)
        {
            var seg = path[i].DistanceTo(path[i - 1]);
            if (half <= seg && seg > 0)
                return path[i - 1] + (path[i] - path[i - 1]) * (half / seg);
            half -= seg;
        }
        return path[^1];
    }

    private static List<Point3> Distinct(IEnumerable<Point3?> points)
    {
        var list = new List<Point3>();
        foreach (var p in points)
            if (p is { } v && (list.Count == 0 || (list[^1] - v).Dot(list[^1] - v) > Tiny2))
                list.Add(v);
        return list;
    }

    private static Point3 Mean(IEnumerable<Point3> points)
    {
        var list = points.ToList();
        return list.Count == 0 ? default : new Point3(list.Average(p => p.X), list.Average(p => p.Y), list.Average(p => p.Z));
    }
}
