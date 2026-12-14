using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Physics;
using Aerodynamics.Core.Results;
using Aerodynamics.Core.Storage;

namespace Aerodynamics.Core;

/// <summary>
/// Расчёт, который окно отчёта повторяет после каждой правки: сеть, ручной ввод и параметры расчёта.
/// Ручной ввод участков, сохранённый под другим делением воздуховода, попадает в «Недостающие данные».
/// </summary>
public sealed class AeroSession(
    AirNetwork network,
    InputSet inputs,
    AirProperties air,
    string fittingMethod,
    string pressureParameter,
    string systemName,
    bool flagOtherSystems,
    (long Start, long End)? manual,
    IReadOnlyList<MissingDataItem>? extraMissing = null)
{
    public AirNetwork Network => network;

    public InputSet Inputs => inputs;

    public AirProperties Air => air;

    public string SystemName => systemName;

    public string PressureParameter => pressureParameter;

    public bool IsManual => manual is not null;

    /// <summary>«A -> B» для сводки ручного участка.</summary>
    public string? ManualRange => manual is { } m ? $"{m.Start} -> {m.End}" : null;

    public SystemResult Calculate(Action<string, int, int>? progress = null)
    {
        var dropped = new List<MissingDataItem>();
        ManualInput? Resolve(AirElement e, FlowMode? mode) => inputs.Resolve(e, mode, dropped);
        var calculator = new SystemCalculator(air, fittingMethod, Resolve, pressureParameter);
        var result = manual is { } m
            ? calculator.CalculateManualPath(systemName, network, m.Start, m.End)
            : calculator.Calculate(systemName, network, progress, flagOtherSystems);
        if (dropped.Count == 0 && extraMissing is not { Count: > 0 })
            return result;
        var missing = result.Missing.Concat(dropped).Concat(extraMissing ?? []).OrderBy(i => i.Kind).ThenBy(i => i.ElementId).ToList();
        return result with { Missing = missing };
    }
}
