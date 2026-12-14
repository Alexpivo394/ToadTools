namespace Aerodynamics.Core.Results;

/// <summary>Группа расчёта (тип системы): главная ветвь, все цепочки и итоги по главной ветви.</summary>
public sealed record GroupResult(
    string SystemTypeName,
    bool IsSupply,
    PathResult? MainChain,
    IReadOnlyList<PathResult> AllChains,
    double TotalPa,
    double LinearPa,
    double LocalPa);
