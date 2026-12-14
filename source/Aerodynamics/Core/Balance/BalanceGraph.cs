namespace Aerodynamics.Core.Balance;

/// <summary>Дерево сети от источника: родители, глубины, дети, решётки ниже каждого узла.</summary>
public sealed class BalanceGraph
{
    public long SourceId { get; init; }
    public Dictionary<long, long> Parent { get; } = new();
    public Dictionary<long, int> Depth { get; } = new();
    public Dictionary<long, List<long>> Children { get; } = new();
    public List<long> Terminals { get; } = [];
    public Dictionary<long, HashSet<long>> Downstream { get; } = new();
    public HashSet<long> Dampers { get; } = [];
    public HashSet<long> Missing { get; } = [];
    public List<BalanceDiagnostic> Diagnostics { get; } = [];
    public bool IsSupply { get; init; }

    public bool IsBlocked => Diagnostics.Any(d => d.Level == DiagnosticLevel.Error);

    public bool IsDamper(long id) => Dampers.Contains(id);

    /// <summary>Путь от источника до узла по дереву.</summary>
    public List<long> PathTo(long id)
    {
        var path = new List<long> { id };
        while (Parent.TryGetValue(path[^1], out var p) && p != 0)
            path.Add(p);
        path.Reverse();
        return path;
    }

    /// <summary>Узел лежит в поддереве <paramref name="ancestor"/> (или совпадает с ним).</summary>
    public bool IsBelow(long id, long ancestor)
    {
        var current = id;
        while (true)
        {
            if (current == ancestor)
                return true;
            if (!Parent.TryGetValue(current, out var p) || p == 0)
                return false;
            current = p;
        }
    }
}
