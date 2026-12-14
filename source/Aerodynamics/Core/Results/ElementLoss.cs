namespace Aerodynamics.Core.Results;

/// <summary>Потери давления элемента на конкретном пути.</summary>
/// <param name="ElementId">Id элемента снимка (у участка воздуховода — свой отрицательный id).</param>
/// <param name="FlowM3S">Отображаемый расход, м³/с.</param>
/// <param name="VelocityMS">Отображаемая скорость, м/с.</param>
/// <param name="DynamicPressurePa">Pд = ρv²/2, Па.</param>
/// <param name="ReferenceDynamicPressurePa">Опорное Pд, на которое умножается КМС, Па.</param>
/// <param name="Zeta">КМС (ручной или автоматический, после округления); null, если его нет.</param>
/// <param name="ZetaIsAutomatic">КМС посчитан методикой или выведен из Revit.</param>
/// <param name="LinearPa">Линейные потери, Па (только воздуховоды).</param>
/// <param name="LocalPa">Местные потери, Па (у воздуховода 0).</param>
/// <param name="TotalPa">Полные потери, Па.</param>
/// <param name="FrictionFactor">Коэффициент трения λ (информационно).</param>
/// <param name="Source">Выбранный источник.</param>
/// <param name="SourceText">Текст колонки «Источник».</param>
/// <param name="MethodLabel">Метка методики КМС («Отвод круглый 90», «из Revit»…).</param>
/// <param name="Status">Статус.</param>
/// <param name="RequiresInput">Не воздуховод без КМС, ручного Па и параметра потерь.</param>
public sealed record ElementLoss(
    long ElementId,
    double FlowM3S,
    double VelocityMS,
    double DynamicPressurePa,
    double ReferenceDynamicPressurePa,
    double? Zeta,
    bool ZetaIsAutomatic,
    double LinearPa,
    double LocalPa,
    double TotalPa,
    double FrictionFactor,
    string Source,
    string SourceText,
    string? MethodLabel,
    ElementStatus Status,
    bool RequiresInput);
