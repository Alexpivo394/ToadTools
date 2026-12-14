using Aerodynamics.Core.Storage;

namespace Aerodynamics.Core;

/// <summary>Чем закончилась запись ручного ввода в модель.</summary>
public enum SaveOutcome
{
    Saved,
    Busy,
    ReadOnly,
    Failed
}

/// <summary>Итог записи и текст для строки статуса (например, кто занял хранилище).</summary>
public sealed record SaveResult(SaveOutcome Outcome, string? Message);

/// <summary>Действия окна отчёта, которым нужен Revit или система: запись ввода, выделение элементов, буфер обмена.</summary>
public interface IReportActions
{
    Task<SaveResult> SaveInputsAsync(string systemName, InputSet set);

    /// <summary>Выделить и показать элементы модели по их id.</summary>
    Task ShowAsync(IReadOnlyCollection<long> ids);

    Task CopyAsync(string text);
}
