namespace Aerodynamics.Core.Model;

/// <summary>Воздушный коннектор элемента.</summary>
/// <param name="Index">Порядковый номер коннектора у элемента.</param>
/// <param name="Origin">Начало, м.</param>
/// <param name="Direction">Направление наружу от элемента.</param>
/// <param name="Section">Сечение коннектора.</param>
/// <param name="FlowM3S">Расход через коннектор, м³/с (0, если неизвестен).</param>
/// <param name="IsOpen">Коннектор ни к чему не подключён.</param>
/// <param name="ConnectedElementIds">Id элементов, подключённых к коннектору.</param>
public sealed record AirConnector(
    int Index,
    Point3 Origin,
    Vector3 Direction,
    Section Section,
    double FlowM3S,
    bool IsOpen,
    IReadOnlyList<long> ConnectedElementIds);
