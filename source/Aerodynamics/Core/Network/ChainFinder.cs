using Aerodynamics.Core.Model;

namespace Aerodynamics.Core.Network;

/// <summary>
/// Поиск цепочек от каждого начала (воздухораспределителя) до наружной решётки, открытого конца или оборудования (02 §8.3),
/// удаление дублей и слияние двух цепочек (02 §8.6). Соседи перебираются по возрастанию id.
/// </summary>
public sealed class ChainFinder(NodeClassifier nodes, Func<long, double> standaloneLoss)
{
    private const double PressureTolerance = 0.001;
    private const double LengthTolerance = 0.001;
    private const double FlowTolerance = 0.0001;

    private GroupGraph Graph => nodes.Graph;

    public IReadOnlyList<IReadOnlyList<long>> Find()
    {
        var members = Graph.Members.ToList();
        var starts = members.Where(nodes.IsStart).ToList();
        if (starts.Count == 0)
            starts = members.Where(nodes.IsOutdoor).ToList();
        var hasOutdoor = members.Any(nodes.IsOutdoor);
        var hasEquipment = members.Any(id => Graph.Get(id).Kind == AirElementKind.Equipment && !nodes.IsInlineEquipment(id));

        var chains = new List<IReadOnlyList<long>>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var start in starts)
        {
            IReadOnlyList<long>? path = null;
            if (hasOutdoor)
                path = FindTo(start, nodes.IsOutdoor, SelectByHops);
            path ??= FindTo(start, nodes.IsOpenEnd, SelectOpenEnd);
            if (path is null && hasEquipment)
                path = FindToEquipment(start);
            if (path is null)
                continue;
            if (keys.Add(Key(path)))
                chains.Add(path);
        }
        return TryMerge(chains);
    }

    /// <summary>Путь «решётка–решётка» допустим: оба конца — решётки, их не больше двух, хотя бы один конец наружный.</summary>
    private bool GrilleToGrille(IReadOnlyList<long> path)
    {
        var terminals = path.Count(id => Graph.Get(id).Kind == AirElementKind.Terminal);
        return terminals <= 2
               && Graph.Get(path[0]).Kind == AirElementKind.Terminal
               && Graph.Get(path[^1]).Kind == AirElementKind.Terminal
               && (nodes.IsOutdoor(path[0]) || nodes.IsOutdoor(path[^1]));
    }

    public bool IsValidChain(IReadOnlyList<long> path)
    {
        if (path.Count < 2)
            return false;
        var terminals = path.Count(id => Graph.Get(id).Kind == AirElementKind.Terminal);
        if (terminals == 0)
            return false;
        var g2g = GrilleToGrille(path);
        if (terminals > 1 && !g2g)
            return false;
        var last = path[^1];
        if (nodes.IsInlineEquipment(last) || nodes.IsBranching(last) || nodes.IsCap(last))
            return false;
        if (!(g2g || nodes.IsOpenEnd(last) || nodes.IsTerminalEquipment(last)))
            return false;
        for (var i = 1; i < path.Count; i++)
            if (!Graph.Neighbors(path[i - 1]).Contains(path[i]))
                return false;
        return true;
    }

    private sealed record Tree(Dictionary<long, long> Parent, Dictionary<long, int> Hops);

    private Tree Bfs(long start, bool allowInactive)
    {
        var parent = new Dictionary<long, long> { [start] = start };
        var hops = new Dictionary<long, int> { [start] = 0 };
        var queue = new Queue<long>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            foreach (var n in Graph.Neighbors(id))
            {
                if (parent.ContainsKey(n))
                    continue;
                var e = Graph.Get(n);
                if (e.Kind == AirElementKind.Terminal && !nodes.IsOutdoor(n))
                    continue;
                if (!allowInactive && nodes.IsInactiveDuct(n))
                    continue;
                parent[n] = id;
                hops[n] = hops[id] + 1;
                queue.Enqueue(n);
            }
        }
        return new Tree(parent, hops);
    }

    private static List<long> Trace(Tree tree, long end)
    {
        var path = new List<long> { end };
        while (tree.Parent[path[^1]] != path[^1])
            path.Add(tree.Parent[path[^1]]);
        path.Reverse();
        return path;
    }

    private List<IReadOnlyList<long>> Candidates(Tree tree, long start, Func<long, bool> isEnd) =>
        tree.Parent.Keys.Where(id => id != start && isEnd(id)).OrderBy(id => id)
            .Select(id => (IReadOnlyList<long>)Trace(tree, id))
            .Where(IsValidChain)
            .ToList();

    private IReadOnlyList<long>? FindTo(long start, Func<long, bool> isEnd, Func<List<IReadOnlyList<long>>, IReadOnlyList<long>?> select)
    {
        var a = Candidates(Bfs(start, false), start, isEnd);
        if (a.Count == 0)
            return null;
        var b = Candidates(Bfs(start, true), start, isEnd);
        var bestA = select(ThroughBoundary(a));
        var bestB = b.Count > 0 ? select(ThroughBoundary(b)) : null;
        var pair = new List<IReadOnlyList<long>>();
        if (bestA is not null)
            pair.Add(bestA);
        if (bestB is not null)
            pair.Add(bestB);
        return pair.Count == 0 ? null : select(ThroughBoundary(pair));
    }

    private IReadOnlyList<long>? FindToEquipment(long start)
    {
        var tree = Bfs(start, false);
        var paths = Candidates(tree, start, id => Graph.Get(id).Kind == AirElementKind.Equipment && !nodes.IsInlineEquipment(id));
        if (paths.Count == 0)
            return null;
        var withTerminal = paths.Where(p => p.Any(nodes.IsTerminalEquipment)).ToList();
        if (withTerminal.Count > 0)
            paths = withTerminal;
        var minHops = paths.Min(p => p.Count);
        return ByPressure(paths.Where(p => p.Count == minHops).ToList());
    }

    private List<IReadOnlyList<long>> ThroughBoundary(List<IReadOnlyList<long>> paths)
    {
        var through = paths.Where(p => p.Any(nodes.IsBoundary)).ToList();
        return through.Count > 0 ? through : paths;
    }

    private IReadOnlyList<long>? SelectByHops(List<IReadOnlyList<long>> paths)
    {
        if (paths.Count == 0)
            return null;
        var max = paths.Max(p => p.Count);
        return ByPressure(paths.Where(p => p.Count == max).ToList());
    }

    private IReadOnlyList<long>? SelectOpenEnd(List<IReadOnlyList<long>> paths)
    {
        if (paths.Count == 0)
            return null;
        var list = paths;
        var noCap = list.Where(p => !nodes.IsCap(p[^1])).ToList();
        if (noCap.Count > 0)
            list = noCap;
        var open = list.Where(p => Graph.Get(p[^1]).HasOpenConnector).ToList();
        if (open.Count > 0)
            list = open;
        var peak = list.Max(PeakDuctFlow);
        list = list.Where(p => PeakDuctFlow(p) >= peak - NodeClassifier.Eps).ToList();
        var endMax = list.Max(EndFlow);
        list = list.Where(p => Math.Abs(EndFlow(p) - endMax) <= NodeClassifier.Eps).ToList();
        return SelectByHops(list);
    }

    private double PeakDuctFlow(IReadOnlyList<long> p) =>
        p.Select(Graph.Get).Where(e => e.IsDuct).Select(e => e.FlowM3S).DefaultIfEmpty(0).Max();

    /// <summary>Расход последнего от конца воздуховода с расходом.</summary>
    private double EndFlow(IReadOnlyList<long> p)
    {
        for (var i = p.Count - 1; i >= 0; i--)
        {
            var e = Graph.Get(p[i]);
            if (e.IsDuct && e.FlowM3S > NodeClassifier.Eps)
                return e.FlowM3S;
        }
        return 0;
    }

    /// <summary>Наибольшая сумма потерь без контекста; при равенстве — длина, затем сумма расходов.</summary>
    private IReadOnlyList<long>? ByPressure(List<IReadOnlyList<long>> paths)
    {
        IReadOnlyList<long>? best = null;
        double bestLoss = 0, bestLength = 0, bestFlow = 0;
        foreach (var p in paths)
        {
            var loss = p.Sum(standaloneLoss);
            var length = p.Sum(id => Graph.Get(id).LengthM);
            var flow = p.Sum(id => Graph.Get(id).FlowM3S);
            if (best is null || Better(loss, length, flow, bestLoss, bestLength, bestFlow))
            {
                best = p;
                bestLoss = loss;
                bestLength = length;
                bestFlow = flow;
            }
        }
        return best;
    }

    internal static bool Better(double loss, double length, double flow, double bestLoss, double bestLength, double bestFlow)
    {
        if (loss > bestLoss + PressureTolerance)
            return true;
        if (loss < bestLoss - PressureTolerance)
            return false;
        if (length > bestLength + LengthTolerance)
            return true;
        if (length < bestLength - LengthTolerance)
            return false;
        return flow > bestFlow + FlowTolerance;
    }

    public static string Key(IReadOnlyList<long> path)
    {
        var forward = string.Join(">", path);
        var backward = string.Join(">", path.Reverse());
        return string.CompareOrdinal(forward, backward) <= 0 ? forward : backward;
    }

    /// <summary>Две цепочки (например «решётка → вентилятор» и «вентилятор → наружная решётка») сливаются в одну.</summary>
    private IReadOnlyList<IReadOnlyList<long>> TryMerge(List<IReadOnlyList<long>> chains)
    {
        if (chains.Count != 2 || chains.Any(c => c.Count < 2))
            return chains;
        List<long>? best = null;
        int bestLink = int.MaxValue, bestRepeats = int.MaxValue;
        foreach (var first in new[] { chains[0], chains[0].Reverse().ToList() })
        foreach (var second in new[] { chains[1], chains[1].Reverse().ToList() })
        {
            var link = Dijkstra(first[^1], second[0]);
            if (link is null)
                continue;
            var joined = new List<long>(first);
            joined.AddRange(link.Skip(1));
            joined.AddRange(second.Skip(1));
            for (var i = joined.Count - 1; i > 0; i--)
                if (joined[i] == joined[i - 1])
                    joined.RemoveAt(i);
            var connected = true;
            for (var i = 1; i < joined.Count && connected; i++)
                connected = Graph.Neighbors(joined[i - 1]).Contains(joined[i]);
            if (!connected)
                continue;
            var repeats = joined.GroupBy(x => x).Count(g => g.Count() > 1);
            var better = best is null || link.Count < bestLink
                         || (link.Count == bestLink && (repeats < bestRepeats || (repeats == bestRepeats && joined.Count > best.Count)));
            if (better)
            {
                best = joined;
                bestLink = link.Count;
                bestRepeats = repeats;
            }
        }
        return best is not null && bestRepeats <= 1 && IsValidChain(best) ? [best] : chains;
    }

    /// <summary>Кратчайший путь по длине (вес входа в узел — длина, не меньше 0,01 м).</summary>
    public static List<long>? Dijkstra(GroupGraph graph, long from, long to, Func<long, bool>? allowed = null)
    {
        var distance = new Dictionary<long, double> { [from] = 0 };
        var parent = new Dictionary<long, long>();
        var done = new HashSet<long>();
        var open = new SortedSet<(double Distance, long Id)> { (0, from) };
        while (open.Count > 0)
        {
            var (d, id) = open.Min;
            open.Remove(open.Min);
            if (!done.Add(id))
                continue;
            if (id == to)
                break;
            foreach (var n in graph.Neighbors(id))
            {
                if (done.Contains(n) || (allowed is not null && n != to && !allowed(n)))
                    continue;
                var length = graph.Get(n).LengthM;
                var nd = d + (length > 0.001 ? length : 0.01);
                if (!distance.TryGetValue(n, out var old) || nd < old - 1e-12)
                {
                    if (distance.ContainsKey(n))
                        open.Remove((old, n));
                    distance[n] = nd;
                    parent[n] = id;
                    open.Add((nd, n));
                }
            }
        }
        if (!done.Contains(to))
            return null;
        var path = new List<long> { to };
        while (path[^1] != from)
            path.Add(parent[path[^1]]);
        path.Reverse();
        return path;
    }

    private List<long>? Dijkstra(long from, long to) => Dijkstra(Graph, from, to);
}
