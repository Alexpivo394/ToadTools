using Autodesk.Revit.DB.Mechanical;
using Aerodynamics.Core;
using Aerodynamics.Core.Network;

namespace Aerodynamics.Revit;

/// <summary>Имя, тип и классификация системы элемента; ключ разбиения на системы (01 §2.3, К2).</summary>
internal static class SystemNames
{
    /// <summary>Имя системы: RBS_SYSTEM_NAME_PARAM, сокращение — только если имя пусто (К2).</summary>
    public static string Name(Element e)
    {
        var name = ParameterValues.Text(e.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM));
        return name.Length > 0 ? name : ParameterValues.Text(e.get_Parameter(BuiltInParameter.RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM));
    }

    /// <summary>Тип системы: отображаемый тип воздуховодной системы, иначе классификация, иначе сокращение.</summary>
    public static string TypeName(Element e)
    {
        var type = ParameterValues.Text(e.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM));
        if (type.Length > 0)
            return type;
        var classification = ParameterValues.Text(e.get_Parameter(BuiltInParameter.RBS_SYSTEM_CLASSIFICATION_PARAM));
        return classification.Length > 0 ? classification : ParameterValues.Text(e.get_Parameter(BuiltInParameter.RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM));
    }

    /// <summary>Классификация: параметр элемента, иначе тип механической системы коннектора («SupplyAir» и т. п.).</summary>
    public static string Classification(Element e)
    {
        var text = ParameterValues.Text(e.get_Parameter(BuiltInParameter.RBS_SYSTEM_CLASSIFICATION_PARAM));
        if (text.Length > 0)
            return text;
        foreach (var c in ElementReader.AllConnectors(e))
        {
            try
            {
                if (c.MEPSystem is MechanicalSystem ms)
                    return ms.SystemType.ToString();
            }
            catch (Exception)
            {
                // коннектор без системы
            }
        }
        return "";
    }

    /// <summary>Ключ разбиения в списке систем; пусто или составной (с запятой) — элемент не попадает в список.</summary>
    public static string Key(Element e, SystemListMode mode)
    {
        if (mode == SystemListMode.BySystemName)
        {
            var name = ParameterValues.Text(e.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM));
            if (name.Length > 0 && !name.Contains(','))
                return name;
            foreach (var system in Systems(e))
            {
                var s = ParameterValues.Text(system.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM));
                if (s.Length == 0)
                    s = system.Name ?? "";
                if (s.Length > 0 && !s.Contains(','))
                    return s;
            }
            return "";
        }

        var type = TypeName(e);
        if (type.Length == 0)
            type = SystemCalculator.NoTypeName;
        if (!type.Contains(','))
            return type;
        foreach (var system in Systems(e))
        {
            var s = ParameterValues.Text(system.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM));
            if (s.Length == 0)
                s = ParameterValues.Text(system.get_Parameter(BuiltInParameter.RBS_SYSTEM_CLASSIFICATION_PARAM));
            if (s.Length == 0)
                s = system.Name ?? "";
            if (s.Length > 0 && !s.Contains(','))
                return s;
        }
        return type;
    }

    /// <summary>Ключи топологии: части типа, имя системы, id MEP-систем коннекторов (01 §3.3.12).</summary>
    public static HashSet<string> TopologyKeys(Element e)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var type = SystemCalculator.NormalizeType(TypeName(e));
        foreach (var part in type.Split(',').Select(p => p.Trim()))
            if (part.Length > 0 && part != SystemCalculator.NoTypeName)
                keys.Add(part);
        var name = Name(e);
        if (name.Length > 0)
            keys.Add(name);
        foreach (var system in Systems(e))
        {
            keys.Add($"MepSystemId:{ParameterValues.IdValue(system.Id)}");
            if (!string.IsNullOrWhiteSpace(system.Name))
                keys.Add(system.Name);
        }
        return keys;
    }

    public static IEnumerable<MEPSystem> Systems(Element e)
    {
        var seen = new HashSet<long>();
        foreach (var c in ElementReader.AllConnectors(e))
        {
            MEPSystem? system = null;
            try
            {
                system = c.MEPSystem;
            }
            catch (Exception)
            {
                // коннектор без системы
            }
            if (system is not null && seen.Add(ParameterValues.IdValue(system.Id)))
                yield return system;
        }
    }
}
