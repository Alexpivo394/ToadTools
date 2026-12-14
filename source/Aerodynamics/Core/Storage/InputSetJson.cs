using System.Text.Json;
using System.Text.Json.Serialization;
using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Results;

namespace Aerodynamics.Core.Storage;

/// <summary>Ручной ввод системы в JSON (формат версии 1) для хранения в модели.</summary>
public static class InputSetJson
{
    public const int Version = 1;

    private sealed class Document
    {
        [JsonPropertyName("version")] public int Version { get; set; }
        [JsonPropertyName("system")] public string System { get; set; } = "";
        [JsonPropertyName("items")] public List<Item> Items { get; set; } = [];
    }

    private sealed class Item
    {
        [JsonPropertyName("uid")] public string UniqueId { get; set; } = "";
        [JsonPropertyName("seg")] public int Segment { get; set; }
        [JsonPropertyName("count")] public int SegmentCount { get; set; }
        [JsonPropertyName("mode")] public string? Mode { get; set; }
        [JsonPropertyName("zeta")] public double? Zeta { get; set; }
        [JsonPropertyName("pa")] public double? Pa { get; set; }
        [JsonPropertyName("source")] public string? Source { get; set; }
    }

    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Имя элемента хранилища системы без символов, запрещённых в именах Revit.</summary>
    public static string StorageName(string systemName)
    {
        const string prohibited = @":{}[]|;<>?`~\";
        var clean = new string(systemName.Select(c => prohibited.IndexOf(c) >= 0 ? '_' : c).ToArray()).Trim();
        return "Аэродинамика - " + clean;
    }

    public static string Write(string systemName, InputSet set)
    {
        var doc = new Document
        {
            Version = Version,
            System = systemName,
            Items = set.Keys.OrderBy(k => k.UniqueId, StringComparer.Ordinal).ThenBy(k => k.Segment).ThenBy(k => k.Mode)
                .Select(k =>
                {
                    var v = set.Get(k)!;
                    return new Item
                    {
                        UniqueId = k.UniqueId, Segment = k.Segment, SegmentCount = k.SegmentCount, Mode = k.Mode?.ToString(),
                        Zeta = v.Zeta, Pa = v.PressureLossPa, Source = v.Source
                    };
                }).ToList()
        };
        return JsonSerializer.Serialize(doc, Options);
    }

    /// <summary>Чтение; повреждённый или чужой JSON даёт пустой набор.</summary>
    public static (string SystemName, InputSet Set) Read(string json)
    {
        var set = new InputSet();
        Document? doc;
        try
        {
            doc = JsonSerializer.Deserialize<Document>(json, Options);
        }
        catch (JsonException)
        {
            return ("", set);
        }
        if (doc is null)
            return ("", set);
        foreach (var item in doc.Items)
        {
            FlowMode? mode = Enum.TryParse<FlowMode>(item.Mode, out var m) ? m : null;
            set.Load(new InputKey(item.UniqueId, item.Segment, item.SegmentCount, mode), new ManualInput(item.Zeta, item.Pa, item.Source));
        }
        return (doc.System, set);
    }
}
