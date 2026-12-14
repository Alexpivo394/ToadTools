using Autodesk.Revit.DB.Mechanical;
using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Results;

namespace Aerodynamics.Revit;

/// <summary>Элемент модели Revit → снимок <see cref="AirElement"/> (01 §3 с исправлениями К1, К2, К4–К7, К21–К23, К27, К28).</summary>
internal sealed class ElementReader(Document doc, string pressureParameter)
{
    private static readonly string[] AngleParameters = ["ADSK_Размер_УголПоворота", "Угол", "Angle"];
    private static readonly string[] RadiusParameters = ["Радиус поворота", "ADSK_Размер_Радиус", "ADSK_Размер_РадиусПоворота", "Радиус", "Radius", "R"];
    private static readonly string[] NamedFlowParameters = ["Расход", "Flow", "ADSK_Расход"];

    private readonly string pressureName = string.IsNullOrWhiteSpace(pressureParameter) ? LossSources.DefaultPressureParameter : pressureParameter.Trim();

    public static readonly BuiltInCategory[] Categories =
    [
        BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_FlexDuctCurves, BuiltInCategory.OST_DuctFitting,
        BuiltInCategory.OST_DuctAccessory, BuiltInCategory.OST_DuctTerminal, BuiltInCategory.OST_MechanicalEquipment
    ];

    public static AirElementKind? KindOf(Element e)
    {
        if (e.Category is null)
            return null;
        return (BuiltInCategory)(int)ParameterValues.IdValue(e.Category.Id) switch
        {
            BuiltInCategory.OST_DuctCurves => AirElementKind.Duct,
            BuiltInCategory.OST_FlexDuctCurves => AirElementKind.FlexDuct,
            BuiltInCategory.OST_DuctFitting => AirElementKind.Fitting,
            BuiltInCategory.OST_DuctAccessory => AirElementKind.Accessory,
            BuiltInCategory.OST_DuctTerminal => AirElementKind.Terminal,
            BuiltInCategory.OST_MechanicalEquipment => AirElementKind.Equipment,
            _ => null
        };
    }

    public AirElement? Read(Element e)
    {
        if (KindOf(e) is not { } kind)
            return null;
        var connectors = AirConnectors(e).ToList();
        var snapshotConnectors = connectors.Select((c, i) => Snapshot(e, c, i)).ToList();
        var section = SectionOf(e, connectors);
        var familyName = FamilyName(e);
        var typeName = e.Name ?? "";
        var fittingKind = kind == AirElementKind.Fitting
            ? FittingKindReader.Read(e as FamilyInstance, familyName, typeName, snapshotConnectors.Count(c => c.Section.Area > 0))
            : FittingKind.None;
        var isDuct = kind is AirElementKind.Duct or AirElementKind.FlexDuct;
        var axis = Axis(e, snapshotConnectors);
        var velocity = Velocity(e);
        var flow = Flow(e, kind, section, velocity);

        var element = new AirElement
        {
            Id = ParameterValues.IdValue(e.Id),
            UniqueId = e.UniqueId,
            Kind = kind,
            FittingKind = fittingKind,
            FittingKindText = kind == AirElementKind.Fitting ? FittingKindReader.Text(fittingKind) : "",
            CategoryName = e.Category?.Name ?? "",
            FamilyName = familyName,
            TypeName = typeName,
            SystemName = SystemNames.Name(e),
            SystemTypeName = SystemNames.TypeName(e),
            SystemClassification = SystemNames.Classification(e),
            Section = section,
            LengthM = isDuct ? Length(e) : 0,
            RoughnessM = isDuct ? Roughness(e) : 0,
            FlowM3S = flow,
            VelocityMS = velocity ?? NeighborDuctVelocity(e),
            RevitPressureDropPa = kind switch
            {
                AirElementKind.Duct or AirElementKind.FlexDuct => ParameterValues.Read(e.get_Parameter(BuiltInParameter.RBS_PRESSURE_DROP), Quantity.Pressure),
                AirElementKind.Fitting => ParameterValues.Read(e.get_Parameter(BuiltInParameter.RBS_DUCT_PRESSURE_DROP), Quantity.Pressure),
                _ => null
            },
            RevitFrictionPaPerM = isDuct ? ParameterValues.Read(e.get_Parameter(BuiltInParameter.RBS_FRICTION), Quantity.Friction) : null,
            DevicePressureLossPa = kind is AirElementKind.Accessory or AirElementKind.Terminal or AirElementKind.Equipment
                ? ParameterValues.Read(ParameterValues.Find(e, pressureName) ?? ParameterValues.Find(e, LossSources.DefaultPressureParameter), Quantity.Pressure)
                : null,
            IsFan = kind == AirElementKind.Equipment && IsFan(e, familyName, typeName),
            IsOutdoorGrille = kind == AirElementKind.Terminal && IsOutdoor(e, familyName, typeName),
            Connectors = snapshotConnectors,
            AxisPoints = axis
        };

        if (kind != AirElementKind.Fitting)
            return element;

        var (angle, defaulted) = Angle(e, snapshotConnectors, familyName, typeName);
        var radius = Radius(e);
        if (radius <= 0 && ParameterValues.Read(ParameterValues.Find(e, "Центр и радиус"), Quantity.Length) is > 0 and var center)
        {
            // стандартный отвод Revit хранит радиус по оси; ядро ждёт внутренний радиус
            var half = section.Shape == SectionShape.Round ? section.DiameterM / 2 : section.WidthM / 2;
            radius = Math.Max(0.0001, center - half);
        }
        if (radius <= 0 && fittingKind == FittingKind.Elbow && section is { Shape: SectionShape.Rectangular, WidthM: > 0, HeightM: > 0 })
        {
            var axisRadius = Idelchik.BendRadius(element);
            if (axisRadius > 0)
                radius = Math.Max(0.0001, axisRadius - 0.5 * section.WidthM);
        }
        return new AirElement
        {
            Id = element.Id, UniqueId = element.UniqueId, Kind = kind, FittingKind = fittingKind, FittingKindText = element.FittingKindText,
            CategoryName = element.CategoryName, FamilyName = familyName, TypeName = typeName, SystemName = element.SystemName,
            SystemTypeName = element.SystemTypeName, SystemClassification = element.SystemClassification, Section = section,
            FlowM3S = flow, VelocityMS = element.VelocityMS, RevitPressureDropPa = element.RevitPressureDropPa,
            FittingAngleDeg = angle, AngleDefaulted = defaulted && fittingKind == FittingKind.Elbow, FittingRadiusM = radius,
            FittingLengthM = FittingLength(e, snapshotConnectors), Connectors = snapshotConnectors, AxisPoints = axis
        };
    }

    public static ConnectorManager? Manager(Element e) => e switch
    {
        MEPCurve curve => curve.ConnectorManager,
        FamilyInstance fi => fi.MEPModel?.ConnectorManager,
        _ => null
    };

    public static IEnumerable<Connector> AllConnectors(Element e)
    {
        var manager = Manager(e);
        if (manager is null)
            yield break;
        foreach (Connector c in manager.Connectors)
            yield return c;
    }

    /// <summary>Воздушные коннекторы — только домен HVAC, не логические (К1).</summary>
    public static IEnumerable<Connector> AirConnectors(Element e) => AllConnectors(e).Where(IsAir);

    private static bool IsAir(Connector c)
    {
        try
        {
            return c.ConnectorType != ConnectorType.Logical && c.Domain == Domain.DomainHvac;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Id владельцев связанных коннекторов, кроме самого элемента и MEP-систем.</summary>
    public static List<long> Owners(Element self, Connector c)
    {
        var result = new List<long>();
        try
        {
            foreach (Connector r in c.AllRefs)
            {
                var owner = r.Owner;
                if (owner is null || owner is MEPSystem || owner.Id == self.Id)
                    continue;
                var id = ParameterValues.IdValue(owner.Id);
                if (!result.Contains(id))
                    result.Add(id);
            }
        }
        catch (Exception)
        {
            // у некоторых коннекторов AllRefs недоступен
        }
        return result;
    }

    private static AirConnector Snapshot(Element e, Connector c, int index)
    {
        var origin = c.Origin;
        var direction = new Vector3();
        try
        {
            var z = c.CoordinateSystem.BasisZ;
            direction = new Vector3(z.X, z.Y, z.Z);
        }
        catch (Exception)
        {
            // у коннекторов вдоль воздуховода нет системы координат
        }
        double flow = 0;
        try
        {
            flow = ParameterValues.Convert(c.Flow, Quantity.Flow);
        }
        catch (Exception)
        {
            // расход недоступен для этого коннектора
        }
        var owners = Owners(e, c);
        bool connected;
        try
        {
            connected = c.IsConnected;
        }
        catch (Exception)
        {
            connected = owners.Count > 0;
        }
        return new AirConnector(index, ToPoint(origin), direction, ConnectorSection(c), Math.Max(0, flow), !connected || owners.Count == 0, owners);
    }

    private static Section ConnectorSection(Connector c)
    {
        try
        {
            return c.Shape switch
            {
                ConnectorProfileType.Round => Section.Round(ParameterValues.Meters(c.Radius * 2)),
                ConnectorProfileType.Rectangular => Section.Rectangular(ParameterValues.Meters(c.Width), ParameterValues.Meters(c.Height)),
                ConnectorProfileType.Oval => Section.Oval(ParameterValues.Meters(c.Width), ParameterValues.Meters(c.Height)),
                _ => Section.None
            };
        }
        catch (Exception)
        {
            return Section.None;
        }
    }

    /// <summary>Сечение: параметры воздуховода, иначе первый коннектор с размерами (К7: овал — эллипс).</summary>
    private static Section SectionOf(Element e, List<Connector> connectors)
    {
        if (e is MEPCurve)
        {
            var first = connectors.Select(ConnectorSection).FirstOrDefault(s => s.Area > 0);
            var d = ParameterValues.Read(e.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM), Quantity.Length);
            if (d is > 0)
                return Section.Round(d.Value);
            var w = ParameterValues.Read(e.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM), Quantity.Length);
            var h = ParameterValues.Read(e.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM), Quantity.Length);
            if (w is > 0 && h is > 0)
                return first?.Shape == SectionShape.Oval ? Section.Oval(w.Value, h.Value) : Section.Rectangular(w.Value, h.Value);
            if (first is not null)
                return first;
        }
        return connectors.Select(ConnectorSection).FirstOrDefault(s => s.Area > 0) ?? Section.None;
    }

    private static string FamilyName(Element e)
    {
        if (e is FamilyInstance fi)
            return fi.Symbol?.FamilyName ?? fi.Name ?? "";
        return e.Document.GetElement(e.GetTypeId())?.Name ?? e.Name ?? "";
    }

    private static double Length(Element e)
    {
        if (e is FlexDuct flex && flex.Points is { Count: >= 2 } points)
        {
            var sum = 0.0;
            for (var i = 1; i < points.Count; i++)
                sum += points[i].DistanceTo(points[i - 1]);
            if (sum > 1e-9)
                return ParameterValues.Meters(sum);
        }
        return e.Location is LocationCurve lc ? ParameterValues.Meters(lc.Curve.Length) : 0;
    }

    private static double Roughness(Element e)
    {
        try
        {
            return e.Document.GetElement(e.GetTypeId()) is MEPCurveType type && type.Roughness > 0 ? ParameterValues.Meters(type.Roughness) : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private static IReadOnlyList<Point3> Axis(Element e, IReadOnlyList<AirConnector> connectors)
    {
        if (e is FlexDuct flex && flex.Points is { Count: >= 2 } points)
            return points.Select(ToPoint).ToList();
        if (e.Location is LocationCurve lc && lc.Curve.Length > 1e-9)
        {
            var curve = lc.Curve;
            if (curve is Line)
                return [ToPoint(curve.GetEndPoint(0)), ToPoint(curve.GetEndPoint(1))];
            var n = (int)Math.Max(3, Math.Min(12, Math.Ceiling(curve.Length / 1.6404)));
            return Enumerable.Range(0, n).Select(i => ToPoint(curve.Evaluate((double)i / (n - 1), true))).ToList();
        }
        if (e.Location is LocationPoint lp)
            return [ToPoint(lp.Point)];
        return connectors.Select(c => c.Origin).ToList();
    }

    private static Point3 ToPoint(XYZ p) => new(ParameterValues.Meters(p.X), ParameterValues.Meters(p.Y), ParameterValues.Meters(p.Z));

    private static double? Velocity(Element e) => ParameterValues.Read(e.get_Parameter(BuiltInParameter.RBS_VELOCITY), Quantity.Velocity) is > 0 and var v ? v : null;

    /// <summary>Скорость без своей — только от соседнего воздуховода (К28).</summary>
    private double? NeighborDuctVelocity(Element e)
    {
        foreach (var c in AirConnectors(e))
        foreach (var id in Owners(e, c))
            if (doc.GetElement(ToId(id)) is { } n && KindOf(n) is AirElementKind.Duct or AirElementKind.FlexDuct && Velocity(n) is { } v)
                return v;
        return null;
    }

    private double Flow(Element e, AirElementKind kind, Section section, double? velocity)
    {
        switch (kind)
        {
            case AirElementKind.Terminal:
            {
                var own = ParameterValues.Read(ParameterValues.Find(e, "ADSK_Расход воздуха"), Quantity.Flow);
                if (own is > 0)
                    return own.Value;
                var ducts = ConnectedDuctFlow(e, max: false);
                if (ducts > 0)
                    return ducts;
                return e.Parameters.Cast<Parameter>()
                    .Where(p => p.StorageType == StorageType.Double && p.Definition?.Name is { } name
                                && (name.IndexOf("расход", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("flow", StringComparison.OrdinalIgnoreCase) >= 0))
                    .Select(p => ParameterValues.Read(p, Quantity.Flow) ?? 0)
                    .DefaultIfEmpty(0).Max();
            }
            case AirElementKind.Accessory:
                return ConnectedDuctFlow(e, max: true);
            case AirElementKind.Duct or AirElementKind.FlexDuct:
            {
                var q = ParameterValues.Read(e.get_Parameter(BuiltInParameter.RBS_DUCT_FLOW_PARAM), Quantity.Flow);
                if (q is > 0)
                    return q.Value;
                return section.Area > 0 && velocity is > 0 ? section.Area * velocity.Value : NamedFlow(e);
            }
            default:
            {
                var named = NamedFlow(e);
                return named > 0 ? named : ConnectedDuctFlow(e, max: false);
            }
        }
    }

    private static double DuctFlow(Element duct)
    {
        var q = ParameterValues.Read(duct.get_Parameter(BuiltInParameter.RBS_DUCT_FLOW_PARAM), Quantity.Flow);
        return q is > 0 ? q.Value : NamedFlow(duct);
    }

    /// <summary>Расход из параметров «Расход», «Flow», «ADSK_Расход», иначе первый положительный расход коннектора.</summary>
    private static double NamedFlow(Element e)
    {
        var best = NamedFlowParameters.Select(name => ParameterValues.Read(e.LookupParameter(name), Quantity.Flow) ?? 0).DefaultIfEmpty(0).Max();
        if (best > 0)
            return best;
        foreach (var c in AirConnectors(e))
        {
            try
            {
                if (c.Flow > 0)
                    return ParameterValues.Convert(c.Flow, Quantity.Flow);
            }
            catch (Exception)
            {
                // нет расхода у коннектора
            }
        }
        return 0;
    }

    /// <summary>
    /// Расход присоединённых воздуховодов (минимум или максимум); если их нет — обход через фасонные части, арматуру
    /// и решётки до воздуховодов (не дальше 500 элементов), тем же правилом (К27).
    /// </summary>
    private double ConnectedDuctFlow(Element e, bool max)
    {
        var direct = new List<double>();
        foreach (var c in AirConnectors(e))
        foreach (var id in Owners(e, c))
            if (doc.GetElement(ToId(id)) is { } n && KindOf(n) is AirElementKind.Duct or AirElementKind.FlexDuct && DuctFlow(n) is > 0 and var q)
                direct.Add(q);
        if (direct.Count > 0)
            return max ? direct.Max() : direct.Min();

        var found = new List<double>();
        var visited = new HashSet<long> { ParameterValues.IdValue(e.Id) };
        var queue = new Queue<Element>();
        queue.Enqueue(e);
        var steps = 0;
        while (queue.Count > 0 && steps++ < 500)
        {
            var current = queue.Dequeue();
            foreach (var c in AirConnectors(current))
            foreach (var id in Owners(current, c))
            {
                if (!visited.Add(id) || doc.GetElement(ToId(id)) is not { } n)
                    continue;
                var kind = KindOf(n);
                if (kind is AirElementKind.Duct or AirElementKind.FlexDuct)
                {
                    if (DuctFlow(n) is > 0 and var q)
                        found.Add(q);
                    continue;
                }
                if (kind is AirElementKind.Fitting or AirElementKind.Accessory or AirElementKind.Terminal)
                    queue.Enqueue(n);
            }
            if (found.Count > 0)
                break;
        }
        return found.Count == 0 ? 0 : max ? found.Max() : found.Min();
    }

    /// <summary>Угол: параметры, затем угол между коннекторами, затем число с «°» в имени; иначе 90° (принят по умолчанию).</summary>
    private static (double Angle, bool Defaulted) Angle(Element e, IReadOnlyList<AirConnector> connectors, string familyName, string typeName)
    {
        foreach (var name in AngleParameters)
        {
            var p = ParameterValues.Find(e, name);
            double? value = p?.StorageType == StorageType.Double
                ? ParameterValues.Read(p, Quantity.Angle)
                : FittingKindReader.AngleFromName(ParameterValues.Text(p) + "°");
            if (value is > 0 and <= 180)
                return (value.Value, false);
        }
        var two = connectors.Where(c => c.Section.Area > 0 && c.Direction.Length > 0).OrderByDescending(c => c.Section.Area).Take(2).ToList();
        if (two.Count == 2)
        {
            var theta = two[0].Direction.AngleTo(two[1].Direction);
            if (theta > 90)
                theta = 180 - theta;
            if (theta is > 0.01 and <= 180)
                return (theta, false);
        }
        var fromName = FittingKindReader.AngleFromName($"{e.Name} {typeName} {familyName}");
        return fromName is { } a ? (a, false) : (90, true);
    }

    private static double Radius(Element e)
    {
        foreach (var name in RadiusParameters)
        {
            var p = ParameterValues.Find(e, name);
            var value = ParameterValues.Read(p, Quantity.Length);
            if (value is > 0)
                return value.Value > 5 ? value.Value / 1000 : value.Value;
        }
        return 0;
    }

    private static double FittingLength(Element e, IReadOnlyList<AirConnector> connectors)
    {
        var length = ParameterValues.Read(ParameterValues.Find(e, "ADSK_Размер_Длина"), Quantity.Length);
        if (length is > 0)
            return length.Value > 5 ? length.Value / 1000 : length.Value;
        var two = connectors.Where(c => c.Section.Area > 0).OrderByDescending(c => c.Section.Area).Take(2).ToList();
        return two.Count == 2 ? two[0].Origin.DistanceTo(two[1].Origin) : 0;
    }

    /// <summary>Вентилятор (К22): оборудование с «вентилятор»/«fan» в имени, но не фанкойл.</summary>
    private static bool IsFan(Element e, string familyName, string typeName)
    {
        var text = $"{familyName} {typeName} {ParameterValues.Text(ParameterValues.Find(e, "ADSK_Наименование"))}".ToLowerInvariant();
        if (text.Contains("fan coil") || text.Contains("fancoil") || text.Contains("фанкойл"))
            return false;
        return text.Contains("вентилятор") || text.Contains("fan");
    }

    private static bool IsOutdoor(Element e, string familyName, string typeName)
    {
        var text = string.Join(" ", e.Name, typeName, familyName,
            ParameterValues.Text(ParameterValues.Find(e, "ADSK_Наименование")),
            ParameterValues.Text(e.get_Parameter(BuiltInParameter.ELEM_FAMILY_AND_TYPE_PARAM))).ToLowerInvariant();
        return NodeClassifier.OutdoorWords.Any(text.Contains);
    }

    public static ElementId ToId(long id)
    {
#if REVIT2024_OR_GREATER
        return new ElementId(id);
#else
        return new ElementId((int)id);
#endif
    }
}
