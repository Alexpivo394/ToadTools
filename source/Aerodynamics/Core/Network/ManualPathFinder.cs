using Aerodynamics.Core.Model;

namespace Aerodynamics.Core.Network;

/// <summary>Кратчайший путь между двумя выбранными элементами (01 §8.4–8.5): Дейкстра по длине, сначала с фильтром по типу системы.</summary>
public static class ManualPathFinder
{
    /// <param name="typeFilterRelaxed">Путь найден только без фильтра по типу системы.</param>
    /// <returns>Id узлов от A к B или null, если пути нет.</returns>
    public static IReadOnlyList<long>? Find(AirNetwork n, long startId, long endId, out bool typeFilterRelaxed)
    {
        typeFilterRelaxed = false;
        var graph = new GroupGraph(n, n.Elements.Keys);
        var end = Resolve(n, graph, endId, null);
        var start = Resolve(n, graph, startId, end);
        if (start is null || end is null)
            return null;
        if (start == end)
            return [start.Value];

        var filter = Filter(n, start.Value, end.Value);
        var path = filter is null ? null : ChainFinder.Dijkstra(graph, start.Value, end.Value, filter);
        if (path is null)
        {
            path = ChainFinder.Dijkstra(graph, start.Value, end.Value);
            typeFilterRelaxed = path is not null;
        }
        return path;
    }

    /// <summary>
    /// Выбранный id → узел графа: сам элемент; участок воздуховода с самым коротким путём до другой точки;
    /// для удалённой проходной детали — её ближайший сосед.
    /// </summary>
    private static long? Resolve(AirNetwork n, GroupGraph graph, long id, long? other)
    {
        if (n.Contains(id))
            return id;
        var segments = n.Segments(id);
        if (segments.Count == 1)
            return segments[0].Id;
        if (segments.Count > 1)
        {
            if (other is null)
                return segments[0].Id;
            return segments
                .Select(s => (s.Id, Path: ChainFinder.Dijkstra(graph, s.Id, other.Value)))
                .OrderBy(x => x.Path?.Count ?? int.MaxValue)
                .ThenBy(x => n.Get(x.Id).SegmentIndex)
                .First().Id;
        }
        foreach (var neighbor in n.RemovedNeighbors(id).OrderBy(x => x))
            if (Resolve(n, graph, neighbor, other) is { } resolved)
                return resolved;
        return null;
    }

    /// <summary>Фильтр узлов по типу и имени системы концов; null, если концы несовместимы (сразу поиск без фильтра).</summary>
    private static Func<long, bool>? Filter(AirNetwork n, long a, long b)
    {
        var ea = n.Get(a);
        var eb = n.Get(b);
        var equipmentA = ea.Kind == AirElementKind.Equipment;
        var equipmentB = eb.Kind == AirElementKind.Equipment;
        var typeA = SystemCalculator.NormalizeType(ea.SystemTypeName);
        var typeB = SystemCalculator.NormalizeType(eb.SystemTypeName);
        var sameName = !string.IsNullOrWhiteSpace(ea.SystemName) && ea.SystemName == eb.SystemName;
        if (!(equipmentA || equipmentB || typeA == typeB || sameName))
            return null;
        if (equipmentA && equipmentB)
            return _ => true;

        var types = new HashSet<string>();
        if (!equipmentA && typeA != SystemCalculator.NoTypeName)
            types.Add(typeA);
        if (!equipmentB && typeB != SystemCalculator.NoTypeName)
            types.Add(typeB);
        var commonName = sameName ? ea.SystemName : null;
        return id =>
        {
            var e = n.Get(id);
            return e.Kind == AirElementKind.Equipment
                   || types.Contains(SystemCalculator.NormalizeType(e.SystemTypeName))
                   || (commonName is not null && e.SystemName == commonName);
        };
    }
}
