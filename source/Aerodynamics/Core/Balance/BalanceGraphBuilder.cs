using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Results;

namespace Aerodynamics.Core.Balance;

/// <summary>
/// Граф балансировки (05 §4): балансировочные дроссели (Б8 — без противопожарных), единственный источник
/// (вентилятор → наружный элемент → открытый конец), дерево обходом в ширину, классификация лишних рёбер (кольца),
/// проверки решёток, элементы без исходных данных.
/// </summary>
public static class BalanceGraphBuilder
{
    private const double Eps = 1e-9;
    private static readonly string[] DamperWords = ["дроссел", "шибер", "регулирующий клапан", "регулирующ клапан", "damper"];
    private static readonly string[] FireWords = ["огнезадерж", "противопож", "fire", "клоп", "дымоудал"];
    private static readonly string[] OutdoorWords = ["наруж", "зонт", "выброс", "воздухозабор", "outdoor", "roof"];

    public static string Text(AirElement e) => $"{e.FamilyName} {e.TypeName} {e.CategoryName} {e.FittingKindText}".ToLowerInvariant();

    /// <summary>Арматура с «дроссель», «шибер», «регулирующий клапан» или «damper», но не противопожарная (Б8).</summary>
    public static bool IsBalancingDamper(AirElement e)
    {
        if (e.Kind != AirElementKind.Accessory)
            return false;
        var text = Text(e);
        return DamperWords.Any(text.Contains) && !FireWords.Any(text.Contains);
    }

    private static bool IsOutdoor(AirElement e) => OutdoorWords.Any(Text(e).Contains);

    public static BalanceGraph Build(AirNetwork net, IReadOnlyCollection<long> members, IReadOnlyDictionary<long, ElementLoss> losses, PathResult? main)
    {
        // оборудование — только примыкающее к элементам группы: чужой вентилятор не делает источник неоднозначным
        var candidates = members.Where(net.Contains).ToHashSet();
        var set = candidates.Where(id => net.Get(id).Kind != AirElementKind.Equipment
                                         || net.Neighbors(id).Any(n => candidates.Contains(n) && net.Get(n).Kind != AirElementKind.Equipment))
            .ToHashSet();
        var elements = set.OrderBy(id => id).Select(net.Get).ToList();
        IEnumerable<long> Neighbors(long id) => net.Neighbors(id).Where(set.Contains);

        if (elements.Count == 0)
        {
            var empty = new BalanceGraph();
            empty.Diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Error, "В расчёте нет элементов системы.", []));
            return empty;
        }

        var supplyCount = elements.Count(e => ElementEvaluator.IsSupply($"{e.SystemTypeName} {e.SystemClassification}"));
        var graph = new BalanceGraph { SourceId = 0, IsSupply = supplyCount * 2 >= elements.Count };
        var source = FindSource(elements, main, graph.Diagnostics);
        if (source == 0 || !set.Contains(source))
        {
            if (graph.Diagnostics.Count == 0)
                graph.Diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Error, "Не удалось определить единственный источник системы.", []));
            return graph;
        }
        graph = new BalanceGraph { SourceId = source, IsSupply = graph.IsSupply };
        foreach (var e in elements.Where(IsBalancingDamper))
            graph.Dampers.Add(e.Id);

        // обход в ширину от источника; соседи по возрастанию id
        var extra = new SortedSet<(long, long)>();
        graph.Parent[source] = 0;
        graph.Depth[source] = 0;
        var queue = new Queue<long>();
        queue.Enqueue(source);
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            graph.Children[id] = [];
            foreach (var n in Neighbors(id))
            {
                if (!graph.Depth.ContainsKey(n))
                {
                    graph.Parent[n] = id;
                    graph.Depth[n] = graph.Depth[id] + 1;
                    graph.Children[id].Add(n);
                    queue.Enqueue(n);
                }
                else if (graph.Parent[id] != n && graph.Parent[n] != id)
                {
                    extra.Add((Math.Min(id, n), Math.Max(id, n)));
                }
            }
        }

        bool IsTerminal(long id) => net.Get(id).Kind == AirElementKind.Terminal && id != source;
        List<long> TerminalsBelow(long id)
        {
            var result = new List<long>();
            var stack = new Stack<long>();
            stack.Push(id);
            while (stack.Count > 0)
            {
                var x = stack.Pop();
                if (IsTerminal(x))
                    result.Add(x);
                foreach (var c in graph.Children.TryGetValue(x, out var cs) ? cs : [])
                    stack.Push(c);
            }
            return result;
        }

        var manyDucts = new List<long>();
        var loopsWithoutTerminals = new List<long>();
        var cycles = new List<long>();
        foreach (var (a, b) in extra)
        {
            if (TreeDistance(graph, a, b) <= 2 || graph.IsBelow(a, b) || graph.IsBelow(b, a))
                continue;
            var terminals = TerminalsBelow(a).Concat(TerminalsBelow(b)).Distinct().ToList();
            if (terminals.Count == 1)
                manyDucts.AddRange(terminals);
            else if (terminals.Count == 0)
                loopsWithoutTerminals.AddRange([a, b]);
            else
                cycles.AddRange([a, b]);
        }
        long Display(long id) => net.Get(id).DisplayElementId;
        IReadOnlyList<long> Ids(IEnumerable<long> ids) => ids.Select(Display).Where(x => x != 0).Distinct().ToList();
        if (manyDucts.Count > 0)
            graph.Diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Warning, "Во ВРУ врезается несколько воздуховодов. Для балансировки используется один путь до решётки.", Ids(manyDucts)));
        if (loopsWithoutTerminals.Count > 0)
            graph.Diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Warning, "В системе есть кольцо без воздухораспределителей — в балансировке учитывается одна его ветвь.", Ids(loopsWithoutTerminals)));
        if (cycles.Count > 0)
            graph.Diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Error, "В системе обнаружен гидравлический цикл (ветки сходятся снова). Beta-балансировка поддерживает только древовидные сети.", Ids(cycles)));
        if (graph.IsBlocked)
            return graph;

        var reachable = graph.Depth.Keys.ToHashSet();
        var unreachable = elements.Where(e => !reachable.Contains(e.Id) && (e.FlowM3S > Eps || e.Kind != AirElementKind.Terminal)).Select(e => e.Id).ToList();
        if (unreachable.Count > 0)
            graph.Diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Error, "Система содержит больше одного связного компонента.", Ids(unreachable)));
        var inner = elements.Where(e => e.Kind == AirElementKind.Terminal && e.Id != source && !IsOutdoor(e)).ToList();
        var noFlow = inner.Where(e => e.FlowM3S <= Eps).Select(e => e.Id).ToList();
        if (noFlow.Count > 0)
            graph.Diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Error, "У части ВРУ отсутствует положительный проектный расход.", Ids(noFlow)));
        var detached = inner.Where(e => !reachable.Contains(e.Id)).Select(e => e.Id).ToList();
        if (detached.Count > 0)
            graph.Diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Error, "Часть ВРУ не связана с найденным источником.", Ids(detached)));
        if (inner.Count == 0)
            graph.Diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Error, "В системе не найдены внутренние ВРУ для балансировки.", []));

        graph.Terminals.AddRange(inner.Where(e => e.FlowM3S > Eps && reachable.Contains(e.Id)).Select(e => e.Id));
        foreach (var t in graph.Terminals)
            foreach (var id in graph.PathTo(t))
            {
                if (!graph.Downstream.TryGetValue(id, out var down))
                    graph.Downstream[id] = down = [];
                down.Add(t);
            }

        // нет исходных данных: требующие ввода элементы, кроме дросселей и воздуховодов
        foreach (var id in reachable)
        {
            var e = net.Get(id);
            if (graph.IsDamper(id) || e.IsDuct)
                continue;
            if (losses.TryGetValue(id, out var loss) && loss.RequiresInput)
                graph.Missing.Add(id);
        }
        if (graph.Missing.Count > 0)
            graph.Diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Warning,
                $"Не заполнены исходные потери/КМС у {graph.Missing.Count} элементов. В балансировке их вклад принят равным 0 Па.", Ids(graph.Missing)));
        return graph;
    }

    private static long FindSource(List<AirElement> elements, PathResult? main, List<BalanceDiagnostic> diagnostics)
    {
        var fans = elements.Where(e => e.Kind == AirElementKind.Equipment && e.IsFan).ToList();
        if (fans.Count > 1)
        {
            diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Error, "Найдено несколько вентиляторов/источников. Балансировка одной системой неоднозначна.",
                fans.Select(e => e.DisplayElementId).Distinct().ToList()));
            return 0;
        }
        if (fans.Count == 1)
            return fans[0].Id;

        var outdoor = elements.Where(e => IsOutdoor(e) && (e.Kind == AirElementKind.Terminal || e.HasOpenConnector)).ToList();
        if (outdoor.Count > 1)
        {
            diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Error, "Найдено несколько возможных наружных источников.", outdoor.Select(e => e.DisplayElementId).Distinct().ToList()));
            return 0;
        }
        if (outdoor.Count == 1)
            return outdoor[0].Id;

        var open = elements.Where(e => e.HasOpenConnector && e.Kind != AirElementKind.Terminal)
            .OrderByDescending(e => e.FlowM3S).ThenByDescending(e => e.Section.Area).ToList();
        if (open.Count == 1)
            return open[0].Id;
        if (open.Count > 1)
        {
            var ends = main is { Items.Count: > 0 } ? new[] { main.Items[0].Element.Id, main.Items[^1].Element.Id } : [];
            foreach (var end in ends)
                if (open.Any(e => e.Id == end))
                    return end;
            diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Error, "Найдено несколько возможных открытых источников.", open.Select(e => e.DisplayElementId).Distinct().ToList()));
        }
        return 0;
    }

    private static int TreeDistance(BalanceGraph g, long a, long b)
    {
        var ancestors = new HashSet<long>();
        for (var x = a; ; x = g.Parent[x])
        {
            ancestors.Add(x);
            if (g.Parent[x] == 0)
                break;
        }
        var lca = b;
        while (!ancestors.Contains(lca) && g.Parent[lca] != 0)
            lca = g.Parent[lca];
        return g.Depth[a] + g.Depth[b] - 2 * g.Depth[lca];
    }
}
