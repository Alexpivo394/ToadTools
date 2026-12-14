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

    public SystemResult Calculate(string systemName, AirNetwork network, Action<string, int, int>? progress = null)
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
                : ElementEvaluator.IsSupply(typeName);
            groups.Add(new GroupResult(typeName, isSupply, main, all, main?.TotalPa ?? 0, main?.LinearPa ?? 0, main?.LocalPa ?? 0));
        }

        if (groups.All(g => g.MainChain is null))
            throw new InvalidOperationException(
                $"Главная ветвь системы «{systemName}» не найдена: нет пути от воздухораспределителя до вентилятора, наружной решётки или открытого конца. " +
                "Проверьте, что воздухораспределители подключены к сети и у воздуховодов задан расход.");

        var losses = standalone.ToDictionary(p => p.Key, p => p.Value);
        foreach (var g in groups)
        foreach (var item in g.MainChain?.Items ?? [])
            losses[item.Element.Id] = item.Loss;
        var allElements = network.Elements.Keys.OrderBy(id => id).Select(id => losses[id]).ToList();
        return new SystemResult(systemName, air, groups, [], allElements);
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
