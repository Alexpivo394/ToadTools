using Autodesk.Revit.DB.Mechanical;
using Aerodynamics.Core;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Results;

namespace Aerodynamics.Revit;

/// <summary>
/// Модель Revit для расчёта: список систем, сбор элементов системы (члены по ключу + обход соединений в пределах ключей
/// топологии + оборудование по совпадению коннекторов и вентиляторы по близости) и сеть вокруг точек ручного участка (К19).
/// Вызывается в контексте Revit API.
/// </summary>
public sealed class AeroRevitModel(Document doc) : IAeroModel
{
    private const double EquipmentGapFeet = 0.0032808;
    private const double FanGapFeet = 0.4921;

    public IReadOnlyList<SystemInfo> ListSystems(SystemListMode mode)
    {
        var groups = new Dictionary<string, Counts>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in VentilationElements())
        {
            var key = SystemNames.Key(e, mode);
            if (key.Length == 0 || key.Contains(','))
                continue;
            if (!groups.TryGetValue(key, out var g))
                groups[key] = g = new Counts(key);
            switch (ElementReader.KindOf(e))
            {
                case AirElementKind.Duct or AirElementKind.FlexDuct:
                    g.Ducts++;
                    if (ParameterValues.Read(e.get_Parameter(BuiltInParameter.RBS_VELOCITY), Quantity.Velocity) is not > 0)
                        g.NoVelocity++;
                    break;
                case AirElementKind.Fitting:
                    g.Fittings++;
                    break;
                case AirElementKind.Accessory:
                    g.Accessories++;
                    break;
                case AirElementKind.Terminal:
                    g.Terminals++;
                    break;
                case AirElementKind.Equipment:
                    g.Equipment++;
                    break;
            }
        }
        return groups.Values
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new SystemInfo(g.Name,
                $"Воздуховоды: {g.Ducts}; фасонные: {g.Fittings}; арматура: {g.Accessories}; воздухораспределители: {g.Terminals}; оборудование: {g.Equipment}; без скорости: {g.NoVelocity}",
                g.Ducts + g.Fittings + g.Accessories + g.Terminals + g.Equipment))
            .ToList();
    }

    public IReadOnlyList<string> PressureParameterNames()
    {
        var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase) { LossSources.DefaultPressureParameter };
        var typesSeen = new HashSet<long>();
        foreach (var e in VentilationElements())
        {
            if (ElementReader.KindOf(e) is not (AirElementKind.Accessory or AirElementKind.Terminal or AirElementKind.Equipment))
                continue;
            AddDoubleNames(e, names);
            var typeId = e.GetTypeId();
            if (typeId != ElementId.InvalidElementId && typesSeen.Add(ParameterValues.IdValue(typeId)) && doc.GetElement(typeId) is { } type)
                AddDoubleNames(type, names);
        }
        var list = names.Where(n => n != LossSources.DefaultPressureParameter).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        list.Insert(0, LossSources.DefaultPressureParameter);
        return list;
    }

    public IReadOnlyList<AirElement> ReadSystem(string name, SystemListMode mode, string pressureParameter, Action<string, int, int>? progress)
    {
        var all = VentilationElements();
        var seeds = all.Where(e => string.Equals(SystemNames.Key(e, mode), name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var system in new FilteredElementCollector(doc).OfClass(typeof(MechanicalSystem)).Cast<MechanicalSystem>())
        {
            if (!Matches(system, name, mode))
                continue;
            try
            {
                foreach (Element member in system.DuctNetwork)
                    if (ElementReader.KindOf(member) is not null)
                        seeds.Add(member);
                if (system.BaseEquipment is { } baseEquipment)
                    seeds.Add(baseEquipment);
            }
            catch (Exception)
            {
                // система без сети
            }
        }
        return Collect(seeds, all, pressureParameter, progress, "Сбор элементов системы:");
    }

    public IReadOnlyList<AirElement> ReadAround(IReadOnlyCollection<long> seeds, string pressureParameter, Action<string, int, int>? progress)
    {
        var start = seeds.Select(id => doc.GetElement(ElementReader.ToId(id))).Where(e => e is not null && ElementReader.KindOf(e) is not null).ToList();
        return Collect(start!, VentilationElements(), pressureParameter, progress, "Сбор элементов участка:");
    }

    public double DuctSettingsDensity()
    {
        try
        {
            return ParameterValues.Convert(DuctSettings.GetDuctSettings(doc).AirDensity, Quantity.Density);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private List<Element> VentilationElements() =>
        new FilteredElementCollector(doc)
            .WhereElementIsNotElementType()
            .WherePasses(new ElementMulticategoryFilter(ElementReader.Categories.ToList()))
            .ToElements()
            .ToList();

    private static bool Matches(MechanicalSystem system, string name, SystemListMode mode)
    {
        var target = name.Trim();
        bool Eq(string s) => string.Equals(s.Trim(), target, StringComparison.OrdinalIgnoreCase);
        if (Eq(system.Name ?? ""))
            return true;
        return mode == SystemListMode.BySystemName
            ? Eq(ParameterValues.Text(system.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)))
            : Eq(ParameterValues.Text(system.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM)))
              || Eq(ParameterValues.Text(system.get_Parameter(BuiltInParameter.RBS_SYSTEM_CLASSIFICATION_PARAM)));
    }

    /// <summary>
    /// Члены + обход прямых соединений: оборудование добавляется всегда; от оборудования — только соседи с общим ключом топологии
    /// (обход не уходит через установку в чужую систему); решётки и арматура — всегда; прочие — при общем ключе.
    /// Затем оборудование по совпадению коннекторов (≤ 1 мм) и вентиляторы по близости (≤ 150 мм), с повторным обходом.
    /// </summary>
    private List<AirElement> Collect(List<Element> seeds, List<Element> all, string pressureParameter, Action<string, int, int>? progress, string stage)
    {
        var included = new Dictionary<long, Element>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Include(Element e)
        {
            if (!included.TryAdd(ParameterValues.IdValue(e.Id), e))
                return;
            if (ElementReader.KindOf(e) != AirElementKind.Equipment)
                keys.UnionWith(SystemNames.TopologyKeys(e));
        }
        foreach (var e in seeds)
            Include(e);
        if (included.Count == 0)
            return [];

        var byId = all.ToDictionary(e => ParameterValues.IdValue(e.Id));
        Walk(included, keys, byId, Include);
        for (var pass = 0; pass < 3; pass++)
        {
            var added = AddByProximity(included, all, Include, keys, fansOnly: false);
            added |= AddByProximity(included, all, Include, keys, fansOnly: true);
            if (!added)
                break;
            Walk(included, keys, byId, Include);
        }

        var reader = new ElementReader(doc, pressureParameter);
        var result = new List<AirElement>();
        var list = included.Values.OrderBy(e => ParameterValues.IdValue(e.Id)).ToList();
        for (var i = 0; i < list.Count; i++)
        {
            if (i == 0 || (i + 1) % 25 == 0 || i == list.Count - 1)
                progress?.Invoke(stage, i + 1, list.Count);
            if (reader.Read(list[i]) is { } snapshot)
                result.Add(snapshot);
        }
        return result;
    }

    private static void Walk(Dictionary<long, Element> included, HashSet<string> keys, Dictionary<long, Element> byId, Action<Element> include)
    {
        var queue = new Queue<Element>(included.Values);
        var processed = new HashSet<long>();
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!processed.Add(ParameterValues.IdValue(current.Id)))
                continue;
            var currentIsEquipment = ElementReader.KindOf(current) == AirElementKind.Equipment;
            foreach (var c in ElementReader.AllConnectors(current))
            foreach (var id in ElementReader.Owners(current, c))
            {
                if (included.ContainsKey(id) || !byId.TryGetValue(id, out var neighbor))
                    continue;
                if (!DirectNeighborAllowed(neighbor, currentIsEquipment, keys))
                    continue;
                include(neighbor);
                queue.Enqueue(neighbor);
            }
        }
    }

    private static bool DirectNeighborAllowed(Element neighbor, bool currentIsEquipment, HashSet<string> keys)
    {
        var kind = ElementReader.KindOf(neighbor);
        if (kind is null)
            return false;
        if (kind == AirElementKind.Equipment)
            return true;
        var shares = SystemNames.TopologyKeys(neighbor).Overlaps(keys);
        if (currentIsEquipment)
            return keys.Count > 0 && shares;
        return kind is AirElementKind.Terminal or AirElementKind.Accessory || keys.Count == 0 || shares;
    }

    private static bool AddByProximity(Dictionary<long, Element> included, List<Element> all, Action<Element> include, HashSet<string> keys, bool fansOnly)
    {
        var points = included.Values.SelectMany(e => ElementReader.AirConnectors(e).Select(c => c.Origin)).ToList();
        var added = false;
        foreach (var e in all)
        {
            if (included.ContainsKey(ParameterValues.IdValue(e.Id)))
                continue;
            var kind = ElementReader.KindOf(e);
            double gap;
            if (fansOnly)
            {
                var name = $"{e.Name} {(e as FamilyInstance)?.Symbol?.FamilyName}".ToLowerInvariant();
                if (!(name.Contains("вентилятор") || name.Contains("fan")) || name.Contains("фанкойл") || name.Contains("fan coil"))
                    continue;
                if (kind != AirElementKind.Equipment && keys.Count > 0 && !SystemNames.TopologyKeys(e).Overlaps(keys))
                    continue;
                gap = FanGapFeet;
            }
            else
            {
                if (kind != AirElementKind.Equipment)
                    continue;
                gap = EquipmentGapFeet;
            }
            var own = ElementReader.AirConnectors(e).Select(c => c.Origin).ToList();
            if (!own.Any(o => points.Any(p => p.DistanceTo(o) <= gap)))
                continue;
            include(e);
            points.AddRange(own);
            added = true;
        }
        return added;
    }

    private sealed class Counts(string name)
    {
        public string Name { get; } = name;
        public int Ducts, Fittings, Accessories, Terminals, Equipment, NoVelocity;
    }

    private static void AddDoubleNames(Element e, HashSet<string> names)
    {
        foreach (Parameter p in e.Parameters)
            if (p.StorageType == StorageType.Double && p.Definition?.Name is { Length: > 0 } name)
                names.Add(name);
    }
}
