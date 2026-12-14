using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Schematic;

namespace Aerodynamics.Core.Balance;

public enum BalanceView
{
    Tree,
    Isometric
}

public enum BalanceFilter
{
    All,
    Dampers,
    Mismatch,
    Critical
}

public enum BalanceNodeKind
{
    Plain,
    Source,
    Damper,
    Terminal,
    Branch
}

/// <summary>Линия элемента на холсте балансировки.</summary>
public sealed record BalanceLine(long ElementId, IReadOnlyList<Point2> Points);

/// <summary>Узел (маркер) элемента на холсте.</summary>
public sealed record BalanceNode(long ElementId, Point2 Center, BalanceNodeKind Kind);

/// <summary>Холст схемы балансировки.</summary>
public sealed record BalanceCanvas(double Width, double Height, IReadOnlyList<BalanceLine> Lines, IReadOnlyList<BalanceNode> Nodes);

/// <summary>Раскладки схемы балансировки (05 §11.6): дерево и ЮЗ-изометрия; тепловая карта давлений (05 §11.7).</summary>
public static class BalanceLayouter
{
    private const double Margin = 55;
    private const double MinWidth = 900;
    private const double MinHeight = 520;
    private const double LeafStep = 58;
    private const double DepthStep = 76;

    public static BalanceCanvas Layout(BalanceResult r, AirNetwork net, BalanceView view)
    {
        var g = r.Graph;
        if (g.SourceId == 0 || !g.Depth.ContainsKey(g.SourceId))
            return new BalanceCanvas(MinWidth, MinHeight, [], []);
        return view == BalanceView.Isometric && Isometric(r, net) is { } iso ? iso : Tree(r);
    }

    public static BalanceNodeKind KindOf(BalanceResult r, long id)
    {
        var g = r.Graph;
        if (id == g.SourceId)
            return BalanceNodeKind.Source;
        if (r.Dampers.Any(d => d.ElementId == id))
            return BalanceNodeKind.Damper;
        if (r.Paths.Any(p => p.TerminalId == id))
            return BalanceNodeKind.Terminal;
        var children = g.Children.TryGetValue(id, out var cs) ? cs : [];
        return children.Count(c => g.Downstream.TryGetValue(c, out var d) && d.Count > 0) > 1 ? BalanceNodeKind.Branch : BalanceNodeKind.Plain;
    }

    private static BalanceCanvas Tree(BalanceResult r)
    {
        var g = r.Graph;
        var centers = new Dictionary<long, Point2>();
        var nextLeaf = Margin;
        double Place(long id)
        {
            var children = g.Children.TryGetValue(id, out var cs) ? cs : [];
            double y;
            if (children.Count == 0)
            {
                y = nextLeaf;
                nextLeaf += LeafStep;
            }
            else
            {
                y = children.Select(Place).Average();
            }
            centers[id] = new Point2(Margin + g.Depth[id] * DepthStep, y);
            return y;
        }
        Place(g.SourceId);

        var lines = new List<BalanceLine>();
        foreach (var (id, center) in centers)
        {
            if (!g.Parent.TryGetValue(id, out var parent) || parent == 0)
                continue;
            var p = centers[parent];
            if (Math.Abs(p.Y - center.Y) < 1e-9)
                lines.Add(new BalanceLine(id, [p, center]));
            else
            {
                var mid = (p.X + center.X) / 2;
                lines.Add(new BalanceLine(id, [p, new Point2(mid, p.Y), new Point2(mid, center.Y), center]));
            }
        }
        var maxDepth = g.Depth.Values.Max();
        var nodes = centers.Select(kv => new BalanceNode(kv.Key, kv.Value, KindOf(r, kv.Key))).ToList();
        return new BalanceCanvas(Math.Max(MinWidth, 110 + maxDepth * DepthStep + 180), Math.Max(MinHeight, nextLeaf - LeafStep + Margin), lines, nodes);
    }

    /// <summary>Изометрия по осям и коннекторам элементов; без точек — null (тогда дерево).</summary>
    private static BalanceCanvas? Isometric(BalanceResult r, AirNetwork net)
    {
        var g = r.Graph;
        var own = new Dictionary<long, List<Point2>>();
        foreach (var id in g.Depth.Keys)
        {
            var e = net.Get(id);
            var pts = (e.AxisPoints.Count > 0 ? e.AxisPoints : e.Connectors.Select(c => c.Origin).ToList()).Select(SchematicLayouter.Project).ToList();
            if (pts.Count > 0)
                own[id] = pts;
        }
        if (own.Count == 0)
            return null;
        var all = own.Values.SelectMany(p => p).ToList();
        var minX = all.Min(p => p.X);
        var maxX = all.Max(p => p.X);
        var minY = all.Min(p => p.Y);
        var maxY = all.Max(p => p.Y);
        var span = Math.Max(Math.Max(1e-6, maxX - minX), Math.Max(1e-6, maxY - minY));
        var scale = Math.Max(800, Math.Min(1800, g.Depth.Count * 24)) / span;
        Point2 S(Point2 p) => new(Margin + (p.X - minX) * scale, Margin + (maxY - p.Y) * scale);

        var screen = own.ToDictionary(kv => kv.Key, kv => kv.Value.Select(S).ToList());
        var centers = new Dictionary<long, Point2>();
        foreach (var id in g.Depth.Keys.OrderBy(id => g.Depth[id]))
        {
            if (screen.TryGetValue(id, out var pts))
                centers[id] = pts.Count >= 2 ? SchematicLayouter.PointAt(pts, SchematicLayouter.PolyLength(pts) / 2) : pts[0];
            else if (g.Parent.TryGetValue(id, out var parent) && centers.TryGetValue(parent, out var pc))
                centers[id] = pc;
        }

        var lines = new List<BalanceLine>();
        foreach (var id in g.Depth.Keys)
        {
            if (!centers.ContainsKey(id))
                continue;
            var e = net.Get(id);
            if (e.IsDuct && screen.TryGetValue(id, out var axis) && axis.Count >= 2)
                lines.Add(new BalanceLine(id, axis));
            else if (g.Parent.TryGetValue(id, out var parent) && parent != 0 && centers.TryGetValue(parent, out var pc) && SchematicLayouter.Distance(pc, centers[id]) > 8)
                lines.Add(new BalanceLine(id, [pc, centers[id]]));
        }
        var nodes = centers.Select(kv => new BalanceNode(kv.Key, kv.Value, KindOf(r, kv.Key))).ToList();
        // справа запас под подписи решёток
        return new BalanceCanvas(Math.Max(MinWidth, (maxX - minX) * scale + 110 + 160), Math.Max(MinHeight, (maxY - minY) * scale + 110), lines, nodes);
    }

    /// <summary>Тепловая карта: синий → зелёный (0,35) → жёлтый (0,7) → красный.</summary>
    public static Rgb Heat(double t)
    {
        t = Math.Max(0, Math.Min(1, t));
        static Rgb Lerp(Rgb a, Rgb b, double k) => new((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
        Rgb blue = new(61, 126, 166), green = new(47, 163, 107), yellow = new(224, 179, 58), red = new(211, 84, 69);
        if (t < 0.35)
            return Lerp(blue, green, t / 0.35);
        if (t < 0.7)
            return Lerp(green, yellow, (t - 0.35) / 0.35);
        return t >= 1 ? red : Lerp(yellow, red, (t - 0.7) / 0.3);
    }
}
