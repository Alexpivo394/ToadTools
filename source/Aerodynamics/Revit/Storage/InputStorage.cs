using Aerodynamics.Core;
using Aerodynamics.Core.Storage;

namespace Aerodynamics.Revit.Storage;

/// <summary>Запись ручного ввода одной транзакцией с проверкой, не занято ли хранилище системы другим пользователем.</summary>
internal static class InputStorage
{
    public const string TransactionName = "Аэродинамика: ручной ввод";

    public static InputSet Load(Document document, string systemName)
    {
        try
        {
            return new InputStorageContext(document).Load(systemName);
        }
        catch (Exception)
        {
            return new InputSet();
        }
    }

    public static SaveResult Save(Document document, string systemName, InputSet set)
    {
        if (document.IsReadOnly)
            return new SaveResult(SaveOutcome.ReadOnly, "Модель открыта только для чтения — ручной ввод не сохранён.");
        try
        {
            var context = new InputStorageContext(document);
            var storage = context.Find(systemName);
            if (storage is not null && document.IsWorkshared
                && WorksharingUtils.GetCheckoutStatus(document, storage.Id) == CheckoutStatus.OwnedByOtherUser)
            {
                var owner = WorksharingUtils.GetWorksharingTooltipInfo(document, storage.Id).Owner;
                return new SaveResult(SaveOutcome.Busy, $"Хранилище ручного ввода системы занято пользователем {owner} — ввод не сохранён, повторите позже.");
            }
            if (storage is not null && document.IsWorkshared
                && WorksharingUtils.GetModelUpdatesStatus(document, storage.Id) == ModelUpdatesStatus.UpdatedInCentral)
                return new SaveResult(SaveOutcome.Busy, "Хранилище ручного ввода обновлено в центральной модели — синхронизируйтесь и сохраните снова.");

            using var transaction = new Transaction(document, TransactionName);
            transaction.Start();
            context.Save(systemName, set);
            if (transaction.Commit() != TransactionStatus.Committed)
                return new SaveResult(SaveOutcome.Failed, "Revit отменил запись ручного ввода — ввод не сохранён.");
            return new SaveResult(SaveOutcome.Saved, "Ручной ввод сохранён в модели.");
        }
        catch (Exception ex)
        {
            return new SaveResult(SaveOutcome.Failed, $"Не удалось сохранить ручной ввод: {ex.Message}");
        }
    }
}
