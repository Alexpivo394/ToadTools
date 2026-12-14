using Aerodynamics.Core.Model;

namespace Aerodynamics.Core.Network;

/// <summary>Главная ветвь группы среди цепочек (02 §9.3): приоритет концов, затем наибольшие потери с контекстом.</summary>
public static class MainChainSelector
{
    /// <param name="chains">Цепочки группы с оценкой потерь с контекстом.</param>
    /// <returns>Главная ветвь или null, если её нет.</returns>
    public static IReadOnlyList<long>? Select(IReadOnlyList<(IReadOnlyList<long> Path, double Score)> chains, NodeClassifier nodes)
    {
        var graph = nodes.Graph;
        bool AnyEnd(IReadOnlyList<long> p, Func<long, bool> test) => test(p[0]) || test(p[^1]);

        List<(IReadOnlyList<long> Path, double Score)> candidates;
        if (graph.Members.Any(nodes.IsOutdoor))
        {
            candidates = chains.Where(c => AnyEnd(c.Path, nodes.IsOutdoor)).ToList();
        }
        else
        {
            candidates = chains.Where(c => AnyEnd(c.Path, nodes.IsOpenEnd)).ToList();
            var open = candidates.Where(c => AnyEnd(c.Path, id => nodes.IsOpenEnd(id) && graph.Get(id).HasOpenConnector)).ToList();
            if (open.Count > 0)
                candidates = open;
        }
        var best = Best(candidates, graph);
        if (best is not null)
            return best;

        var withEquipment = chains.Where(c => c.Path.Any(nodes.IsTerminalEquipment)).ToList();
        return Best(withEquipment, graph);
    }

    private static IReadOnlyList<long>? Best(List<(IReadOnlyList<long> Path, double Score)> candidates, GroupGraph graph)
    {
        IReadOnlyList<long>? best = null;
        double bestScore = 0, bestLength = 0, bestFlow = 0;
        foreach (var (path, score) in candidates)
        {
            var length = path.Sum(id => graph.Get(id).LengthM);
            var flow = path.Sum(id => graph.Get(id).FlowM3S);
            if (best is null || ChainFinder.Better(score, length, flow, bestScore, bestLength, bestFlow))
            {
                best = path;
                bestScore = score;
                bestLength = length;
                bestFlow = flow;
            }
        }
        return best;
    }
}
