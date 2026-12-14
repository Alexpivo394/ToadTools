namespace Aerodynamics.Core.Model;

/// <summary>
/// Неизменяемый снимок элемента сети воздуховодов. Его заполняет чтение модели Revit;
/// ядро только читает снимок и никогда его не меняет.
/// </summary>
public sealed class AirElement
{
    public long Id { get; init; }
    public string UniqueId { get; init; } = "";
    public AirElementKind Kind { get; init; }
    public FittingKind FittingKind { get; init; }

    /// <summary>Исходное название вида фасонной части для подписей.</summary>
    public string FittingKindText { get; init; } = "";

    public string CategoryName { get; init; } = "";
    public string FamilyName { get; init; } = "";
    public string TypeName { get; init; } = "";
    public string SystemName { get; init; } = "";
    public string SystemTypeName { get; init; } = "";

    /// <summary>Классификация системы Revit: «SupplyAir», «ReturnAir», «ExhaustAir» и т. п.</summary>
    public string SystemClassification { get; init; } = "";

    public Section Section { get; init; } = Section.None;
    public double LengthM { get; init; }
    public double RoughnessM { get; init; }
    public double FlowM3S { get; init; }
    public double? VelocityMS { get; init; }

    /// <summary>Потери из встроенного параметра Revit (воздуховод, фасонная часть), Па.</summary>
    public double? RevitPressureDropPa { get; init; }

    /// <summary>Удельные потери на трение из Revit, Па/м (воздуховоды).</summary>
    public double? RevitFrictionPaPerM { get; init; }

    /// <summary>Потери из параметра устройства (арматура, воздухораспределитель, оборудование), Па.</summary>
    public double? DevicePressureLossPa { get; init; }

    public double FittingAngleDeg { get; init; }
    public double FittingRadiusM { get; init; }
    public double FittingLengthM { get; init; }

    /// <summary>Угол отвода не прочитан и принят по умолчанию.</summary>
    public bool AngleDefaulted { get; init; }

    public bool IsFan { get; init; }

    /// <summary>Открытый конец участка воздуховода (у участков нет своих коннекторов).</summary>
    public bool OpenEnd { get; init; }

    /// <summary>У элемента есть неподключённый воздушный коннектор или открытый конец.</summary>
    public bool HasOpenConnector => OpenEnd || Connectors.Any(c => c.IsOpen);
    public bool IsOutdoorGrille { get; init; }

    public IReadOnlyList<AirConnector> Connectors { get; init; } = [];

    /// <summary>Точки оси воздуховода от начала к концу (для деления по врезкам и схемы).</summary>
    public IReadOnlyList<Point3> AxisPoints { get; init; } = [];

    /// <summary>Id исходного воздуховода, если элемент — его участок между врезками, иначе 0.</summary>
    public long SourceElementId { get; init; }

    public int SegmentIndex { get; init; }
    public int SegmentCount { get; init; }

    /// <summary>Id, который показывается человеку и выделяется в Revit.</summary>
    public long DisplayElementId => SourceElementId != 0 ? SourceElementId : Id;

    public bool IsDuct => Kind is AirElementKind.Duct or AirElementKind.FlexDuct;

    /// <summary>Скорость: заданная, иначе расход / площадь.</summary>
    public double Velocity => VelocityMS is > 0 ? VelocityMS.Value : Section.Area > 0 ? FlowM3S / Section.Area : 0;

    public AirElement With(Action<Builder> change)
    {
        var b = new Builder(this);
        change(b);
        return b.Build();
    }

    /// <summary>Копия снимка с изменёнными полями (для участков воздуховода и тестовых сетей).</summary>
    public sealed class Builder(AirElement source)
    {
        public long Id = source.Id;
        public Section Section = source.Section;
        public double LengthM = source.LengthM;
        public double FlowM3S = source.FlowM3S;
        public double? VelocityMS = source.VelocityMS;
        public double? RevitPressureDropPa = source.RevitPressureDropPa;
        public IReadOnlyList<AirConnector> Connectors = source.Connectors;
        public IReadOnlyList<Point3> AxisPoints = source.AxisPoints;
        public long SourceElementId = source.SourceElementId;
        public bool OpenEnd = source.OpenEnd;
        public int SegmentIndex = source.SegmentIndex;
        public int SegmentCount = source.SegmentCount;

        public AirElement Build() => new()
        {
            Id = Id,
            UniqueId = source.UniqueId,
            Kind = source.Kind,
            FittingKind = source.FittingKind,
            FittingKindText = source.FittingKindText,
            CategoryName = source.CategoryName,
            FamilyName = source.FamilyName,
            TypeName = source.TypeName,
            SystemName = source.SystemName,
            SystemTypeName = source.SystemTypeName,
            SystemClassification = source.SystemClassification,
            Section = Section,
            LengthM = LengthM,
            RoughnessM = source.RoughnessM,
            FlowM3S = FlowM3S,
            VelocityMS = VelocityMS,
            RevitPressureDropPa = RevitPressureDropPa,
            RevitFrictionPaPerM = source.RevitFrictionPaPerM,
            DevicePressureLossPa = source.DevicePressureLossPa,
            FittingAngleDeg = source.FittingAngleDeg,
            FittingRadiusM = source.FittingRadiusM,
            FittingLengthM = source.FittingLengthM,
            AngleDefaulted = source.AngleDefaulted,
            IsFan = source.IsFan,
            IsOutdoorGrille = source.IsOutdoorGrille,
            OpenEnd = OpenEnd,
            Connectors = Connectors,
            AxisPoints = AxisPoints,
            SourceElementId = SourceElementId,
            SegmentIndex = SegmentIndex,
            SegmentCount = SegmentCount
        };
    }
}
