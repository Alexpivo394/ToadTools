namespace Aerodynamics.Core.Results;

/// <summary>Ручной ввод элемента: КМС, потери в Па и выбранный источник.</summary>
public sealed record ManualInput(double? Zeta, double? PressureLossPa, string? Source)
{
    public bool IsEmpty => Zeta is null && !HasPressure && string.IsNullOrEmpty(Source);

    public bool HasPressure => PressureLossPa is > 1e-6;
}
