using Aerodynamics.Core.Model;

namespace Aerodynamics.Core.Network;

/// <summary>
/// Граф сети из снимка: рёбра по связям коннекторов, рёбра оборудования (≤ 1 мм) и вентиляторов (≤ 150 мм) по близости,
/// удаление проходных деталей со сшивкой соседей, деление воздуховодов по врезкам.
/// </summary>
public static class NetworkBuilder
{
    private const double EquipmentGap = 0.001;
    private const double FanGap = 0.150;
    private const int PassThroughPasses = 8;

    public static AirNetwork Build(IReadOnlyCollection<AirElement> source, NetworkDiagnostics diag)
    {
        var elements = new Dictionary<long, AirElement>();
        foreach (var e in source)
            elements[e.Id] = e;
        var adjacency = elements.Keys.ToDictionary(id => id, _ => new SortedSet<long>());

        foreach (var e in elements.Values)
        foreach (var c in e.Connectors)
        foreach (var other in c.ConnectedElementIds)
            if (other != e.Id && elements.ContainsKey(other))
                Link(adjacency, e.Id, other);

        var list = elements.Values.OrderBy(e => e.Id).ToList();
        foreach (var e in list.Where(x => x.Kind == AirElementKind.Equipment))
        {
            var gap = e.IsFan ? FanGap : EquipmentGap;
            foreach (var o in list)
                if (o.Id != e.Id && Near(e, o, gap))
                    Link(adjacency, e.Id, o.Id);
        }
        foreach (var e in list.Where(x => x.IsFan && x.Kind != AirElementKind.Equipment))
        foreach (var o in list)
            if (o.Id != e.Id && Near(e, o, FanGap))
                Link(adjacency, e.Id, o.Id);

        var aliases = RemovePassThrough(elements, adjacency);
        DuctSplitter.Split(elements, adjacency, diag);
        return new AirNetwork(elements, adjacency, aliases);
    }

    /// <summary>Проходные детали без потерь (муфты, фланцы, ниппели, разделители, «объединения»).</summary>
    public static bool IsPassThrough(AirElement e) => e.Kind == AirElementKind.Fitting && e.FittingKind == FittingKind.Union;

    internal static void Link(Dictionary<long, SortedSet<long>> adjacency, long a, long b)
    {
        if (a == b)
            return;
        adjacency[a].Add(b);
        adjacency[b].Add(a);
    }

    internal static void Unlink(Dictionary<long, SortedSet<long>> adjacency, long a, long b)
    {
        if (adjacency.TryGetValue(a, out var sa))
            sa.Remove(b);
        if (adjacency.TryGetValue(b, out var sb))
            sb.Remove(a);
    }

    /// <summary>Удаляет проходные детали; возвращает, с какими соседями был связан каждый удалённый id.</summary>
    private static Dictionary<long, IReadOnlyList<long>> RemovePassThrough(Dictionary<long, AirElement> elements, Dictionary<long, SortedSet<long>> adjacency)
    {
        var aliases = new Dictionary<long, IReadOnlyList<long>>();
        for (var pass = 0; pass < PassThroughPasses; pass++)
        {
            var targets = elements.Values.Where(IsPassThrough).Select(e => e.Id).OrderBy(id => id).ToList();
            if (targets.Count == 0)
                return aliases;
            foreach (var id in targets)
            {
                var around = adjacency[id].Where(n => n != id).ToList();
                aliases[id] = around;
                for (var i = 0; i < around.Count; i++)
                for (var j = i + 1; j < around.Count; j++)
                    Link(adjacency, around[i], around[j]);
                foreach (var n in around)
                    adjacency[n].Remove(id);
                adjacency.Remove(id);
                elements.Remove(id);
            }
        }
        return aliases;
    }

    private static bool Near(AirElement a, AirElement b, double gap) =>
        a.Connectors.Any(ca => b.Connectors.Any(cb => ca.Origin.DistanceTo(cb.Origin) <= gap + 1e-12));
}
