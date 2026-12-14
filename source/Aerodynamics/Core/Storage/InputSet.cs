using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Results;

namespace Aerodynamics.Core.Storage;

/// <summary>Ручной ввод системы и ключи, изменённые с момента загрузки.</summary>
public sealed class InputSet
{
    public const string SegmentDroppedText = "Ручной ввод участка сброшен: воздуховод разбит иначе";

    private readonly Dictionary<InputKey, ManualInput> values = new();
    private readonly HashSet<InputKey> changed = [];

    public IReadOnlyCollection<InputKey> Keys => values.Keys;

    public IReadOnlyCollection<InputKey> Changed => changed;

    public ManualInput? Get(InputKey key) => values.TryGetValue(key, out var v) ? v : null;

    /// <summary>Записывает ввод; пустой ввод или null удаляет ключ. Ключ отмечается изменённым.</summary>
    public void Set(InputKey key, ManualInput? value)
    {
        if (value is null || value.IsEmpty)
            values.Remove(key);
        else
            values[key] = value;
        changed.Add(key);
    }

    /// <summary>Загрузка без отметки изменений.</summary>
    internal void Load(InputKey key, ManualInput value)
    {
        if (!value.IsEmpty)
            values[key] = value;
    }

    public void ClearChanged() => changed.Clear();

    /// <summary>
    /// Ввод для элемента на пути. Если у воздуховода сохранён ввод под другим делением на участки,
    /// он не применяется, а в <paramref name="dropped"/> добавляется строка (один раз на воздуховод).
    /// </summary>
    public ManualInput? Resolve(AirElement e, FlowMode? mode, List<MissingDataItem> dropped)
    {
        var key = InputKey.For(e, mode);
        if (values.TryGetValue(key, out var v))
            return v;
        if (!e.IsDuct)
            return null;
        var stale = values.Keys.Any(k => k.UniqueId == e.UniqueId && k.SegmentCount != key.SegmentCount);
        if (stale && dropped.All(d => !(d.Kind == MissingDataKind.SegmentInputDropped && d.ElementId == e.DisplayElementId)))
            dropped.Add(new MissingDataItem(MissingDataKind.SegmentInputDropped, e.DisplayElementId, SegmentDroppedText));
        return null;
    }

    /// <summary>Ввод из модели с поверх записанными изменёнными ключами этого набора; чужие ключи сохраняются.</summary>
    public InputSet MergeInto(InputSet stored)
    {
        var result = new InputSet();
        foreach (var (k, v) in stored.values)
            result.values[k] = v;
        foreach (var k in changed)
        {
            if (values.TryGetValue(k, out var v))
                result.values[k] = v;
            else
                result.values.Remove(k);
        }
        return result;
    }
}
