using Aerodynamics.Core.Model;

namespace Aerodynamics.Core.Network;

/// <summary>
/// Деление воздуховодов на участки между врезками: у каждого участка свой расход — магистральный,
/// уменьшенный на расходы ответвлений. Участки получают отрицательные id по порядку, начиная с −1.
/// </summary>
public static class DuctSplitter
{
    private const double Eps = 1.0 / 3600;
    private const double MergeDistance = 0.006;
    private const double NearConnector = 0.6096;

    private enum NeighborRole
    {
        MainTap,
        BranchTap,
        End
    }

    private sealed record Neighbor(long Id, NeighborRole Role, double Param, double BranchFlow);

    public static void Split(Dictionary<long, AirElement> elements, Dictionary<long, SortedSet<long>> adjacency, NetworkDiagnostics diag)
    {
        var nextId = -1L;
        var ducts = elements.Values.Where(e => e.IsDuct && e.SourceElementId == 0).OrderBy(e => e.Id).Select(e => e.Id).ToList();
        foreach (var id in ducts)
        {
            var duct = elements[id];
            if (adjacency[id].Any(n => IsTap(elements, n) && !IsBranchOfTap(elements, adjacency, id, n)))
                SplitDuct(duct, elements, adjacency, diag, ref nextId);
        }
    }

    private static void SplitDuct(AirElement duct, Dictionary<long, AirElement> elements, Dictionary<long, SortedSet<long>> adjacency,
        NetworkDiagnostics diag, ref long nextId)
    {
        var axis = new Axis(duct.AxisPoints);
        if (axis.Length <= 1e-9)
            return;

        var neighbors = new List<Neighbor>();
        foreach (var other in adjacency[duct.Id].ToList())
        {
            if (IsTap(elements, other))
            {
                var branch = IsBranchOfTap(elements, adjacency, duct.Id, other);
                var param = TapParam(axis, duct, elements[other]);
                neighbors.Add(branch
                    ? new Neighbor(other, NeighborRole.BranchTap, param, 0)
                    : new Neighbor(other, NeighborRole.MainTap, param, BranchFlow(elements, adjacency, duct, other)));
            }
            else
            {
                neighbors.Add(new Neighbor(other, NeighborRole.End, EndParam(axis, duct, elements[other]), 0));
            }
        }

        var taps = neighbors.Where(x => x.Role == NeighborRole.MainTap).OrderBy(x => x.Param).ThenBy(x => x.Id).ToList();
        if (taps.Count == 0)
        {
            diag.Add($"TAP SPLIT skip duct {duct.Id}: only branch-side taps ({neighbors.Count(x => x.Role == NeighborRole.BranchTap)})");
            return;
        }

        // Врезки ближе 0,006 по параметру сливаются в одну точку деления с суммой расходов.
        var points = new List<(double Param, double Flow, List<long> Taps)>();
        foreach (var t in taps)
        {
            if (points.Count > 0 && t.Param - points[^1].Param < MergeDistance)
            {
                var last = points[^1];
                last.Taps.Add(t.Id);
                points[^1] = (last.Param, last.Flow + Math.Max(0, t.BranchFlow), last.Taps);
            }
            else
            {
                points.Add((t.Param, Math.Max(0, t.BranchFlow), [t.Id]));
            }
        }

        var ends = neighbors.Where(x => x.Role == NeighborRole.End).ToList();
        var branchTaps = neighbors.Where(x => x.Role == NeighborRole.BranchTap).ToList();
        var sum = points.Sum(p => p.Flow);
        var total = TotalFlow(duct, ends, sum, elements);
        var largerAtEnd = LargerFlowAtEnd(ends, branchTaps, sum, total, elements);

        var n = points.Count + 1;
        var bounds = new double[n + 1];
        bounds[0] = 0;
        for (var i = 0; i < points.Count; i++)
            bounds[i + 1] = points[i].Param;
        bounds[n] = 1;

        var flows = new double[n];
        if (largerAtEnd)
        {
            flows[n - 1] = total;
            for (var i = n - 1; i > 0; i--)
                flows[i - 1] = Math.Max(0, flows[i] - points[i - 1].Flow);
        }
        else
        {
            flows[0] = total;
            for (var i = 0; i < n - 1; i++)
                flows[i + 1] = Math.Max(0, flows[i] - points[i].Flow);
        }

        var created = new AirElement?[n];
        var count = 0;
        for (var i = 0; i < n; i++)
            if (bounds[i + 1] - bounds[i] > 1e-6)
                count++;
        if (count <= 1)
            return;

        var openParams = duct.Connectors.Where(c => c.IsOpen).Select(c => axis.Project(c.Origin)).ToList();
        var index = 0;
        for (var i = 0; i < n; i++)
        {
            var fraction = bounds[i + 1] - bounds[i];
            if (fraction <= 1e-6)
                continue;
            var q = Math.Max(0, flows[i]);
            if (q <= Eps && duct.FlowM3S > 0)
                q = duct.FlowM3S;
            var area = duct.Section.Area;
            var length = duct.LengthM * fraction;
            var ratio = total > 0 ? q / total : 1;
            double? revitDrop = duct.RevitFrictionPaPerM is > 0
                ? duct.RevitFrictionPaPerM.Value * length * ratio * ratio
                : duct.RevitPressureDropPa is > 0 && duct.LengthM > 0
                    ? duct.RevitPressureDropPa.Value * length / duct.LengthM * ratio * ratio
                    : null;
            var segmentIndex = index++;
            var low = bounds[i];
            var high = bounds[i + 1];
            var last = segmentIndex == count - 1;
            var id = nextId--;
            created[i] = duct.With(b =>
            {
                b.Id = id;
                b.SourceElementId = duct.Id;
                b.SegmentIndex = segmentIndex;
                b.SegmentCount = count;
                b.LengthM = length;
                b.FlowM3S = q;
                b.VelocityMS = area > 0 && q > 0 ? q / area : duct.VelocityMS;
                b.RevitPressureDropPa = revitDrop;
                b.Connectors = [];
                b.AxisPoints = [axis.At(low), axis.At(high)];
                b.OpenEnd = openParams.Any(p => p >= low - 1e-9 && (last ? p <= high + 1e-9 : p < high - 1e-12));
            });
        }

        var segments = created.Where(s => s is not null).Select(s => s!).ToList();
        foreach (var s in segments)
        {
            elements[s.Id] = s;
            adjacency[s.Id] = new SortedSet<long>();
        }
        foreach (var other in adjacency[duct.Id].ToList())
            adjacency[other].Remove(duct.Id);
        adjacency.Remove(duct.Id);
        elements.Remove(duct.Id);

        for (var i = 1; i < segments.Count; i++)
            NetworkBuilder.Link(adjacency, segments[i - 1].Id, segments[i].Id);

        AirElement SegmentAt(double p)
        {
            for (var i = 0; i < n; i++)
            {
                if (created[i] is null)
                    continue;
                var lastInterval = created.Skip(i + 1).All(s => s is null);
                if (p >= bounds[i] - 1e-9 && (lastInterval ? p <= bounds[i + 1] + 1e-9 : p < bounds[i + 1] - 1e-12))
                    return created[i]!;
            }
            return p <= 0.5 ? segments[0] : segments[^1];
        }

        AirElement Nearest(int i)
        {
            for (var d = 0; d < n; d++)
            {
                if (i - d >= 0 && created[i - d] is { } before)
                    return before;
                if (i + d < n && created[i + d] is { } after)
                    return after;
            }
            return segments[0];
        }

        for (var k = 0; k < points.Count; k++)
        {
            var before = Nearest(k);
            var after = Nearest(k + 1);
            foreach (var tap in points[k].Taps)
            {
                NetworkBuilder.Link(adjacency, tap, before.Id);
                NetworkBuilder.Link(adjacency, tap, after.Id);
            }
        }
        foreach (var x in ends.Concat(branchTaps))
            NetworkBuilder.Link(adjacency, x.Id, SegmentAt(x.Param).Id);

        diag.Add($"TAP SPLIT duct {duct.Id}: {segments.Count} segments, total {total * 3600:0} m3/h, larger flow at {(largerAtEnd ? "end" : "start")}, flows {string.Join("/", segments.Select(s => (s.FlowM3S * 3600).ToString("0")))}");
    }

    private static bool IsTap(Dictionary<long, AirElement> elements, long id) =>
        elements.TryGetValue(id, out var e) && e.Kind == AirElementKind.Fitting && e.FittingKind == FittingKind.Tap;

    private static int TapCount(Dictionary<long, AirElement> elements, Dictionary<long, SortedSet<long>> adjacency, long id) =>
        adjacency.TryGetValue(id, out var set) ? set.Count(n => IsTap(elements, n)) : 0;

    /// <summary>Воздуховод — ответвление врезки (а не магистраль, к стенке которой она присоединена).</summary>
    private static bool IsBranchOfTap(Dictionary<long, AirElement> elements, Dictionary<long, SortedSet<long>> adjacency, long ductId, long tapId)
    {
        if (TapCount(elements, adjacency, ductId) >= 2)
            return false;
        var duct = elements[ductId];
        var others = adjacency[tapId]
            .Where(n => n != ductId && elements[n].IsDuct && elements[n].Section.Area > 1e-12)
            .Select(n => elements[n])
            .ToList();
        var area = duct.Section.Area;
        if (others.Count == 0 || area <= 1e-12)
            return false;
        if (others.Any(o => TapCount(elements, adjacency, o.Id) >= 2))
            return true;
        var aMax = others.Max(o => o.Section.Area);
        var qMax = others.Max(o => o.FlowM3S);
        if (aMax > 1.05 * area)
            return duct.FlowM3S + Eps < 0.9 * qMax;
        if (area <= 1.05 * aMax)
            return qMax > 1.5 * duct.FlowM3S + Eps && duct.FlowM3S > Eps;
        return false;
    }

    /// <summary>
    /// Расход ответвления врезки: ближайший элемент с расходом за врезкой, в том числе через фасонные части и арматуру.
    /// </summary>
    private static double BranchFlow(Dictionary<long, AirElement> elements, Dictionary<long, SortedSet<long>> adjacency, AirElement main, long tapId)
    {
        var physical = main.DisplayElementId;
        var mainArea = main.Section.Area;
        var best = 0.0;
        var visited = new HashSet<long> { tapId };
        var queue = new Queue<long>();
        foreach (var n in adjacency[tapId])
            if (elements[n].DisplayElementId != physical && visited.Add(n))
                queue.Enqueue(n);

        while (queue.Count > 0)
        {
            var e = elements[queue.Dequeue()];
            if (e.Kind == AirElementKind.Terminal && e.FlowM3S > 0)
                return e.FlowM3S;
            if (e.IsDuct)
            {
                if (e.FlowM3S <= 0 || e.DisplayElementId == physical)
                    continue;
                var sameSize = mainArea > 1e-12 && e.Section.Area >= 0.95 * mainArea;
                if (!sameSize || (main.FlowM3S > Eps && e.FlowM3S + Eps < 0.98 * main.FlowM3S))
                    best = Math.Max(best, e.FlowM3S);
                continue;
            }
            if (e.Kind is AirElementKind.Fitting or AirElementKind.Accessory)
            {
                foreach (var n in adjacency[e.Id])
                    if (elements[n].DisplayElementId != physical && visited.Add(n))
                        queue.Enqueue(n);
            }
        }
        return best;
    }

    private static double TotalFlow(AirElement duct, List<Neighbor> ends, double sum, Dictionary<long, AirElement> elements)
    {
        var qd = duct.FlowM3S;
        var endFlows = ends.Select(x => IsCap(elements[x.Id]) ? 0 : Math.Max(0, elements[x.Id].FlowM3S)).ToList();
        var maxEnd = endFlows.Count > 0 ? endFlows.Max() : 0;
        var minEnd = endFlows.Count > 0 ? endFlows.Min() : 0;
        if (sum <= 0)
            return Math.Max(qd, maxEnd);
        double estimate;
        if (endFlows.Count == 0)
            estimate = sum;
        else if (maxEnd <= minEnd + Eps)
            estimate = Math.Max(sum, maxEnd);
        else if (minEnd >= sum - Eps && sum > Eps)
            estimate = Math.Max(sum, maxEnd);
        else
            estimate = sum + minEnd;
        return Math.Max(qd, Math.Max(maxEnd, estimate));
    }

    /// <summary>Больший расход в конце оси воздуховода (иначе — в начале).</summary>
    private static bool LargerFlowAtEnd(List<Neighbor> ends, List<Neighbor> branchTaps, double sum, double total, Dictionary<long, AirElement> elements)
    {
        if (branchTaps.Count > 0)
            return branchTaps.Average(x => x.Param) > 0.5;
        if (ends.Count == 0)
            return true;
        var cap = ends.Where(x => IsCap(elements[x.Id])).OrderBy(x => x.Param).FirstOrDefault();
        if (cap is not null)
            return cap.Param <= 0.5;

        double Flow(Neighbor x) => IsCap(elements[x.Id]) ? 0 : Math.Max(0, elements[x.Id].FlowM3S);
        var thick = ends.OrderByDescending(Flow).ThenByDescending(x => x.Param).First();
        var thickFlow = Flow(thick);
        foreach (var x in ends)
            if (Math.Abs(Flow(x) - thickFlow) <= Eps && x.Param > thick.Param)
                thick = x;
        var thin = ends.OrderBy(Flow).ThenBy(x => x.Param).First();
        var thinFlow = Flow(thin);
        foreach (var x in ends)
            if (Math.Abs(Flow(x) - thinFlow) <= Eps && x.Param < thin.Param)
                thin = x;

        if (thickFlow > thinFlow + Eps)
            return thick.Param > 0.5;
        if (thickFlow > Eps)
        {
            var sameHalf = ends.All(x => x.Param > 0.5) || ends.All(x => x.Param <= 0.5);
            if (sameHalf || thin.Id == thick.Id || Math.Abs(thickFlow - thinFlow) <= Eps)
                return thick.Param > 0.5;
        }

        var low = sum > 0 ? Math.Max(0, total - sum) : 0;
        var small = ends.OrderBy(x => Math.Abs(elements[x.Id].FlowM3S - low)).ThenBy(x => x.Param).First();
        if (elements[small.Id].Kind == AirElementKind.Equipment)
            return small.Param > 0.5;
        var far = ends.FirstOrDefault(x => Math.Abs(x.Param - small.Param) > 0.1);
        if (far is not null && elements[far.Id].Kind == AirElementKind.Equipment)
            return far.Param > 0.5;
        return small.Param <= 0.5;
    }

    private static bool IsCap(AirElement e) => e.Kind == AirElementKind.Fitting && e.FittingKind == FittingKind.Cap;

    private static double TapParam(Axis axis, AirElement duct, AirElement tap)
    {
        var nearest = NearestConnector(axis, tap);
        return nearest ?? EndParam(axis, duct, tap);
    }

    /// <summary>Положение соседа на оси: по общему коннектору, затем по ближайшему коннектору соседа, иначе середина.</summary>
    private static double EndParam(Axis axis, AirElement duct, AirElement neighbor)
    {
        var own = duct.Connectors.FirstOrDefault(c => c.ConnectedElementIds.Contains(neighbor.Id));
        if (own is not null)
            return axis.Project(own.Origin);
        var theirs = neighbor.Connectors.FirstOrDefault(c => c.ConnectedElementIds.Contains(duct.Id));
        if (theirs is not null)
            return axis.Project(theirs.Origin);
        return NearestConnector(axis, neighbor) ?? 0.5;
    }

    private static double? NearestConnector(Axis axis, AirElement e)
    {
        double? best = null;
        var bestDistance = double.MaxValue;
        foreach (var c in e.Connectors)
        {
            var param = axis.Project(c.Origin);
            var distance = axis.At(param).DistanceTo(c.Origin);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = param;
            }
        }
        return bestDistance <= NearConnector ? best : null;
    }

    /// <summary>Ось воздуховода как ломаная; параметр 0…1 — доля длины от начала.</summary>
    private sealed class Axis
    {
        private readonly IReadOnlyList<Point3> points;
        private readonly double[] cumulative;

        public Axis(IReadOnlyList<Point3> points)
        {
            this.points = points;
            cumulative = new double[Math.Max(points.Count, 1)];
            for (var i = 1; i < points.Count; i++)
                cumulative[i] = cumulative[i - 1] + points[i].DistanceTo(points[i - 1]);
            Length = points.Count >= 2 ? cumulative[^1] : 0;
        }

        public double Length { get; }

        public double Project(Point3 p)
        {
            if (Length <= 1e-9)
                return 0.5;
            var best = 0.0;
            var bestDistance = double.MaxValue;
            for (var i = 1; i < points.Count; i++)
            {
                var a = points[i - 1];
                var ab = points[i] - a;
                var len2 = ab.Dot(ab);
                var t = len2 > 0 ? Math.Max(0, Math.Min(1, (p - a).Dot(ab) / len2)) : 0;
                var q = a + ab * t;
                var d = q.DistanceTo(p);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = (cumulative[i - 1] + Math.Sqrt(len2) * t) / Length;
                }
            }
            return Math.Max(0, Math.Min(1, best));
        }

        public Point3 At(double param)
        {
            if (points.Count == 0)
                return default;
            var target = param * Length;
            for (var i = 1; i < points.Count; i++)
            {
                if (target <= cumulative[i] || i == points.Count - 1)
                {
                    var seg = cumulative[i] - cumulative[i - 1];
                    var t = seg > 0 ? Math.Max(0, Math.Min(1, (target - cumulative[i - 1]) / seg)) : 0;
                    return points[i - 1] + (points[i] - points[i - 1]) * t;
                }
            }
            return points[0];
        }
    }
}
