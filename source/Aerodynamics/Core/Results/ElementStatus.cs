namespace Aerodynamics.Core.Results;

/// <summary>Статус элемента в таблице отчёта.</summary>
public enum ElementStatus
{
    NoLoss,
    DarcyWeisbach,
    RevitParameter,
    Filled,
    RequiresInput
}

public static class ElementStatusText
{
    public static string Text(this ElementStatus status) => status switch
    {
        ElementStatus.NoLoss => "Нет потерь давления",
        ElementStatus.DarcyWeisbach => "Дарси-Вейсбах",
        ElementStatus.RevitParameter => "RBS_PRESSURE_DROP",
        ElementStatus.Filled => "Заполнено",
        _ => "Требует КМС/Па"
    };
}
