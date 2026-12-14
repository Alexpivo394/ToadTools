using Aerodynamics.Core.Storage;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace Aerodynamics.Revit.Storage;

/// <summary>
/// Ручной ввод в модели: по одному DataStorage на систему (в модели с совместной работой занимается только он).
/// Чтение без транзакции, запись — в транзакции вызывающего.
/// </summary>
internal sealed class InputStorageContext(Document document)
{
    private const string StorageNamePrefix = "Аэродинамика: ";
    private readonly Schema schema = InputStorageConfiguration.Create();

    public InputSet Load(string systemName)
    {
        var storage = Find(systemName);
        if (storage is null)
            return new InputSet();
        var json = storage.GetEntity(schema).Get<string>(schema.GetField(InputStorageConfiguration.Json));
        return string.IsNullOrEmpty(json) ? new InputSet() : InputSetJson.Read(json).Set;
    }

    /// <summary>Хранилище системы (null, если ввод ещё не записывался).</summary>
    public DataStorage? Find(string systemName)
    {
        var field = schema.GetField(InputStorageConfiguration.SystemName);
        return new FilteredElementCollector(document)
            .OfClass(typeof(DataStorage))
            .WherePasses(new ExtensibleStorageFilter(schema.GUID))
            .Cast<DataStorage>()
            .FirstOrDefault(s =>
            {
                var entity = s.GetEntity(schema);
                return entity.IsValid() && string.Equals(entity.Get<string>(field), systemName, StringComparison.OrdinalIgnoreCase);
            });
    }

    /// <summary>Записывает ввод поверх сохранённого: меняются только ключи, изменённые в <paramref name="set"/>.</summary>
    public void Save(string systemName, InputSet set)
    {
        var storage = Find(systemName);
        var stored = Load(systemName);
        var merged = set.MergeInto(stored);
        if (storage is null)
        {
            storage = DataStorage.Create(document);
            storage.Name = StorageNamePrefix + systemName;
        }
        var entity = new Entity(schema);
        entity.Set(schema.GetField(InputStorageConfiguration.SystemName), systemName);
        entity.Set(schema.GetField(InputStorageConfiguration.Json), InputSetJson.Write(systemName, merged));
        storage.SetEntity(entity);
    }
}
