using Aerodynamics.Core.Physics;

namespace Aerodynamics.Core.Results;

/// <summary>Результат расчёта системы или ручного участка.</summary>
public sealed record SystemResult(
    string SystemName,
    AirProperties Air,
    IReadOnlyList<GroupResult> Groups,
    IReadOnlyList<MissingDataItem> Missing,
    IReadOnlyList<ElementLoss> AllElements);
