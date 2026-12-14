using Aerodynamics.Core.Model;

namespace Aerodynamics.Core.Network;

/// <summary>Неориентированный граф сети: элементы снимка и их соседи (после удаления проходных деталей и деления воздуховодов).</summary>
public sealed class AirNetwork
{
    private readonly Dictionary<long, AirElement> elements;
    private readonly Dictionary<long, IReadOnlyList<long>> neighbors;
    private readonly IReadOnlyDictionary<long, IReadOnlyList<long>> aliases;

    public AirNetwork(Dictionary<long, AirElement> elements, Dictionary<long, SortedSet<long>> adjacency,
        IReadOnlyDictionary<long, IReadOnlyList<long>>? aliases = null)
    {
        this.elements = elements;
        this.aliases = aliases ?? new Dictionary<long, IReadOnlyList<long>>();
        neighbors = elements.Keys.ToDictionary(id => id, id => adjacency.TryGetValue(id, out var set) ? (IReadOnlyList<long>)set.ToList() : []);
    }

    public IReadOnlyDictionary<long, AirElement> Elements => elements;

    public AirElement Get(long id) => elements[id];

    public bool Contains(long id) => elements.ContainsKey(id);

    /// <summary>Соседи по возрастанию id.</summary>
    public IReadOnlyList<long> Neighbors(long id) => neighbors.TryGetValue(id, out var list) ? list : [];

    /// <summary>
    /// Подключён ли коннектор к элементу: напрямую, через физический воздуховод участка
    /// или через удалённую проходную деталь.
    /// </summary>
    public bool Touches(AirConnector connector, long target)
    {
        var physical = PhysicalId(target);
        foreach (var id in Expand(connector.ConnectedElementIds, 0))
            if (id == target || id == physical || PhysicalId(id) == physical)
                return true;
        return false;
    }

    /// <summary>Соседи удалённой проходной детали (пусто, если id не удалялся).</summary>
    public IReadOnlyList<long> RemovedNeighbors(long id) => aliases.TryGetValue(id, out var around) ? around : [];

    /// <summary>Участки воздуховода по порядку (пусто, если воздуховод не делился).</summary>
    public IReadOnlyList<AirElement> Segments(long physicalId) =>
        elements.Values.Where(e => e.SourceElementId == physicalId).OrderBy(e => e.SegmentIndex).ToList();

    private IEnumerable<long> Expand(IReadOnlyList<long> ids, int depth)
    {
        foreach (var id in ids)
        {
            yield return id;
            if (depth < 8 && aliases.TryGetValue(id, out var around))
                foreach (var inner in Expand(around, depth + 1))
                    yield return inner;
        }
    }

    /// <summary>Id физического элемента модели (для участка — id исходного воздуховода).</summary>
    public long PhysicalId(long id) => elements.TryGetValue(id, out var e) ? e.DisplayElementId : id;
}
