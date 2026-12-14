using Aerodynamics.Core.Model;

namespace Aerodynamics.Core.Fittings;

/// <summary>Откуда взяты роли коннекторов тройника.</summary>
public enum TeeRoleSource
{
    Geometry,
    FlowFallback
}

/// <summary>Роли коннекторов тройника на конкретном пути (индексы коннекторов).</summary>
/// <param name="TrunkIndex">Ствол: через него идёт весь расход.</param>
/// <param name="PassIndex">Проход: второй коннектор магистрали.</param>
/// <param name="BranchIndex">Ответвление; в режиме «Ответвление» — коннектор пути, не являющийся стволом.</param>
/// <param name="Mode">«Проход» или «Ответвление».</param>
/// <param name="Source">Роли по геометрии или, если её не хватило, по расходу.</param>
/// <param name="Reversed">Ствол — боковой коннектор (тройник подключён «наоборот»).</param>
/// <param name="IsSupply">Приточная система.</param>
public sealed record TeeRoles(int TrunkIndex, int PassIndex, int BranchIndex, FlowMode Mode, TeeRoleSource Source, bool Reversed, bool IsSupply);

/// <summary>
/// Роли коннекторов тройника по геометрии: магистраль — пара с наибольшим углом между направлениями (не меньше 150°),
/// третий коннектор — ответвление; ствол — вход пути в приточной системе и выход в вытяжной.
/// </summary>
public static class TeeRoleResolver
{
    public const double RunAngleThreshold = 150;
    private const double PassCosine = -0.65;

    public static TeeRoles Resolve(AirElement tee, int pathInConnector, int pathOutConnector, bool isSupply, IReadOnlyDictionary<int, double> connectorFlows)
    {
        var connectors = tee.Connectors;
        var run = FindRun(connectors);
        var inPath = pathInConnector >= 0 && pathOutConnector >= 0 && pathInConnector != pathOutConnector;
        if (run is null || !inPath || !Has(connectors, pathInConnector) || !Has(connectors, pathOutConnector))
            return ByFlow(tee, pathInConnector, pathOutConnector, isSupply, connectorFlows);

        var (a, b) = run.Value;
        var side = connectors
            .Where(c => c.Index != a && c.Index != b)
            .OrderByDescending(c => c.Section.Area)
            .ThenBy(c => c.Index)
            .First().Index;

        bool OnRun(int i) => i == a || i == b;
        var mode = OnRun(pathInConnector) && OnRun(pathOutConnector) ? FlowMode.Pass : FlowMode.Branch;
        var trunk = isSupply ? pathInConnector : pathOutConnector;
        var other = isSupply ? pathOutConnector : pathInConnector;

        if (mode == FlowMode.Pass)
            return new TeeRoles(trunk, other, side, mode, TeeRoleSource.Geometry, false, isSupply);
        if (trunk == side)
        {
            var rest = OtherIndex(connectors, trunk, other);
            return new TeeRoles(trunk, rest, other, mode, TeeRoleSource.Geometry, true, isSupply);
        }
        var pass = trunk == a ? b : a;
        return new TeeRoles(trunk, pass, side, mode, TeeRoleSource.Geometry, false, isSupply);
    }

    /// <summary>Пара коннекторов с наибольшим углом; null, если коннекторов меньше трёх или угол меньше порога.</summary>
    private static (int A, int B)? FindRun(IReadOnlyList<AirConnector> connectors)
    {
        if (connectors.Count < 3)
            return null;
        (int, int)? best = null;
        var bestAngle = -1.0;
        for (var i = 0; i < connectors.Count; i++)
        for (var j = i + 1; j < connectors.Count; j++)
        {
            var di = connectors[i].Direction;
            var dj = connectors[j].Direction;
            if (di.Length <= 0 || dj.Length <= 0)
                return null;
            var angle = di.AngleTo(dj);
            if (angle > bestAngle + 1e-6)
            {
                bestAngle = angle;
                best = (connectors[i].Index, connectors[j].Index);
            }
        }
        return bestAngle >= RunAngleThreshold - 1e-6 ? best : null;
    }

    /// <summary>
    /// Роли по расходу, как у MEKO: ствол — коннектор с наибольшим расходом, v₂ — второй по расходу;
    /// режим по углу между коннекторами пути (cos ≤ −0,65 — проход).
    /// </summary>
    private static TeeRoles ByFlow(AirElement tee, int pathIn, int pathOut, bool isSupply, IReadOnlyDictionary<int, double> flows)
    {
        var ordered = tee.Connectors
            .Select(c => c.Index)
            .OrderByDescending(i => flows.TryGetValue(i, out var q) ? q : 0)
            .ThenBy(i => i)
            .ToList();
        while (ordered.Count < 3)
            ordered.Add(-1);

        var mode = FlowMode.Branch;
        var cIn = tee.Connectors.FirstOrDefault(c => c.Index == pathIn);
        var cOut = tee.Connectors.FirstOrDefault(c => c.Index == pathOut);
        if (cIn is not null && cOut is not null && cIn.Direction.Length > 0 && cOut.Direction.Length > 0)
        {
            var cos = cIn.Direction.Dot(cOut.Direction) / (cIn.Direction.Length * cOut.Direction.Length);
            if (cos <= PassCosine)
                mode = FlowMode.Pass;
        }

        return mode == FlowMode.Pass
            ? new TeeRoles(ordered[0], ordered[1], ordered[2], mode, TeeRoleSource.FlowFallback, false, isSupply)
            : new TeeRoles(ordered[0], ordered[2], ordered[1], mode, TeeRoleSource.FlowFallback, false, isSupply);
    }

    private static bool Has(IReadOnlyList<AirConnector> connectors, int index) => connectors.Any(c => c.Index == index);

    private static int OtherIndex(IReadOnlyList<AirConnector> connectors, int x, int y) =>
        connectors.Select(c => c.Index).First(i => i != x && i != y);
}
