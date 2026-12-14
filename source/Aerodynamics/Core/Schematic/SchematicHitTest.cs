namespace Aerodynamics.Core.Schematic;

/// <summary>Что под курсором: номерок участка, знак или линия элемента.</summary>
public sealed record SchematicHit(int Section, long ElementId, long DisplayId, bool IsBadge, bool IsBranch, HoverInfo Hover, Point2 Anchor);

/// <summary>
/// Хит-тест схемы (04 §7): номерки, затем знаки (радиус 14, приоритетнее линии своего узла — С9), затем линии
/// (9 px, отросток 8 px). Выбор (С11): элемент; Ctrl или номерок — весь участок; отросток — элемент ответвления.
/// </summary>
public static class SchematicHitTest
{
    private const double SymbolRadius = 14;
    private const double LineThreshold = 9;
    private const double StubThreshold = 8;

    public static SchematicHit? Hit(SchematicLayout l, Point2 p)
    {
        for (var i = l.Badges.Count - 1; i >= 0; i--)
        {
            var b = l.Badges[i];
            var r = b.Diameter / 2;
            if (SchematicLayouter.Distance(p, b.Center) <= r + 4)
                return new SchematicHit(b.Section, 0, 0, true, false, b.Hover, new Point2(b.Center.X + r + 8, b.Center.Y - r));
        }

        SchematicHit? best = null;
        var bestScore = double.MaxValue;
        foreach (var line in l.Lines)
        {
            var node = line.Node;
            if (node.Symbol != SymbolKind.None)
            {
                var d = SchematicLayouter.Distance(p, line.SymbolCenter);
                // знак своего узла важнее его же линии: смещение оценки на порог линии
                if (d <= SymbolRadius && d - LineThreshold < bestScore)
                {
                    bestScore = d - LineThreshold;
                    best = Make(line, new Point2(line.SymbolCenter.X + 14, line.SymbolCenter.Y - 10));
                    continue;
                }
            }
            var threshold = line.IsBranch ? StubThreshold : LineThreshold;
            var dl = double.MaxValue;
            for (var i = 1; i < line.Points.Count; i++)
                dl = Math.Min(dl, SchematicLayouter.DistanceToSegment(p, line.Points[i - 1], line.Points[i]));
            if (dl <= threshold && dl < bestScore)
            {
                bestScore = dl;
                best = Make(line, new Point2(p.X + 14, p.Y - 10));
            }
        }
        return best;
    }

    /// <summary>Id элементов модели к выделению.</summary>
    public static IReadOnlyList<long> Selection(SchematicLayout l, SchematicHit hit, bool wholeSection)
    {
        if (hit.Section > 0 && !hit.IsBranch && (hit.IsBadge || wholeSection))
        {
            var ids = l.Lines.Where(x => !x.IsBranch && x.Node.Section == hit.Section).Select(x => x.Node.DisplayId).Distinct().ToList();
            if (ids.Count > 0)
                return ids;
        }
        return hit.DisplayId != 0 ? [hit.DisplayId] : [];
    }

    private static SchematicHit Make(Polyline line, Point2 anchor) =>
        new(line.Node.Section, line.Node.ElementId, line.Node.DisplayId, false, line.IsBranch, line.Node.Hover, anchor);
}
