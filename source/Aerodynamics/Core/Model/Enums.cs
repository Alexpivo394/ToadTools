namespace Aerodynamics.Core.Model;

/// <summary>Категория элемента сети воздуховодов.</summary>
public enum AirElementKind
{
    Duct,
    FlexDuct,
    Fitting,
    Accessory,
    Terminal,
    Equipment
}

/// <summary>Вид фасонной части.</summary>
public enum FittingKind
{
    None,
    Elbow,
    Transition,
    Tee,
    Tap,
    Cross,
    Cap,
    Union,
    Other
}

/// <summary>Форма поперечного сечения.</summary>
public enum SectionShape
{
    Unknown,
    Round,
    Rectangular,
    Oval
}
