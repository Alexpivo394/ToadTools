using Aerodynamics.Core.Model;

namespace Aerodynamics.Core.Network;

/// <summary>Неориентированный граф сети: элементы снимка и их соседи (после удаления проходных деталей и деления воздуховодов).</summary>
public sealed class AirNetwork
{
    private readonly Dictionary<long, AirElement> elements;
    private readonly Dictionary<long, IReadOnlyList<long>> neighbors;

    public AirNetwork(Dictionary<long, AirElement> elements, Dictionary<long, SortedSet<long>> adjacency)
    {
        this.elements = elements;
        neighbors = elements.Keys.ToDictionary(id => id, id => adjacency.TryGetValue(id, out var set) ? (IReadOnlyList<long>)set.ToList() : []);
    }

    public IReadOnlyDictionary<long, AirElement> Elements => elements;

    public AirElement Get(long id) => elements[id];

    public bool Contains(long id) => elements.ContainsKey(id);

    /// <summary>Соседи по возрастанию id.</summary>
    public IReadOnlyList<long> Neighbors(long id) => neighbors.TryGetValue(id, out var list) ? list : [];

    /// <summary>Id физического элемента модели (для участка — id исходного воздуховода).</summary>
    public long PhysicalId(long id) => elements.TryGetValue(id, out var e) ? e.DisplayElementId : id;
}
