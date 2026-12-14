namespace Aerodynamics.Core.Results;

/// <summary>Вид строки списка «Недостающие данные».</summary>
public enum MissingDataKind
{
    Terminal,
    Accessory,
    Equipment,
    Fitting,
    Duct,
    Other,
    AngleDefaulted,
    TeeRolesByFlow,
    TeeReversed,
    SegmentInputDropped,
    RevitDensityMismatch,
    TypeFilterRelaxed,
    OtherSystem,
    OpenEnd,
    NoMainChain
}

/// <summary>Строка списка «Недостающие данные»: что не так и с каким элементом.</summary>
public sealed record MissingDataItem(MissingDataKind Kind, long ElementId, string Text);
