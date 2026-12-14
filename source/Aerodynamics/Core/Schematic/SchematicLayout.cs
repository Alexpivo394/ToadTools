using System.Globalization;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Results;

namespace Aerodynamics.Core.Schematic;

/// <summary>Точка на холсте, пиксели.</summary>
public readonly record struct Point2(double X, double Y);

/// <summary>Прямоугольник на холсте.</summary>
public readonly record struct Rect2(double X, double Y, double Width, double Height);

/// <summary>Ломаная узла на холсте и точка его знака.</summary>
public sealed record Polyline(SchematicNode Node, IReadOnlyList<Point2> Points, Point2 SymbolCenter, Point2 Tangent, bool IsBranch);

/// <summary>Круглый номерок участка.</summary>
public sealed record Badge(int Section, Point2 Center, double Diameter, string Text, HoverInfo Hover);

/// <summary>Точка профиля давления: нарастающий итог на входе участка.</summary>
public sealed record ProfilePoint(int Section, double CumulativePa, string Label, bool Boundary);

/// <summary>Раскладка схемы на холсте: всё, что нужно для отрисовки и хит-теста.</summary>
public sealed record SchematicLayout(
    double Width,
    double Height,
    IReadOnlyList<Polyline> Lines,
    IReadOnlyList<Badge> Badges,
    IReadOnlyList<ProfilePoint> Profile,
    Rect2 Sparkline,
    Rect2 Footer,
    string FooterLine1,
    string FooterLine2,
    string Title,
    string Subtitle,
    string? Message,
    bool HasSections);

/// <summary>
/// Раскладка (04 §4, §6): ЮЗ-изометрия, масштаб по числу узлов, номерки участков на середине трассы участка (С6),
/// разведённые и с линиями и знаками (С3), холст без выхода влево, профиль давления по ходу трассы (С7).
/// </summary>
public static class SchematicLayouter
{
    public const double Margin = 40;
    public const double TitleBand = 52;
    private const double Top = Margin + TitleBand;
    private const double SparklineHeight = 84;
    private const double SparklineGap = 14;
    private const double FooterHeight = 72;
    private const double MinWidth = 620;
    private const double MinHeight = 400;
    private const double BadgeSize = 26;
    private const double SymbolRadius = 12;
    private const double MinStub = 16;
    private static readonly double Cos30 = Math.Sqrt(3) / 2;
    private static readonly double[] Radii = [18, 28, 40, 54, 70, 88, 108, 132];
    private static readonly double[] Angles = [-90, 90, -45, 45, -135, 135, 0, 180, -60, 60, -120, 120, -20, 20, -160, 160];

    /// <summary>ЮЗ-изометрия: u = (X − Y)·cos30°, v = (X + Y)·sin30° + Z.</summary>
    public static Point2 Project(Point3 p) => new((p.X - p.Y) * Cos30, (p.X + p.Y) * 0.5 + p.Z);

    public static SchematicLayout Layout(SchematicModel m)
    {
        var title = m.Title;
        var subtitle = string.IsNullOrWhiteSpace(m.SystemName) ? "Аэродинамика · однолинейная схема" : $"Система: {m.SystemName}";
        var hasSections = m.Main.Any(n => n.Section > 0);
        if (m.Main.Count == 0)
            return Placeholder(title, subtitle, "Нет элементов основной магистрали");
        var all = m.Main.Concat(m.Stubs).SelectMany(n => n.Path).Select(Project).ToList();
        if (all.Count == 0)
            return Placeholder(title, subtitle, "Нет геометрии для построения схемы");

        var minX = all.Min(p => p.X);
        var maxX = all.Max(p => p.X);
        var minY = all.Min(p => p.Y);
        var maxY = all.Max(p => p.Y);
        var n = m.Main.Count(x => x.Path.Count > 0) + m.Stubs.Count(x => x.Path.Count > 0);
        var target = Math.Max(780, Math.Min(1600, n * 36));
        var scale = target / Math.Max(Math.Max(1e-6, maxX - minX), Math.Max(1e-6, maxY - minY));
        Point2 Screen(Point3 p)
        {
            var q = Project(p);
            return new Point2(Margin + (q.X - minX) * scale, Top + (maxY - q.Y) * scale);
        }

        var lines = new List<Polyline>();
        foreach (var node in m.Main)
        {
            if (node.Path.Count == 0)
                continue;
            var pts = node.Path.Select(Screen).ToList();
            lines.Add(new Polyline(node, pts, SymbolCenter(node, pts), Tangent(node, pts), false));
        }
        foreach (var stub in m.Stubs)
        {
            if (stub.Path.Count == 0)
                continue;
            var parent = stub.Parent >= 0 && stub.Parent < m.Main.Count ? lines.FirstOrDefault(l => ReferenceEquals(l.Node, m.Main[stub.Parent])) : null;
            var a = Screen(stub.Path[0]);
            var b = Screen(stub.Path[^1]);
            var d = new Point2(b.X - a.X, b.Y - a.Y);
            var len = Length(d);
            if (len < 1e-9)
                d = new Point2(12, 0);
            else if (len < MinStub)
                d = new Point2(d.X / len * MinStub, d.Y / len * MinStub);
            var start = parent?.SymbolCenter ?? a;
            lines.Add(new Polyline(stub, [start, new Point2(start.X + d.X, start.Y + d.Y)], start, Normalize(d), true));
        }

        var badges = hasSections ? Badges(m, lines) : [];

        // С3: ничего не уходит левее поля
        var left = Math.Min(lines.SelectMany(l => l.Points).Min(p => p.X), badges.Count == 0 ? double.MaxValue : badges.Min(b => b.Center.X - b.Diameter / 2));
        if (left < Margin)
        {
            var dx = Margin - left;
            Point2 Shift(Point2 p) => new(p.X + dx, p.Y);
            lines = lines.Select(l => l with { Points = l.Points.Select(Shift).ToList(), SymbolCenter = Shift(l.SymbolCenter) }).ToList();
            badges = badges.Select(b => b with { Center = Shift(b.Center) }).ToList();
        }

        var right = Math.Max(lines.SelectMany(l => l.Points).Max(p => p.X), badges.Count == 0 ? 0 : badges.Max(b => b.Center.X + b.Diameter / 2));
        var bottom = Math.Max(lines.SelectMany(l => l.Points).Max(p => p.Y), badges.Count == 0 ? 0 : badges.Max(b => b.Center.Y + b.Diameter / 2));
        var width = Math.Max(MinWidth, right + Margin);
        var inner = Math.Max(420, width - 2 * Margin);
        var sparkline = new Rect2(Margin, bottom + SparklineGap, inner, SparklineHeight);
        var footer = new Rect2(Margin, sparkline.Y + SparklineHeight + 12, inner, FooterHeight);
        var height = Math.Max(MinHeight, footer.Y + FooterHeight + Margin);

        return new SchematicLayout(width, height, lines, badges, Profile(m), sparkline, footer,
            $"{ReportText.Pa(m.TotalPa)}|{m.ReservePercent.ToString("0.##", ReportText.Culture)}%",
            $"{ReportText.Pa(m.TotalWithReservePa)}|ЮЗ изометрия", title, subtitle, null, hasSections);
    }

    private static SchematicLayout Placeholder(string title, string subtitle, string message) =>
        new(MinWidth, MinHeight, [], [], [], new Rect2(Margin, Top, 400, 0), new Rect2(Margin, Top, 400, FooterHeight),
            message, "", title, subtitle, message, false);

    private static Point2 SymbolCenter(SchematicNode node, List<Point2> pts) =>
        node.Symbol == SymbolKind.AirTerminal ? node.PathRunsTowardTerminal ? pts[^1] : pts[0] : PointAt(pts, PolyLength(pts) / 2);

    private static Point2 Tangent(SchematicNode node, List<Point2> pts)
    {
        if (node.Symbol == SymbolKind.AirTerminal)
        {
            var f = node.FaceOutward;
            var t = new Point2((f.X - f.Y) * Cos30, -((f.X + f.Y) * 0.5 + f.Z));
            if (Length(t) > 1e-6)
                return Normalize(t);
            for (var i = pts.Count - 1; i > 0; i--)
                if (Distance(pts[i], pts[i - 1]) > 1e-9)
                    return Normalize(new Point2(pts[i].X - pts[i - 1].X, pts[i].Y - pts[i - 1].Y));
            return new Point2(0, 1);
        }
        var half = PolyLength(pts) / 2;
        for (var i = 1; i < pts.Count; i++)
        {
            var seg = Distance(pts[i], pts[i - 1]);
            if (half <= seg && seg > 1e-9)
                return Normalize(new Point2(pts[i].X - pts[i - 1].X, pts[i].Y - pts[i - 1].Y));
            half -= seg;
        }
        var whole = new Point2(pts[^1].X - pts[0].X, pts[^1].Y - pts[0].Y);
        return Length(whole) > 1e-9 ? Normalize(whole) : new Point2(1, 0);
    }

    /// <summary>
    /// Номерки: центр — середина самого длинного непрерывного куска трассы участка (С6), сдвиг по нормали «вверх»;
    /// место ищется по кругам вокруг так, чтобы не задеть другие номерки, линии и знаки (С3).
    /// </summary>
    private static List<Badge> Badges(SchematicModel m, List<Polyline> lines)
    {
        var mainLines = lines.Where(l => !l.IsBranch).ToList();
        var placed = new List<Badge>();
        var index = 0;
        foreach (var section in mainLines.Select(l => l.Node.Section).Where(s => s > 0).Distinct().OrderBy(s => s))
        {
            // непрерывные куски: подряд идущие узлы главной ветви одного участка
            var runs = new List<List<Polyline>>();
            List<Polyline>? run = null;
            foreach (var l in mainLines)
            {
                if (l.Node.Section == section)
                {
                    run ??= [];
                    run.Add(l);
                }
                else if (run is not null)
                {
                    runs.Add(run);
                    run = null;
                }
            }
            if (run is not null)
                runs.Add(run);
            var best = runs.OrderByDescending(r => PolyLength(Concat(r))).First();
            var pts = Concat(best);
            var center = PointAt(pts, PolyLength(pts) / 2);
            var tangent = new Point2(best.Average(l => l.Tangent.X), best.Average(l => l.Tangent.Y));
            if (Length(tangent) < 1e-9)
                tangent = new Point2(1, 0);
            tangent = Normalize(tangent);
            var normal = new Point2(-tangent.Y, tangent.X);
            if (normal.Y > 0)
                normal = new Point2(-normal.X, -normal.Y);

            var text = section.ToString(CultureInfo.InvariantCulture);
            var diameter = text.Length <= 2 ? BadgeSize : Math.Max(BadgeSize, text.Length * 8 + 10);
            var r = diameter / 2;
            var initial = new Point2(center.X + normal.X * 26, center.Y + normal.Y * 26);
            var position = Free(initial, r, lines, placed) ? initial : Search(initial, r, lines, placed, index);

            var nodes = best.Concat(runs.Where(x => x != best).SelectMany(x => x)).Select(l => l.Node).ToList();
            placed.Add(new Badge(section, position, diameter, text, SectionHover(section, nodes)));
            index++;
        }
        return placed;
    }

    private static Point2 Search(Point2 pivot, double r, List<Polyline> lines, List<Badge> placed, int index)
    {
        Point2? found = null;
        var cost = double.MaxValue;
        foreach (var radius in Radii)
        {
            foreach (var angle in Angles)
            {
                var a = angle * Math.PI / 180;
                var c = new Point2(pivot.X + Math.Cos(a) * radius, Math.Max(56 + r, pivot.Y + Math.Sin(a) * radius));
                if (!Free(c, r, lines, placed))
                    continue;
                var value = radius + Math.Abs(angle) * 0.05;
                if (value < cost)
                {
                    cost = value;
                    found = c;
                }
            }
            if (found is not null)
                return found.Value;
        }
        return new Point2(pivot.X + 24 + index % 5 * 12, Math.Max(56 + r, pivot.Y + 20 + index % 7 * 14));
    }

    private static bool Free(Point2 c, double r, List<Polyline> lines, List<Badge> placed)
    {
        const double gap = 3;
        if (placed.Any(b => Distance(b.Center, c) < r + b.Diameter / 2 + gap))
            return false;
        foreach (var l in lines)
        {
            for (var i = 1; i < l.Points.Count; i++)
                if (DistanceToSegment(c, l.Points[i - 1], l.Points[i]) < r + gap)
                    return false;
            if (l.Node.Symbol != SymbolKind.None && Distance(c, l.SymbolCenter) < r + SymbolRadius + gap)
                return false;
        }
        return true;
    }

    /// <summary>Подсказка номерка: самый длинный воздуховод участка, ΔP — сумма участка.</summary>
    private static HoverInfo SectionHover(int section, List<SchematicNode> nodes)
    {
        var sum = nodes.Sum(n => n.LossPa);
        var ducts = nodes.Where(n => n.Symbol == SymbolKind.None).ToList();
        var representative = (ducts.Count > 0 ? ducts : nodes).OrderByDescending(n => PolyLength3(n.Path)).First();
        return new HoverInfo($"Участок {section}", representative.Hover.Size, representative.Hover.Flow, representative.Hover.Velocity, ReportText.Pa(sum));
    }

    /// <summary>Профиль по ходу трассы: участки в порядке появления (С7); без участков — по элементам.</summary>
    private static List<ProfilePoint> Profile(SchematicModel m)
    {
        var points = new List<ProfilePoint>();
        if (!m.Main.Any(n => n.Section > 0))
        {
            var cum = 0.0;
            points.Add(new ProfilePoint(0, 0, "старт", true));
            foreach (var n in m.Main)
            {
                cum += n.LossPa;
                points.Add(new ProfilePoint(0, cum, "", false));
            }
            return points;
        }
        var running = 0.0;
        foreach (var section in m.Main.Where(n => n.Section > 0).Select(n => n.Section).Distinct())
        {
            points.Add(new ProfilePoint(section, running, section.ToString(CultureInfo.InvariantCulture), true));
            running += m.Main.Where(n => n.Section == section).Sum(n => n.LossPa);
        }
        points.Add(new ProfilePoint(0, m.TotalPa, "конец", true));
        return points;
    }

    private static List<Point2> Concat(List<Polyline> run)
    {
        var pts = new List<Point2>();
        foreach (var l in run)
            foreach (var p in l.Points)
                if (pts.Count == 0 || Distance(pts[^1], p) > 1e-9)
                    pts.Add(p);
        return pts;
    }

    public static double Distance(Point2 a, Point2 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    public static double DistanceToSegment(Point2 p, Point2 a, Point2 b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len2 = dx * dx + dy * dy;
        var t = len2 <= 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2));
        return Distance(p, new Point2(a.X + dx * t, a.Y + dy * t));
    }

    public static double PolyLength(IReadOnlyList<Point2> pts)
    {
        var sum = 0.0;
        for (var i = 1; i < pts.Count; i++)
            sum += Distance(pts[i], pts[i - 1]);
        return sum;
    }

    public static Point2 PointAt(IReadOnlyList<Point2> pts, double distance)
    {
        for (var i = 1; i < pts.Count; i++)
        {
            var seg = Distance(pts[i], pts[i - 1]);
            if (distance <= seg && seg > 1e-12)
                return new Point2(pts[i - 1].X + (pts[i].X - pts[i - 1].X) * distance / seg, pts[i - 1].Y + (pts[i].Y - pts[i - 1].Y) * distance / seg);
            distance -= seg;
        }
        return pts[^1];
    }

    private static double PolyLength3(IReadOnlyList<Point3> pts)
    {
        var sum = 0.0;
        for (var i = 1; i < pts.Count; i++)
            sum += pts[i].DistanceTo(pts[i - 1]);
        return sum;
    }

    private static double Length(Point2 v) => Math.Sqrt(v.X * v.X + v.Y * v.Y);

    private static Point2 Normalize(Point2 v)
    {
        var len = Length(v);
        return len < 1e-12 ? new Point2(1, 0) : new Point2(v.X / len, v.Y / len);
    }
}
