using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;

namespace Aerodynamics.Core.Storage;

/// <summary>
/// Ключ ручного ввода: UniqueId элемента модели (у участка — исходного воздуховода), номер участка и число участков,
/// режим для тройников и врезок (ввод для «Прохода» и «Ответвления» хранится отдельно).
/// </summary>
public readonly record struct InputKey(string UniqueId, int Segment, int SegmentCount, FlowMode? Mode)
{
    public static InputKey For(AirElement e, FlowMode? mode)
    {
        var perMode = e.Kind == AirElementKind.Fitting && e.FittingKind is FittingKind.Tee or FittingKind.Tap;
        return e.SourceElementId != 0
            ? new InputKey(e.UniqueId, e.SegmentIndex, e.SegmentCount, null)
            : new InputKey(e.UniqueId, 0, 0, perMode ? mode : null);
    }
}
