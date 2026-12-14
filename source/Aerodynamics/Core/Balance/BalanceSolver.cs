using System.Globalization;
using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Physics;
using Aerodynamics.Core.Results;

namespace Aerodynamics.Core.Balance;

/// <summary>
/// Подбор углов дросселей (05 §6–9): пути с потерями из цепочек расчёта, иерархический обход узлов разветвления
/// снизу вверх, ближайший целый угол по Идельчику, итоговая невязка с допуском 3 %. Запасные дроссели — только ниже узла (Б3).
/// </summary>
public static class BalanceSolver
{
    public const double Tolerance = 3.0;
    private const double Eps = 1e-9;
    private const double NeedEps = 1e-6;
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    /// <summary>Балансировка выбранной группы расчёта.</summary>
    public static BalanceResult Solve(AirNetwork net, GroupResult group, IReadOnlyDictionary<long, ElementLoss> losses, AirProperties air, string systemName)
    {
        Idelchik.SelfCheck();
        var members = SystemCalculator.BuildGroups(net).FirstOrDefault(g => g.TypeName == group.SystemTypeName).Members ?? net.Elements.Keys.ToList();
        var graph = BalanceGraphBuilder.Build(net, members, losses, group.MainChain);
        if (graph.IsBlocked)
            return Blocked(systemName, graph, graph.Diagnostics);

        // контекстная цепочка решётки: та, где есть решётка; лучше — с источником, затем длиннее
        PathResult? Context(long terminal) => group.AllChains
            .Where(c => c.Items.Any(i => i.Element.Id == terminal))
            .OrderByDescending(c => c.Items.Any(i => i.Element.Id == graph.SourceId))
            .ThenByDescending(c => c.Items.Count)
            .FirstOrDefault();

        double Pd(AirElement e, ElementLoss? loss)
        {
            if (loss is { ReferenceDynamicPressurePa: > Eps })
                return loss.ReferenceDynamicPressurePa;
            var v = loss?.VelocityMS > Eps ? loss.VelocityMS : e.Velocity;
            return Math.Max(0, air.Density * v * v / 2);
        }

        var damperSeeds = new Dictionary<long, DamperSeed>();
        var paths = new List<BalancePathSeed>();
        foreach (var t in graph.Terminals)
        {
            var chain = Context(t);
            var chainLoss = chain?.Items.GroupBy(i => i.Element.Id).ToDictionary(x => x.Key, x => x.First()) ?? [];
            var ids = graph.PathTo(t);
            double basePa = 0, refPd = 0, refOther = 0;
            foreach (var id in ids)
            {
                var item = chainLoss.TryGetValue(id, out var it) ? it : null;
                var e = item?.Element ?? net.Get(id);
                var loss = item?.Loss ?? (losses.TryGetValue(id, out var l) ? l : null);
                if (graph.IsDamper(id))
                {
                    var rect = IsRectangular(e);
                    var pd = Pd(e, loss);
                    if (!damperSeeds.ContainsKey(id))
                        damperSeeds[id] = new DamperSeed(id, e.DisplayElementId, string.IsNullOrWhiteSpace(e.TypeName) ? "Дроссель" : e.TypeName,
                            e.Section.SizeText, rect, pd, e.FlowM3S);
                    basePa += DamperCurve.Zeta(0, rect) * pd;
                    refPd = Math.Max(refPd, pd);
                }
                else
                {
                    basePa += Math.Max(0, loss?.TotalPa ?? 0);
                    if (e.Kind is AirElementKind.Duct or AirElementKind.FlexDuct or AirElementKind.Accessory or AirElementKind.Fitting && loss is { DynamicPressurePa: > Eps })
                        refOther = Math.Max(refOther, loss.DynamicPressurePa);
                }
            }
            var terminal = net.Get(t);
            var name = !string.IsNullOrWhiteSpace(terminal.TypeName) && !terminal.TypeName.Equals("ВРУ", StringComparison.OrdinalIgnoreCase)
                ? $"{terminal.TypeName} ({terminal.DisplayElementId})"
                : $"ВРУ {terminal.DisplayElementId}";
            paths.Add(new BalancePathSeed(t, name, terminal.DisplayElementId, terminal.FlowM3S, ids, basePa, refPd > Eps ? refPd : refOther));
        }

        var diagnostics = new List<BalanceDiagnostic>(graph.Diagnostics);
        if (paths.Count == 0)
        {
            diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Error, "Не удалось построить пути от источника до ВРУ.", []));
            return Blocked(systemName, graph, diagnostics);
        }
        if (paths.Any(p => double.IsNaN(p.BasePa) || double.IsInfinity(p.BasePa)))
        {
            diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Error, "У части путей отсутствуют определённые потери давления.", paths.Select(p => p.DisplayId).ToList()));
            return Blocked(systemName, graph, diagnostics);
        }
        var seeds = damperSeeds.Values.Where(d => graph.Downstream.ContainsKey(d.ElementId)).ToList();
        if (seeds.Any(d => d.Pd <= Eps))
        {
            diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Error, "Невозможно определить динамическое давление на части дросселей.",
                seeds.Where(d => d.Pd <= Eps).Select(d => d.DisplayId).ToList()));
            return Blocked(systemName, graph, diagnostics);
        }
        return Solve(graph, paths, seeds, systemName);
    }

    /// <summary>Подбор по готовому дереву, путям и дросселям (так же вызывают фикстуры 05 §14.2).</summary>
    internal static BalanceResult Solve(BalanceGraph graph, IReadOnlyList<BalancePathSeed> pathSeeds, IReadOnlyList<DamperSeed> damperSeeds, string systemName)
    {
        var diagnostics = new List<BalanceDiagnostic>(graph.Diagnostics);
        var paths = pathSeeds.Select(p => new PathState(p)).ToDictionary(p => p.Seed.TerminalId);
        var dampers = damperSeeds
            .Where(d => graph.Downstream.TryGetValue(d.ElementId, out var down) && down.Count > 0)
            .Select(d => new DamperState(d, graph.Depth.TryGetValue(d.ElementId, out var depth) ? depth : 0, graph.Downstream[d.ElementId]))
            .OrderBy(d => d.Depth).ThenByDescending(d => d.Seed.FlowM3S).ThenBy(d => d.Seed.ElementId)
            .ToList();
        for (var i = 0; i < dampers.Count; i++)
            dampers[i].Number = $"ДК-{i + 1}";

        void Refresh(IEnumerable<long> terminals)
        {
            foreach (var t in terminals)
                if (paths.TryGetValue(t, out var p))
                    p.Final = p.Seed.BasePa + dampers.Where(d => p.Seed.ElementIds.Contains(d.Seed.ElementId)).Sum(d => d.Added);
        }

        string Need(double pa) => pa.ToString("0.#", Ru);

        void MarkNoDamper(PathState p, double required)
        {
            p.NoDamper = true;
            var pd = p.Seed.ReferencePd;
            var zeta = pd > Eps ? (required / pd).ToString("0.##", Ru) : "не определено";
            diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Warning,
                $"На пути к ВРУ нет подходящего дросселя: требуется ещё {Need(required)} Па (КМС ≈ {zeta} по Pd дросселя/участка).", [p.Seed.DisplayId]));
        }

        var branchNodes = graph.Children
            .Where(kv => kv.Value.Count(c => graph.Downstream.TryGetValue(c, out var d) && d.Count > 0) > 1)
            .Select(kv => kv.Key)
            .OrderByDescending(id => graph.Depth[id]).ThenBy(id => id)
            .ToList();

        foreach (var node in branchNodes)
        {
            var groups = graph.Children[node]
                .Where(c => graph.Downstream.TryGetValue(c, out var d) && d.Count > 0)
                .Select(c => (Child: c, Terminals: graph.Downstream[c].ToHashSet()))
                .ToList();
            if (groups.Count < 2)
                continue;
            var target = groups.Max(g => g.Terminals.Where(paths.ContainsKey).Select(t => paths[t].Final).DefaultIfEmpty(0).Max());
            foreach (var (child, terminals) in groups)
            {
                foreach (var t in terminals.OrderBy(t => t))
                {
                    if (!paths.TryGetValue(t, out var path))
                        continue;
                    var need = target - path.Final;
                    if (need <= NeedEps)
                        continue;
                    var candidates = dampers.Where(d => d.Affected.Contains(t) && d.Affected.IsSubsetOf(terminals))
                        .OrderByDescending(d => d.Affected.Count).ThenBy(d => d.Depth).ThenBy(d => d.Seed.ElementId).ToList();
                    if (candidates.Count == 0)
                        candidates = dampers.Where(d => path.Seed.ElementIds.Contains(d.Seed.ElementId) && graph.IsBelow(d.Seed.ElementId, child))
                            .OrderByDescending(d => d.Depth).ThenBy(d => d.Seed.ElementId).ToList();
                    if (candidates.Count == 0)
                    {
                        MarkNoDamper(path, need);
                        continue;
                    }
                    var remaining = need;
                    foreach (var d in candidates)
                    {
                        if (remaining <= NeedEps)
                            break;
                        remaining -= d.Select(remaining);
                        Refresh(d.Affected);
                    }
                    if (remaining > Math.Max(0.5, target * Tolerance / 100))
                    {
                        path.Insufficient = true;
                        diagnostics.Add(new BalanceDiagnostic(DiagnosticLevel.Warning, $"Диапазона дросселей до 81° недостаточно: требуется ещё {Need(remaining)} Па.", [path.Seed.DisplayId]));
                    }
                }
            }
        }

        // итог (05 §9)
        Refresh(paths.Keys);
        var critical = paths.Values.Select(p => p.Final).DefaultIfEmpty(0).Max();
        var results = new List<BalancePath>();
        foreach (var p in paths.Values.OrderBy(p => pathSeeds.ToList().FindIndex(s => s.TerminalId == p.Seed.TerminalId)))
        {
            var onPath = dampers.Where(d => p.Seed.ElementIds.Contains(d.Seed.ElementId)).ToList();
            var refPd = p.Seed.ReferencePd;
            // флаг «нет дросселя» не снимается: дроссель выше узла разветвления для ветви не годится (Б3)
            if (onPath.Count > 0)
                refPd = Math.Max(refPd, onPath.Max(d => d.Seed.Pd));
            var mismatch = critical > Eps ? Math.Abs(critical - p.Final) / critical * 100 : 0;
            var required = Math.Max(0, critical - p.Final);
            double? requiredZeta = refPd > Eps ? required / refPd : required > NeedEps ? null : 0;
            var isCritical = Math.Abs(p.Final - critical) <= NeedEps;
            var balanced = mismatch <= Tolerance;
            var insufficient = p.Insufficient || onPath.Any(d => d.Saturated);
            var status = isCritical ? "Критический путь"
                : balanced ? "Отбалансировано"
                : p.NoDamper ? "Нет дросселя на ветви"
                : insufficient ? "Недостаточный диапазон до 81°"
                : "Не отбалансировано";
            results.Add(new BalancePath(p.Seed.Name, p.Seed.TerminalId, p.Seed.DisplayId, p.Seed.FlowM3S, p.Seed.ElementIds, p.Seed.BasePa, p.Final,
                refPd, mismatch, required, requiredZeta, isCritical, balanced, p.NoDamper, insufficient && !balanced, status));
        }

        var names = results.ToDictionary(p => p.TerminalId, p => p.Name);
        var damperResults = dampers.Select(d =>
        {
            var mine = results.Where(p => d.Affected.Contains(p.TerminalId)).ToList();
            var maxMismatch = mine.Count == 0 ? 0 : mine.Max(p => p.Mismatch);
            var status = d.Saturated ? "Недостаточный диапазон" : mine.Any(p => !p.IsBalanced) ? "Есть невязка" : d.Angle == 0 ? "Открыт" : "Отбалансирован";
            var branchNames = d.Affected.OrderBy(t => t).Where(names.ContainsKey).Select(t => names[t]).ToList();
            var branches = string.Join(", ", branchNames.Take(3)) + (branchNames.Count > 3 ? $" … и ещё {branchNames.Count - 3}" : "");
            return new DamperResult(d.Number, d.Seed.ElementId, d.Seed.DisplayId, d.Seed.TypeName, d.Seed.Size, branches, d.Depth, d.Seed.Rectangular,
                d.Seed.Pd, d.Angle, DamperCurve.Zeta(d.Angle, d.Seed.Rectangular), DamperCurve.Zeta(d.Angle, d.Seed.Rectangular) * d.Seed.Pd, d.Added,
                maxMismatch, d.Saturated, status, d.Affected.OrderBy(t => t).ToList());
        }).ToList();

        return new BalanceResult(systemName, graph, damperResults, results, diagnostics, critical,
            results.Select(p => p.Mismatch).DefaultIfEmpty(0).Max(), diagnostics.Any(x => x.Level == DiagnosticLevel.Error), graph.Missing.Count > 0);
    }

    /// <summary>Ближайшая по модулю добавка, при равенстве меньший угол; поиск от текущего угла (угол только растёт).</summary>
    public static int FindBestAngle(double pd, double required, int minAngle, bool rectangular)
    {
        var lo = Math.Max(0, Math.Min(DamperCurve.MaxAngle, minAngle));
        var req = Math.Max(0, required);
        var p = Math.Max(0, pd);
        var zero = DamperCurve.Zeta(0, rectangular);
        var best = lo;
        var bestDiff = double.MaxValue;
        for (var a = lo; a <= DamperCurve.MaxAngle; a++)
        {
            var diff = Math.Abs(Math.Max(0, (DamperCurve.Zeta(a, rectangular) - zero) * p) - req);
            if (diff + 1e-9 < bestDiff)
            {
                bestDiff = diff;
                best = a;
            }
        }
        return best;
    }

    /// <summary>Сечение дросселя: круглое → 9-17; прямоугольное, овальное или размер «a×b» → 9-18.</summary>
    public static bool IsRectangular(AirElement e) =>
        e.Section.Shape is SectionShape.Rectangular or SectionShape.Oval
        || (e.Section.Shape != SectionShape.Round && (e.Section.SizeText.IndexOfAny(['x', '×', 'х']) >= 0 || (e.Section.WidthM > 1e-6 && e.Section.HeightM > 1e-6)));

    private static BalanceResult Blocked(string systemName, BalanceGraph graph, IReadOnlyList<BalanceDiagnostic> diagnostics) =>
        new(systemName, graph, [], [], diagnostics, 0, 0, true, graph.Missing.Count > 0);

    private sealed class PathState(BalancePathSeed seed)
    {
        public BalancePathSeed Seed { get; } = seed;
        public double Final { get; set; } = seed.BasePa;
        public bool NoDamper { get; set; }
        public bool Insufficient { get; set; }
    }

    private sealed class DamperState(DamperSeed seed, int depth, HashSet<long> affected)
    {
        public DamperSeed Seed { get; } = seed;
        public int Depth { get; } = depth;
        public HashSet<long> Affected { get; } = affected;
        public string Number { get; set; } = "";
        public int Angle { get; private set; }
        public double Added { get; private set; }
        public bool Saturated { get; private set; }

        private double AddedAt(int angle) => Math.Max(0, (DamperCurve.Zeta(angle, Seed.Rectangular) - DamperCurve.Zeta(0, Seed.Rectangular)) * Seed.Pd);

        /// <summary>Прикрыть на добавку <paramref name="remaining"/>; вернуть, сколько добавлено.</summary>
        public double Select(double remaining)
        {
            var target = AddedAt(Angle) + Math.Max(0, remaining);
            var best = FindBestAngle(Seed.Pd, target, Angle, Seed.Rectangular);
            var error = Math.Abs(AddedAt(best) - target);
            var old = Added;
            Angle = best;
            Added = AddedAt(best);
            Saturated = best >= DamperCurve.MaxAngle && error > Math.Max(0.5, target * Tolerance / 100);
            return Added - old;
        }
    }
}
