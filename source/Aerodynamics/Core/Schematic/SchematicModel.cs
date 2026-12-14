using Aerodynamics.Core.Model;

namespace Aerodynamics.Core.Schematic;

/// <summary>Условный знак элемента на схеме.</summary>
public enum SymbolKind
{
    None,
    Dot,
    Transition,
    Accessory,
    Equipment,
    AirTerminal
}

/// <summary>Строки подсказки при наведении.</summary>
public sealed record HoverInfo(string Title, string Size, string Flow, string Velocity, string Loss);

/// <summary>Узел схемы: элемент главной ветви или отросток ответвления (<paramref name="Parent"/> ≥ 0).</summary>
/// <param name="ElementId">Id элемента снимка.</param>
/// <param name="DisplayId">Id элемента модели для выделения (у участка — воздуховод).</param>
/// <param name="Section">Номер участка (0 — без номера).</param>
/// <param name="Path">Трасса в метрах.</param>
/// <param name="FaceOutward">Направление «лица» воздухораспределителя наружу.</param>
/// <param name="PathRunsTowardTerminal">Знак решётки в конце трассы (иначе в начале).</param>
/// <param name="TipAlongPath">Острие перехода по ходу трассы.</param>
/// <param name="Parent">Индекс узла главной ветви для отростка, иначе −1.</param>
/// <param name="LossPa">Полные потери элемента, Па (у отростка 0).</param>
public sealed record SchematicNode(
    long ElementId,
    long DisplayId,
    int Section,
    SymbolKind Symbol,
    IReadOnlyList<Point3> Path,
    bool IsFlexDuct,
    bool AirLeavesSystem,
    Vector3 FaceOutward,
    bool PathRunsTowardTerminal,
    bool TipAlongPath,
    HoverInfo Hover,
    int Parent,
    double LossPa = 0);

/// <summary>Схема главной ветви: узлы по ходу воздуха, отростки ответвлений, итоги.</summary>
public sealed record SchematicModel(
    string Title,
    string SystemName,
    IReadOnlyList<SchematicNode> Main,
    IReadOnlyList<SchematicNode> Stubs,
    double TotalPa,
    double ReservePercent,
    double TotalWithReservePa);
