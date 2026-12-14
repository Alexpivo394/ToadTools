using Aerodynamics.Core.Model;

namespace Aerodynamics.Core.Network;

/// <summary>Граф группы расчёта: элементы группы и рёбра сети между ними.</summary>
public sealed class GroupGraph(AirNetwork network, IEnumerable<long> members)
{
    private readonly HashSet<long> set = [..members];

    public AirNetwork Network => network;

    public IEnumerable<long> Members => set.OrderBy(id => id);

    public bool Contains(long id) => set.Contains(id);

    public AirElement Get(long id) => network.Get(id);

    /// <summary>Соседи в группе по возрастанию id.</summary>
    public IEnumerable<long> Neighbors(long id) => network.Neighbors(id).Where(set.Contains);

    public int Degree(long id) => Neighbors(id).Count();
}

/// <summary>Классификация узлов для поиска цепочек (02 §8.2).</summary>
public sealed class NodeClassifier
{
    public const double Eps = 1.0 / 3600;

    private static readonly string[] OutdoorWords = ["наруж", "улич", "фасад", "внеш", "забор", "выброс", "рнк", "outside", "outdoor", "external", "facade", "louver"];
    private static readonly string[] CapWords = ["заглуш", "plug", "end cap", "endcap", "blank"];
    private static readonly string[] SilencerWords = ["шумоглуш", "silencer", "attenuator", "глушител", "sound attenuator"];

    private readonly GroupGraph graph;
    private readonly double maxDuctFlow;

    public NodeClassifier(GroupGraph graph)
    {
        this.graph = graph;
        maxDuctFlow = graph.Members.Select(graph.Get).Where(e => e.IsDuct).Select(e => e.FlowM3S).DefaultIfEmpty(0).Max();
    }

    public GroupGraph Graph => graph;

    public bool IsInactiveDuct(long id)
    {
        var e = graph.Get(id);
        return e.IsDuct && e.FlowM3S <= Eps;
    }

    public bool IsOutdoor(long id)
    {
        var e = graph.Get(id);
        if (e.Kind != AirElementKind.Terminal)
            return false;
        if (e.IsOutdoorGrille)
            return true;
        var text = Text(e);
        if (OutdoorWords.Any(text.Contains))
            return true;
        return text.Contains("зонт") && (text.Contains("вытяж") || text.Contains("exhaust")) && maxDuctFlow > Eps
               && graph.Neighbors(id).Select(graph.Get).Any(n => n.IsDuct && n.FlowM3S >= maxDuctFlow - Eps);
    }

    public bool IsBranching(long id)
    {
        var e = graph.Get(id);
        return e.Kind == AirElementKind.Fitting && e.FittingKind is FittingKind.Tee or FittingKind.Tap or FittingKind.Cross;
    }

    public bool IsCap(long id)
    {
        var e = graph.Get(id);
        if (e.Kind != AirElementKind.Fitting)
            return false;
        if (e.FittingKind == FittingKind.Cap || CapWords.Any(Text(e).Contains))
            return true;
        var branching = IsBranching(id);
        if (e.Connectors.Count <= 1 && !branching)
            return true;
        return graph.Degree(id) <= 1 && e.FlowM3S <= Eps && !branching && e.FittingKind is FittingKind.Other or FittingKind.None;
    }

    public bool IsInlineEquipment(long id)
    {
        var e = graph.Get(id);
        if (e.Kind != AirElementKind.Equipment)
            return false;
        if (SilencerWords.Any(Text(e).Contains))
            return true;
        var around = graph.Neighbors(id).Select(graph.Get).ToList();
        return around.Count == 2 && around.All(n => n.Kind is AirElementKind.Duct or AirElementKind.FlexDuct or AirElementKind.Fitting or AirElementKind.Accessory);
    }

    public bool IsTerminalEquipment(long id) =>
        graph.Get(id).Kind == AirElementKind.Equipment && !IsInlineEquipment(id) && graph.Degree(id) <= 1;

    /// <summary>Граница участка: концевое оборудование или вентилятор.</summary>
    public bool IsBoundary(long id) => IsTerminalEquipment(id) || graph.Get(id).IsFan;

    public bool IsOpenEnd(long id)
    {
        var e = graph.Get(id);
        if (e.Kind is AirElementKind.Equipment or AirElementKind.Terminal or AirElementKind.Accessory || IsBranching(id) || IsCap(id))
            return false;
        if (e.IsDuct && e.HasOpenConnector)
            return true;
        return graph.Degree(id) <= 1 && e.SourceElementId == 0;
    }

    public bool IsStart(long id)
    {
        var e = graph.Get(id);
        if (e.Kind == AirElementKind.Equipment)
            return false;
        return (e.Kind == AirElementKind.Terminal && !IsOutdoor(id)) || (e.Kind == AirElementKind.Accessory && graph.Degree(id) <= 1);
    }

    private static string Text(AirElement e) => $"{e.FamilyName} {e.TypeName} {e.CategoryName} {e.FittingKindText}".ToLowerInvariant();
}
