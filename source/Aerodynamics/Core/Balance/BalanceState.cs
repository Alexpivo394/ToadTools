namespace Aerodynamics.Core.Balance;

/// <summary>
/// Отображаемое состояние при прогрессе p ∈ [0, 1] между «все дроссели открыты» и итогом (05 §11.8).
/// Итог балансировки не меняется (Б1).
/// </summary>
public sealed class BalanceState
{
    private readonly BalanceResult result;
    private readonly HashSet<long> towardDampers = [];

    public double Progress { get; }
    public Dictionary<long, double> LinePressure { get; } = new();
    public Dictionary<long, bool> Critical { get; } = new();
    public Dictionary<long, bool> Mismatch { get; } = new();
    public Dictionary<long, int> DamperAngles { get; } = new();
    public double CriticalPa { get; }
    public double MaxMismatch { get; }
    public int BalancedPaths { get; }
    public double MinPressure { get; }
    public double MaxPressure { get; }

    private BalanceState(BalanceResult r, double p)
    {
        result = r;
        Progress = Math.Max(0, Math.Min(1, p));
        var final = Progress >= 0.5;
        var baseCritical = r.Paths.Select(x => x.BasePa).DefaultIfEmpty(0).Max();
        double BaseMismatch(BalancePath x) => baseCritical > 1e-9 ? Math.Abs(baseCritical - x.BasePa) / baseCritical * 100 : 0;

        // элемент → пути через него (один проход по путям вместо поиска в каждом)
        var byElement = new Dictionary<long, List<BalancePath>>();
        foreach (var path in r.Paths)
            foreach (var id in path.ElementIds)
            {
                if (!byElement.TryGetValue(id, out var list))
                    byElement[id] = list = [];
                list.Add(path);
            }
        foreach (var (id, through) in byElement)
        {
            LinePressure[id] = through.Max(x => x.BasePa + (x.FinalPa - x.BasePa) * Progress);
            Critical[id] = final ? through.Any(x => x.IsCritical) : through.Any(x => Math.Abs(x.BasePa - baseCritical) <= 1e-6);
            Mismatch[id] = final ? through.Any(x => !x.IsBalanced) : through.Any(x => BaseMismatch(x) > BalanceSolver.Tolerance);
        }
        foreach (var d in r.Dampers)
        {
            DamperAngles[d.ElementId] = (int)Math.Round(d.Angle * Progress, MidpointRounding.AwayFromZero);
            foreach (var id in r.Graph.PathTo(d.ElementId))
                towardDampers.Add(id);
        }

        CriticalPa = baseCritical + (r.CriticalPa - baseCritical) * Progress;
        var baseMax = r.Paths.Select(BaseMismatch).DefaultIfEmpty(0).Max();
        MaxMismatch = baseMax + (r.MaxMismatch - baseMax) * Progress;
        BalancedPaths = final ? r.BalancedCount : r.Paths.Count(x => BaseMismatch(x) <= BalanceSolver.Tolerance);
        var positive = r.Paths.SelectMany(x => new[] { x.BasePa, x.FinalPa }).Where(v => v > 0).ToList();
        MinPressure = positive.Count == 0 ? 0 : positive.Min();
        MaxPressure = positive.Count == 0 ? 1 : Math.Max(positive.Max(), MinPressure + 1e-6);
    }

    public static BalanceState At(BalanceResult r, double progress) => new(r, progress);

    /// <summary>Доля тепловой карты для давления линии.</summary>
    public double HeatOf(long id)
    {
        if (!LinePressure.TryGetValue(id, out var p))
            return 0;
        var range = MaxPressure - MinPressure;
        return range <= 1e-6 ? 0.55 : (p - MinPressure) / range;
    }

    /// <summary>Выделен ли элемент фильтром; «Только дроссели» оставляет линии от источника к дросселям (Б19).</summary>
    public bool IsHighlighted(long id, BalanceFilter filter) => filter switch
    {
        BalanceFilter.Dampers => towardDampers.Contains(id),
        BalanceFilter.Mismatch => Mismatch.TryGetValue(id, out var m) && m,
        BalanceFilter.Critical => id == result.Graph.SourceId || (Critical.TryGetValue(id, out var c) && c),
        _ => true
    };
}
