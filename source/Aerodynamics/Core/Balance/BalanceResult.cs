namespace Aerodynamics.Core.Balance;

/// <summary>Путь «источник → решётка» для подбора: базовые потери при открытых дросселях.</summary>
public sealed record BalancePathSeed(long TerminalId, string Name, long DisplayId, double FlowM3S, IReadOnlyList<long> ElementIds, double BasePa, double ReferencePd);

/// <summary>Балансировочный дроссель: Pд в его сечении и кривая (прямоугольная 9-18 / круглая 9-17).</summary>
public sealed record DamperSeed(long ElementId, long DisplayId, string TypeName, string Size, bool Rectangular, double Pd, double FlowM3S);

/// <summary>Подобранный дроссель.</summary>
public sealed record DamperResult(
    string Number, long ElementId, long DisplayId, string TypeName, string Size, string Branches, int Depth, bool Rectangular,
    double Pd, int Angle, double Zeta, double PressurePa, double AddedPa, double MaxMismatch, bool Saturated, string Status,
    IReadOnlyList<long> Affected)
{
    public string Curve => Rectangular ? "9-18" : "9-17";
}

/// <summary>Путь после подбора.</summary>
/// <param name="RequiredZeta">Недостающий КМС по опорному Pд; null — Pд не определено (Б7).</param>
public sealed record BalancePath(
    string Name, long TerminalId, long TerminalDisplayId, double FlowM3S, IReadOnlyList<long> ElementIds, double BasePa, double FinalPa,
    double ReferencePd, double Mismatch, double RequiredPa, double? RequiredZeta, bool IsCritical, bool IsBalanced, bool NoDamper,
    bool Insufficient, string Status);

/// <summary>Итог балансировки — неизменяемый (Б1): отображение «до/после» его не меняет.</summary>
public sealed record BalanceResult(
    string SystemName, BalanceGraph Graph, IReadOnlyList<DamperResult> Dampers, IReadOnlyList<BalancePath> Paths,
    IReadOnlyList<BalanceDiagnostic> Diagnostics, double CriticalPa, double MaxMismatch, bool IsBlocked, bool HasMissingInput)
{
    public const string CurveSource = "И. Е. Идельчик, 3-е изд., 1992: диагр. 9-17 (круглые ДК) и диагр. 9-18 (прямоугольные ДК); 0° — открыто, тонкий диск δ/D≈0,03";

    public int BalancedCount => Paths.Count(p => p.IsBalanced);
}
