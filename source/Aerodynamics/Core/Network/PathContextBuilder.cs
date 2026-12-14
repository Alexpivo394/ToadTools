using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Results;

namespace Aerodynamics.Core.Network;

/// <summary>Шаг пути: снимок для расчёта (возможно, копия с уточнёнными данными), контекст потока и роли тройника.</summary>
public sealed record PathStep(AirElement Element, FlowContext? Context, TeeRoles? Roles, IReadOnlyDictionary<int, double>? ConnectorFlows, FlowMode? InputMode);

/// <summary>
/// Контекст потока на пути (02 §8.4–8.5, М2): ориентация, обрезка хвоста, вставка проходных врезок,
/// расходы и сечения фасонных частей по соседям вдоль воздуха. Элементы сети не меняются — результат в отдельных шагах.
/// </summary>
public static class PathContextBuilder
{
    private const double Eps = NodeClassifier.Eps;

    /// <summary>Путь от меньшего расхода к большему.</summary>
    public static List<long> OrientByFlow(IReadOnlyList<long> path, AirNetwork net)
    {
        var list = path.ToList();
        if (list.Count > 1 && net.Get(list[0]).FlowM3S > net.Get(list[^1]).FlowM3S)
            list.Reverse();
        return list;
    }

    /// <summary>Обрезка неактивного хвоста и вставка проходных врезок.</summary>
    public static List<long> Finalize(IReadOnlyList<long> path, NodeClassifier nodes)
    {
        var list = path.ToList();
        var graph = nodes.Graph;
        while (list.Count > 2)
        {
            var last = list[^1];
            var removable = nodes.IsInactiveDuct(last) || nodes.IsCap(last) || nodes.IsBranching(last);
            if (!removable)
                break;
            var keep = (nodes.IsOutdoor(last) || nodes.IsOpenEnd(last)) && list.Take(list.Count - 1).Any(nodes.IsTerminalEquipment);
            if (keep)
                break;
            list.RemoveAt(list.Count - 1);
        }
        return InsertTaps(list, graph.Network);
    }

    /// <summary>Между соседними участками одного воздуховода вставляется врезка, подключённая к обоим.</summary>
    public static List<long> InsertTaps(IReadOnlyList<long> path, AirNetwork net)
    {
        var result = new List<long>();
        for (var i = 0; i < path.Count; i++)
        {
            if (i > 0)
            {
                var a = net.Get(path[i - 1]);
                var b = net.Get(path[i]);
                if (a.SourceElementId != 0 && a.SourceElementId == b.SourceElementId && Math.Abs(a.SegmentIndex - b.SegmentIndex) == 1)
                {
                    var tap = net.Neighbors(a.Id)
                        .Where(id => net.Neighbors(b.Id).Contains(id))
                        .Select(net.Get)
                        .Where(e => e.Kind == AirElementKind.Fitting && e.FittingKind == FittingKind.Tap)
                        .OrderByDescending(e => net.Neighbors(e.Id).Count)
                        .ThenBy(e => e.Id)
                        .FirstOrDefault();
                    if (tap is not null)
                        result.Add(tap.Id);
                }
            }
            result.Add(path[i]);
        }
        return result;
    }

    /// <summary>Приточная ли система на пути: преобладающий тип среди элементов, кроме оборудования.</summary>
    public static bool IsSupply(IReadOnlyList<long> path, AirNetwork net)
    {
        var types = path.Select(net.Get).Where(e => e.Kind != AirElementKind.Equipment)
            .Select(e => string.IsNullOrWhiteSpace(e.SystemTypeName) ? e.SystemClassification : e.SystemTypeName)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .GroupBy(t => t)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key)
            .FirstOrDefault();
        return ElementEvaluator.IsSupply(types);
    }

    /// <summary>
    /// Шаги пути вдоль воздуха. <paramref name="path"/> идёт от меньшего расхода к большему;
    /// в приточной системе он разворачивается (воздух от вентилятора).
    /// </summary>
    public static IReadOnlyList<PathStep> Build(IReadOnlyList<long> path, AirNetwork net, out bool isSupply, bool orientedByAir = false)
    {
        isSupply = IsSupply(path, net);
        var air = path.ToList();
        if (isSupply && !orientedByAir)
            air.Reverse();

        var steps = new List<PathStep>();
        for (var i = 0; i < air.Count; i++)
        {
            var e = net.Get(air[i]);
            var prev = i > 0 ? net.Get(air[i - 1]) : null;
            var next = i < air.Count - 1 ? net.Get(air[i + 1]) : null;
            steps.Add(e.Kind switch
            {
                AirElementKind.Fitting => Fitting(e, prev, next, net, isSupply),
                AirElementKind.Accessory => new PathStep(AccessoryView(e, net), null, null, null, null),
                AirElementKind.Duct or AirElementKind.FlexDuct => new PathStep(SegmentView(e, prev, next), null, null, null, null),
                _ => new PathStep(e, null, null, null, null)
            });
        }
        return steps;
    }

    private static PathStep Fitting(AirElement e, AirElement? prev, AirElement? next, AirNetwork net, bool isSupply)
    {
        var inConnector = prev is null ? null : ConnectorFor(e, prev, net);
        var outConnector = next is null ? null : ConnectorFor(e, next, net);
        var qIn = prev?.FlowM3S ?? 0;
        var qOut = next?.FlowM3S ?? 0;

        switch (e.FittingKind)
        {
            case FittingKind.Tee:
            {
                var flows = e.Connectors.ToDictionary(c => c.Index, c => ConnectorFlow(e, c, net));
                var roles = TeeRoleResolver.Resolve(e, inConnector?.Index ?? -1, outConnector?.Index ?? -1, isSupply, flows);
                Section? Sec(int index) => e.Connectors.FirstOrDefault(c => c.Index == index)?.Section;
                var branchFlow = flows.TryGetValue(roles.BranchIndex, out var qb) ? qb : 0;
                var context = new FlowContext(qIn, qOut, branchFlow, inConnector?.Section, outConnector?.Section, Sec(roles.BranchIndex), roles.Mode, isSupply);
                return new PathStep(e, context, roles, flows, roles.Mode);
            }
            case FittingKind.Tap:
            {
                var context = TapContext(e, prev, next, net, isSupply);
                return new PathStep(e, context, null, null, context.Mode);
            }
            case FittingKind.Transition:
            {
                var maxDuct = net.Neighbors(e.Id).Select(net.Get).Where(n => n.IsDuct && n.FlowM3S > Eps).Select(n => n.FlowM3S).DefaultIfEmpty(0).Max();
                if (maxDuct >= Positive.Max(qIn, qOut) + Eps)
                    qIn = qOut = maxDuct;
                var aIn = inConnector?.Section.Area ?? 0;
                var aOut = outConnector?.Section.Area ?? 0;
                var mode = aIn > 0 && aOut > 0 ? aOut > aIn ? FlowMode.Expansion : FlowMode.Contraction : FlowMode.Pass;
                return new PathStep(e, new FlowContext(qIn, qOut, 0, inConnector?.Section, outConnector?.Section, null, mode, isSupply), null, null, null);
            }
            default:
            {
                var others = e.Connectors.Where(c => c != inConnector && c != outConnector).OrderByDescending(c => c.Section.Area).FirstOrDefault();
                var context = new FlowContext(qIn, qOut, 0, inConnector?.Section, outConnector?.Section, others?.Section, FlowMode.Pass, isSupply);
                return new PathStep(e, context, null, null, null);
            }
        }
    }

    /// <summary>
    /// Врезка: магистраль — участки одного воздуховода среди соседей (или самый большой воздуховод), остальное — ответвление.
    /// «Проход», если оба соседа по пути на магистрали.
    /// </summary>
    private static FlowContext TapContext(AirElement tap, AirElement? prev, AirElement? next, AirNetwork net, bool isSupply)
    {
        var around = net.Neighbors(tap.Id).Select(net.Get).ToList();
        var ducts = around.Where(n => n.IsDuct).ToList();
        var main = ducts.Where(d => d.SourceElementId != 0)
            .GroupBy(d => d.SourceElementId)
            .Where(g => g.Count() >= 2)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Max(d => d.FlowM3S))
            .Select(g => g.ToList())
            .FirstOrDefault()
            ?? ducts.OrderByDescending(d => d.Section.Area).ThenByDescending(d => d.FlowM3S).Take(1).ToList();
        var mainIds = main.Select(d => d.Id).ToHashSet();
        var branches = around.Where(n => !mainIds.Contains(n.Id)).ToList();

        var branchElement = prev is not null && !mainIds.Contains(prev.Id) ? prev
            : next is not null && !mainIds.Contains(next.Id) ? next
            : null;
        var branchFlow = branchElement is not null
            ? FlowThrough(tap.Id, branchElement, net)
            : branches.Select(b => FlowThrough(tap.Id, b, net)).DefaultIfEmpty(0).Max();
        var branchConnector = tap.Connectors.FirstOrDefault(c => branches.Any(b => net.Touches(c, b.Id)))
                              ?? tap.Connectors.OrderBy(c => c.Section.Area).FirstOrDefault();
        var branchSection = branchElement is { Section.Area: > 0 } && branchElement.IsDuct ? branchElement.Section : branchConnector?.Section;

        var pass = prev is not null && next is not null && mainIds.Contains(prev.Id) && mainIds.Contains(next.Id);
        if (pass)
            return new FlowContext(prev!.FlowM3S, next!.FlowM3S, branchFlow, prev.Section, next.Section, branchSection, FlowMode.Pass, isSupply);

        var trunk = main.OrderByDescending(d => d.FlowM3S).ThenBy(d => d.Id).FirstOrDefault();
        var qIn = trunk?.FlowM3S ?? Positive.Max(prev?.FlowM3S ?? 0, next?.FlowM3S ?? 0);
        var rest = main.Where(d => d != trunk).Select(d => d.FlowM3S).ToList();
        var qOut = rest.Count > 0 ? rest.Min() : Math.Max(0, qIn - branchFlow);
        var trunkSection = trunk?.Section ?? tap.Section;
        return new FlowContext(qIn, qOut, branchFlow, trunkSection, trunkSection, branchSection ?? trunkSection, FlowMode.Branch, isSupply);
    }

    /// <summary>Расход через коннектор фасонной части: у примыкающего элемента, через фасонные части и арматуру до ближайшего с расходом.</summary>
    private static double ConnectorFlow(AirElement fitting, AirConnector connector, AirNetwork net)
    {
        var neighbor = net.Neighbors(fitting.Id).Select(net.Get).FirstOrDefault(n => net.Touches(connector, n.Id) || n.Connectors.Any(c => net.Touches(c, fitting.Id) && c.Origin.DistanceTo(connector.Origin) <= 0.05));
        neighbor ??= NearestNeighbor(fitting, connector, net);
        return neighbor is null ? 0 : FlowThrough(fitting.Id, neighbor, net);
    }

    private static AirElement? NearestNeighbor(AirElement fitting, AirConnector connector, AirNetwork net)
    {
        AirElement? best = null;
        var bestDistance = 0.3;
        foreach (var n in net.Neighbors(fitting.Id).Select(net.Get))
        {
            var points = n.Connectors.Select(c => c.Origin).Concat(n.AxisPoints);
            foreach (var p in points)
            {
                var d = p.DistanceTo(connector.Origin);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = n;
                }
            }
        }
        return best;
    }

    private static double FlowThrough(long from, AirElement start, AirNetwork net)
    {
        if (start.FlowM3S > Eps)
            return start.FlowM3S;
        var visited = new HashSet<long> { from, start.Id };
        var queue = new Queue<AirElement>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var e = queue.Dequeue();
            if (e.FlowM3S > Eps)
                return e.FlowM3S;
            if (e.Kind is not (AirElementKind.Fitting or AirElementKind.Accessory) && e.Id != start.Id)
                continue;
            foreach (var n in net.Neighbors(e.Id))
                if (visited.Add(n))
                    queue.Enqueue(net.Get(n));
        }
        return 0;
    }

    /// <summary>Коннектор элемента, подключённый к соседу; без явной связи — ближайший к соседу по положению.</summary>
    public static AirConnector? ConnectorFor(AirElement e, AirElement neighbor, AirNetwork net)
    {
        var direct = e.Connectors.Where(c => net.Touches(c, neighbor.Id)).OrderByDescending(c => c.Section.Area).FirstOrDefault();
        if (direct is not null)
            return direct;
        var back = neighbor.Connectors.FirstOrDefault(c => net.Touches(c, e.Id));
        List<Point3> targets = back is not null ? [back.Origin] : neighbor.Connectors.Select(c => c.Origin).Concat(neighbor.AxisPoints).ToList();
        AirConnector? best = null;
        var bestDistance = double.MaxValue;
        foreach (var c in e.Connectors)
        foreach (var p in targets)
        {
            var d = c.Origin.DistanceTo(p);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = c;
            }
        }
        return bestDistance <= 0.3 ? best : null;
    }

    /// <summary>Арматура на пути показывает расход и сечение воздуховода с наибольшим расходом (02 §5.6).</summary>
    private static AirElement AccessoryView(AirElement e, AirNetwork net)
    {
        var duct = net.Neighbors(e.Id).Select(net.Get).Where(n => n.IsDuct && n.FlowM3S > Eps).OrderByDescending(n => n.FlowM3S).ThenBy(n => n.Id).FirstOrDefault();
        if (duct is null)
            return e;
        var velocity = duct.VelocityMS is > 0 ? duct.VelocityMS : duct.Section.Area > 0 ? duct.FlowM3S / duct.Section.Area : e.VelocityMS;
        return e.With(b =>
        {
            b.FlowM3S = duct.FlowM3S;
            b.VelocityMS = velocity;
            b.Section = duct.Section;
        });
    }

    /// <summary>Участок без расхода берёт наименьший расход соседних воздуховодов пути (02 §3.5).</summary>
    private static AirElement SegmentView(AirElement e, AirElement? prev, AirElement? next)
    {
        if (e.SourceElementId == 0 || e.FlowM3S > Eps)
            return e;
        var q = Positive.Min(prev is { IsDuct: true } ? prev.FlowM3S : 0, next is { IsDuct: true } ? next.FlowM3S : 0);
        if (q <= Eps)
            return e;
        return e.With(b =>
        {
            b.FlowM3S = q;
            b.VelocityMS = e.Section.Area > 0 ? q / e.Section.Area : e.VelocityMS;
        });
    }
}
