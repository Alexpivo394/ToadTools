using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Results;

namespace Aerodynamics.Core.Network;

/// <summary>Потери элементов пути по шагам контекста; нумерация участков (02 §9.4).</summary>
public static class PathEvaluator
{
    public static List<PathItem> Evaluate(IReadOnlyList<PathStep> steps, ElementEvaluator evaluator, Func<AirElement, FlowMode?, ManualInput?> inputs)
    {
        var items = new List<PathItem>(steps.Count);
        foreach (var s in steps)
        {
            var loss = evaluator.Evaluate(s.Element, s.Context, s.Roles, s.ConnectorFlows, inputs(s.Element, s.InputMode));
            items.Add(new PathItem(s.Element, s.Context, s.Roles, loss, ""));
        }
        return Number(items);
    }

    /// <summary>
    /// «N.M»: номер участка растёт, когда меняется расход (м³/ч, до целого) или предыдущий элемент — оборудование или вентилятор.
    /// </summary>
    public static List<PathItem> Number(List<PathItem> items)
    {
        var result = new List<PathItem>(items.Count);
        var section = 0;
        var inSection = 0;
        double? previousFlow = null;
        AirElement? previous = null;
        foreach (var item in items)
        {
            var flow = Math.Round(item.Loss.FlowM3S * 3600, MidpointRounding.AwayFromZero);
            var boundary = previous is not null && (previous.Kind == AirElementKind.Equipment || previous.IsFan);
            if (previousFlow is null || flow != previousFlow || boundary)
            {
                section++;
                inSection = 0;
            }
            inSection++;
            result.Add(item with { SectionNumber = $"{section}.{inSection}" });
            previousFlow = flow;
            previous = item.Element;
        }
        return result;
    }
}
