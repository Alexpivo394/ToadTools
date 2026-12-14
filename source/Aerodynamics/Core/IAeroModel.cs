using Aerodynamics.Core.Model;

namespace Aerodynamics.Core;

/// <summary>Как разбивать модель на системы в списке стартового окна.</summary>
public enum SystemListMode
{
    BySystemType,
    BySystemName
}

/// <summary>Пункт списка систем.</summary>
/// <param name="Name">Имя (или тип) системы.</param>
/// <param name="Summary">Сводка по составу.</param>
/// <param name="ElementCount">Число элементов шести категорий.</param>
public sealed record SystemInfo(string Name, string Summary, int ElementCount);

/// <summary>Чтение модели в снимок. Реализация с Revit API — в слое Revit; ядро видит только этот интерфейс.</summary>
public interface IAeroModel
{
    IReadOnlyList<SystemInfo> ListSystems(SystemListMode mode);

    /// <summary>Имена числовых параметров устройств (экземпляр и тип), первым — «ADSK_Потеря давления воздуха».</summary>
    IReadOnlyList<string> PressureParameterNames();

    IReadOnlyList<AirElement> ReadSystem(string name, SystemListMode mode, string pressureParameter, Action<string, int, int>? progress);

    /// <summary>Связная сеть вокруг выбранных элементов (ручной участок).</summary>
    IReadOnlyList<AirElement> ReadAround(IReadOnlyCollection<long> seeds, string pressureParameter, Action<string, int, int>? progress);

    /// <summary>Плотность воздуха из настроек воздуховодов Revit, кг/м³.</summary>
    double DuctSettingsDensity();
}
