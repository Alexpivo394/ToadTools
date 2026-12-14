namespace Aerodynamics.Core.Results;

/// <summary>Служебные метки источников потерь (точные строки окна отчёта).</summary>
public static class LossSources
{
    public const string ManualPa = "Введено Па";
    public const string ManualZeta = "Введен КМС";
    public const string Revit = "Revit";
    public const string RequiresInput = "Требуется ввод";
    public const string NoRbsPressureDrop = "Нет RBS_PRESSURE_DROP";
    public const string DarcyWeisbach = "Дарси-Вейсбах";
    public const string Flakt = "Flakt Veloduct 1997";
    public const string Vsn = "ВСН";
    public const string Idelchik = "Идельчик";
    public const string Krasnov = "Краснов";
    public const string Posokhin = "Посохин";
    public const string Parameter = "Параметр";
    public const string FromRevitLabel = "из Revit";
    public const string DefaultPressureParameter = "ADSK_Потеря давления воздуха";

    /// <summary>Устаревшие названия метода трения, которые означают Дарси–Вейсбаха.</summary>
    private static readonly string[] FrictionAliases = [DarcyWeisbach, "Шероховатость", "Альтшуль-Цаль", "Халанд", "Коулбрук"];

    public static bool IsFrictionMethod(string? source) =>
        source is not null && FrictionAliases.Any(a => string.Equals(a, source, StringComparison.OrdinalIgnoreCase));

    /// <summary>Источник — название методики КМС (выбор человека перекрывает методику расчёта).</summary>
    public static bool IsMethod(string? source) =>
        source is Flakt or Krasnov or Posokhin || IsVsn(source) || IsIdelchik(source);

    public static bool IsIdelchik(string? source) => source?.IndexOf("идельчик", StringComparison.OrdinalIgnoreCase) >= 0;

    public static bool IsVsn(string? source) => source?.IndexOf("всн", StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>Нормализованная метка метода перехода: «ВСН», «Идельчик» или «Flakt Veloduct 1997».</summary>
    public static string TransitionMethod(string? source) => IsVsn(source) ? Vsn : IsIdelchik(source) ? Idelchik : Flakt;

    /// <summary>Варианты источника для выпадающего списка (02 §7.3).</summary>
    public static IReadOnlyList<string> Choices(Model.AirElement e, bool hasManualPa, bool hasManualZeta)
    {
        var list = new List<string>();
        if (e.IsDuct)
        {
            if (e.RoughnessM > 0)
                list.Add(DarcyWeisbach);
            if (e.RevitPressureDropPa > 0)
                list.Add(Revit);
            return list;
        }
        if (e.Kind == Model.AirElementKind.Fitting)
        {
            if (hasManualPa)
                list.Add(ManualPa);
            if (hasManualZeta)
                list.Add(ManualZeta);
            switch (e.FittingKind)
            {
                case Model.FittingKind.Transition:
                    list.AddRange([Flakt, Vsn, Idelchik]);
                    break;
                case Model.FittingKind.Elbow or Model.FittingKind.Tee or Model.FittingKind.Tap:
                    list.Add(DefaultMethod(e, ""));
                    list.Add(Idelchik);
                    break;
                default:
                    list.Add(RequiresInput);
                    break;
            }
            if (e.RevitPressureDropPa > 0)
                list.Add(Revit);
            return list;
        }
        if (e.DevicePressureLossPa > 0)
            list.Add(Revit);
        return list;
    }

    /// <summary>Метка метода КМС по умолчанию для вида фасонной части (02 §7.2).</summary>
    public static string DefaultMethod(Model.AirElement e, string fittingMethod) => e.FittingKind switch
    {
        Model.FittingKind.Transition => TransitionMethod(fittingMethod),
        Model.FittingKind.Tee or Model.FittingKind.Tap => Flakt,
        Model.FittingKind.Elbow when e.Section.Shape == Model.SectionShape.Rectangular => Posokhin,
        Model.FittingKind.Elbow => Krasnov,
        _ => RequiresInput
    };
}
