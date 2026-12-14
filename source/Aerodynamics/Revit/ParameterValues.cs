namespace Aerodynamics.Revit;

/// <summary>Величины, в которых ядро ждёт значения параметров.</summary>
internal enum Quantity
{
    Length,
    Pressure,
    Flow,
    Velocity,
    Friction,
    Angle,
    Density
}

/// <summary>
/// Чтение параметров с переводом единиц по типу данных параметра: измеряемая величина переводится из внутренних единиц,
/// «Число» берётся как введено (Па, м³/ч, градусы).
/// </summary>
internal static class ParameterValues
{
    /// <summary>Параметр экземпляра, затем типа.</summary>
    public static Parameter? Find(Element e, string name)
    {
        var p = e.LookupParameter(name);
        if (p is not null)
            return p;
        var type = e.Document.GetElement(e.GetTypeId());
        return type?.LookupParameter(name);
    }

    public static Parameter? Find(Element e, BuiltInParameter bip) => e.get_Parameter(bip);

    /// <summary>Значение числового параметра в единицах ядра; null, если параметра нет или он пуст.</summary>
    public static double? Read(Parameter? p, Quantity q)
    {
        if (p is null || !p.HasValue || p.StorageType != StorageType.Double)
            return null;
        var raw = p.AsDouble();
        if (!IsMeasurable(p))
            return q switch
            {
                Quantity.Flow => raw / 3600,
                _ => raw
            };
        try
        {
            return Convert(raw, q);
        }
        catch (Exception)
        {
            return raw;
        }
    }

    /// <summary>Перевод из внутренних единиц Revit.</summary>
    public static double Convert(double internalValue, Quantity q)
    {
#if REVIT2021_OR_GREATER
        var unit = q switch
        {
            Quantity.Length => UnitTypeId.Meters,
            Quantity.Pressure => UnitTypeId.Pascals,
            Quantity.Flow => UnitTypeId.CubicMetersPerSecond,
            Quantity.Velocity => UnitTypeId.MetersPerSecond,
            Quantity.Friction => UnitTypeId.PascalsPerMeter,
            Quantity.Angle => UnitTypeId.Degrees,
            _ => UnitTypeId.KilogramsPerCubicMeter
        };
#else
        var unit = q switch
        {
            Quantity.Length => DisplayUnitType.DUT_METERS,
            Quantity.Pressure => DisplayUnitType.DUT_PASCALS,
            Quantity.Flow => DisplayUnitType.DUT_CUBIC_METERS_PER_SECOND,
            Quantity.Velocity => DisplayUnitType.DUT_METERS_PER_SECOND,
            Quantity.Friction => DisplayUnitType.DUT_PASCALS_PER_METER,
            Quantity.Angle => DisplayUnitType.DUT_DECIMAL_DEGREES,
            _ => DisplayUnitType.DUT_KILOGRAMS_PER_CUBIC_METER
        };
#endif
        return UnitUtils.ConvertFromInternalUnits(internalValue, unit);
    }

    public static double Meters(double feet) => Convert(feet, Quantity.Length);

    /// <summary>Текст параметра: AsString, иначе AsValueString; пустая строка, если значения нет.</summary>
    public static string Text(Parameter? p)
    {
        if (p is null || !p.HasValue)
            return "";
        var s = p.StorageType == StorageType.String ? p.AsString() : null;
        if (string.IsNullOrWhiteSpace(s))
            s = p.AsValueString();
        return s?.Trim() ?? "";
    }

    public static long IdValue(ElementId id)
    {
#if REVIT2024_OR_GREATER
        return id.Value;
#else
        return id.IntegerValue;
#endif
    }

    private static bool IsMeasurable(Parameter p)
    {
#if REVIT2022_OR_GREATER
        var spec = p.Definition.GetDataType();
        return spec is not null && !spec.Empty() && UnitUtils.IsMeasurableSpec(spec);
#else
        var type = p.Definition.ParameterType;
        return type is not (ParameterType.Number or ParameterType.Integer or ParameterType.Invalid);
#endif
    }
}
