using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Physics;
using Aerodynamics.Core.Results;

namespace Aerodynamics.Core.Network;

/// <summary>
/// Расчёт системы: группы по типу системы, цепочки от каждого воздухораспределителя, главная ветвь по наибольшим потерям
/// с контекстом, нумерация участков, итоги по группе. Контекст строится на каждый путь отдельно — порядок путей не влияет на результат.
/// </summary>
public sealed class SystemCalculator(AirProperties air, string fittingMethod, Func<AirElement, FlowMode?, ManualInput?> inputs,
    string pressureParameterName = LossSources.DefaultPressureParameter)
{
    public const string NoTypeName = "Без типа системы";
    private static readonly string[] ElectricalWords = ["мощность", "электр", "силов", "power", "electrical", "data", "communication"];

    private readonly ElementEvaluator evaluator = new(air, fittingMethod, pressureParameterName);

    public AirProperties Air => air;

    public string FittingMethod => fittingMethod;

    /// <param name="flagOtherSystems">Отмечать элементы с другим именем системы (выключается, когда список систем — по типам).</param>
    public SystemResult Calculate(string systemName, AirNetwork network, Action<string, int, int>? progress = null, bool flagOtherSystems = true)
    {
        Idelchik.SelfCheck();
        var standalone = Standalone(network, progress);
        var groups = new List<GroupResult>();
        var chainNumber = 0;
        foreach (var (typeName, members) in BuildGroups(network))
        {
            progress?.Invoke("Выбор основной магистрали:", groups.Count + 1, 0);
            var nodes = new NodeClassifier(new GroupGraph(network, members));
            var chains = new ChainFinder(nodes, id => standalone[id].TotalPa).Find();

            var scored = chains.Select(c => (Path: c, Score: Score(c, network))).ToList();
            var ordered = scored
                .Select((c, i) => (c.Path, c.Score, Index: i, Length: c.Path.Sum(id => network.Get(id).LengthM)))
                .OrderByDescending(c => c.Score)
                .ThenByDescending(c => c.Length)
                .ThenBy(c => c.Index)
                .ToList();
            var all = new List<PathResult>();
            for (var i = 0; i < ordered.Count; i++)
            {
                progress?.Invoke("Расчет последовательных цепочек:", i + 1, ordered.Count);
                all.Add(Path($"{systemName} · цепочка {++chainNumber}", ordered[i].Path, nodes, network));
            }

            var mainPath = MainChainSelector.Select(scored, nodes);
            var main = mainPath is null ? null : Path($"Основное направление: {typeName}", mainPath, nodes, network);
            var isSupply = main is not null
                ? PathContextBuilder.IsSupply(main.Items.Select(i => i.Element.Id).ToList(), network)
                : ElementEvaluator.IsSupply(typeName) || members.Select(network.Get).Any(e => e.Kind != AirElementKind.Equipment && ElementEvaluator.IsSupply(e.SystemClassification));
            groups.Add(new GroupResult(typeName, isSupply, main, all, main?.TotalPa ?? 0, main?.LinearPa ?? 0, main?.LocalPa ?? 0));
        }

        if (groups.All(g => g.MainChain is null))
            throw new InvalidOperationException(
                $"Главная ветвь системы «{systemName}» не найдена: нет пути от воздухораспределителя до вентилятора, наружной решётки или открытого конца. " +
                "Проверьте, что воздухораспределители подключены к сети и у воздуховодов задан расход.");

        // Элемент показывается в контексте самого нагруженного пути через него; на главной ветви — по ней.
        var losses = standalone.ToDictionary(p => p.Key, p => p.Value);
        foreach (var chain in groups.SelectMany(g => g.AllChains).OrderBy(c => c.TotalPa))
        foreach (var item in chain.Items)
            losses[item.Element.Id] = item.Loss;
        foreach (var g in groups)
        foreach (var item in g.MainChain?.Items ?? [])
            losses[item.Element.Id] = item.Loss;
        var allElements = network.Elements.Keys.OrderBy(id => id).Select(id => losses[id]).ToList();
        var pathItems = groups.SelectMany(g => g.AllChains.Concat(g.MainChain is null ? [] : [g.MainChain])).SelectMany(p => p.Items);
        var warnings = new List<MissingDataItem>();
        foreach (var g in groups)
        {
            if (g.MainChain is null)
            {
                warnings.Add(new MissingDataItem(MissingDataKind.NoMainChain, 0,
                    $"Группа «{g.SystemTypeName}»: главная ветвь не найдена — нет пути от воздухораспределителя до вентилятора, наружной решётки или открытого конца"));
                continue;
            }
            foreach (var end in new[] { g.MainChain.Items[0].Element, g.MainChain.Items[^1].Element }.Distinct())
                if (end.Kind is AirElementKind.Duct or AirElementKind.FlexDuct or AirElementKind.Fitting && end.HasOpenConnector)
                    warnings.Add(new MissingDataItem(MissingDataKind.OpenEnd, end.DisplayElementId,
                        "Главная ветвь заканчивается открытым концом — проверьте, что сеть не разорвана (элемент без системы, неподключённый коннектор)"));
        }
        var missing = MissingDataCollector.Collect(network.Elements, allElements, pathItems, flagOtherSystems ? systemName : "", warnings);
        return new SystemResult(systemName, air, groups, missing, allElements);
    }

    /// <summary>
    /// Ручной участок от A до B: кратчайший путь, ориентация по воздуху (приток — от большего расхода, вытяжка — от меньшего;
    /// при равных — A → B), одна группа с одной цепочкой. Пустой результат, если пути нет.
    /// </summary>
    public SystemResult CalculateManualPath(string name, AirNetwork network, long startId, long endId)
    {
        var path = ManualPathFinder.Find(network, startId, endId, out var relaxed);
        if (path is null || path.Count == 0)
            return new SystemResult(name, air, [], [], []);

        var ordered = PathContextBuilder.InsertTaps(path, network);
        var isSupply = PathContextBuilder.IsSupply(ordered, network);
        var first = network.Get(ordered[0]).FlowM3S;
        var last = network.Get(ordered[^1]).FlowM3S;
        if ((isSupply && last > first + NodeClassifier.Eps) || (!isSupply && first > last + NodeClassifier.Eps))
            ordered.Reverse();

        var steps = PathContextBuilder.Build(ordered, network, out _, orientedByAir: true);
        var items = PathEvaluator.Evaluate(steps, evaluator, inputs);
        var chain = new PathResult("Ручной участок", items, items.Sum(i => i.Loss.TotalPa), items[0].Element.Id, items[^1].Element.Id);
        var typeName = items.Select(i => i.Element).Where(e => e.Kind != AirElementKind.Equipment && !string.IsNullOrWhiteSpace(e.SystemTypeName))
            .Select(e => NormalizeType(e.SystemTypeName)).FirstOrDefault() ?? NoTypeName;
        var group = new GroupResult(typeName, isSupply, chain, [chain], chain.TotalPa, chain.LinearPa, chain.LocalPa);

        var extra = relaxed ? new[] { new MissingDataItem(MissingDataKind.TypeFilterRelaxed, network.Get(path[0]).DisplayElementId, "Точки относятся к разным типам систем") } : [];
        var losses = items.Select(i => i.Loss).ToList();
        var missing = MissingDataCollector.Collect(network.Elements, losses, items, name, extra);
        return new SystemResult(name, air, [group], missing, losses);
    }

    /// <summary>Нормализованный тип системы: без «электрических» частей и повторов.</summary>
    public static string NormalizeType(string? type)
    {
        if (string.IsNullOrWhiteSpace(type))
            return NoTypeName;
        var parts = type!.Split(',', ';').Select(p => p.Trim()).Where(p => p.Length > 0)
            .Where(p => !ElectricalWords.Any(w => p.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return parts.Count == 0 ? type.Trim() : string.Join(", ", parts);
    }

    /// <summary>Группы по типу системы (02 §9.1); оборудование входит в каждую.</summary>
    public static IReadOnlyList<(string TypeName, IReadOnlyList<long> Members)> BuildGroups(AirNetwork network)
    {
        var all = network.Elements.Values.OrderBy(e => e.Id).ToList();
        var equipment = all.Where(e => e.Kind == AirElementKind.Equipment).Select(e => e.Id).ToList();
        var others = all.Where(e => e.Kind != AirElementKind.Equipment).ToList();
        string TypeOf(AirElement e) => NormalizeType(string.IsNullOrWhiteSpace(e.SystemTypeName) ? e.SystemClassification : e.SystemTypeName);

        var types = others.Select(TypeOf).Distinct().OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
        var names = others.Select(e => e.SystemName).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
        if (types.Count == 0)
            return [(NoTypeName, all.Select(e => e.Id).ToList())];
        if (names.Count == 1 && types.Count > 1)
            return [(string.Join(", ", types), all.Select(e => e.Id).ToList())];
        return types.Select(t => (t, (IReadOnlyList<long>)others.Where(e => TypeOf(e) == t).Select(e => e.Id).Concat(equipment).ToList())).ToList();
    }

    /// <summary>Потери пути с контекстом: ориентация по расходу, проходные врезки, контекст, сумма полных потерь.</summary>
    private double Score(IReadOnlyList<long> chain, AirNetwork network)
    {
        var path = PathContextBuilder.InsertTaps(PathContextBuilder.OrientByFlow(chain, network), network);
        var steps = PathContextBuilder.Build(path, network, out _);
        return PathEvaluator.Evaluate(steps, evaluator, inputs).Sum(i => i.Loss.TotalPa);
    }

    private PathResult Path(string name, IReadOnlyList<long> chain, NodeClassifier nodes, AirNetwork network)
    {
        var path = PathContextBuilder.Finalize(PathContextBuilder.OrientByFlow(chain, network), nodes);
        var steps = PathContextBuilder.Build(path, network, out _);
        var items = PathEvaluator.Evaluate(steps, evaluator, inputs);
        return new PathResult(name, items, items.Sum(i => i.Loss.TotalPa), items[0].Element.Id, items[^1].Element.Id);
    }

    private Dictionary<long, ElementLoss> Standalone(AirNetwork network, Action<string, int, int>? progress)
    {
        var result = new Dictionary<long, ElementLoss>();
        var ids = network.Elements.Keys.OrderBy(id => id).ToList();
        for (var i = 0; i < ids.Count; i++)
        {
            if (i == 0 || (i + 1) % 50 == 0 || i == ids.Count - 1)
                progress?.Invoke("Подготовка элементов к расчету:", i + 1, ids.Count);
            var e = network.Get(ids[i]);
            result[e.Id] = evaluator.Evaluate(e, null, null, null, inputs(e, null));
        }
        return result;
    }
}
