using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Collisions.Core;

/// <summary>Фильтры одной модели, которые помнятся между запусками Revit.</summary>
public sealed record ModelFilters(string? Pair = null, string? Level = null, string? Check = null, string? Model = null, string? Category = null);

/// <summary>Что помнится между запусками Revit: общие фильтры и фильтры каждой модели.</summary>
public sealed record StoredFilters(string Status = "open", string Group = "all", string? GroupBy = null, int? StuckDays = null,
    Dictionary<string, ModelFilters>? ByModel = null);

/// <summary>
///     Фильтры панели «Коллизии» между запусками Revit: файл <c>%AppData%\ToadTools\collisions-filters.json</c>. Поиск и «новые
///     для меня» не запоминаются — они на минуту; часть здания помнит <see cref="PartMemory" />.
/// </summary>
public sealed class FilterMemory(string path)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ToadTools", "collisions-filters.json");

    /// <summary>Запомненное; файла нет или он не читается — значения по умолчанию.</summary>
    public StoredFilters Load()
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<StoredFilters>(File.ReadAllText(path), Json) is { } stored)
                return stored with { ByModel = new Dictionary<string, ModelFilters>(stored.ByModel ?? [], StringComparer.OrdinalIgnoreCase) };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        return new StoredFilters(ByModel: new Dictionary<string, ModelFilters>(StringComparer.OrdinalIgnoreCase));
    }

    public void Save(StoredFilters filters)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(filters, Json), new UTF8Encoding(false));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // фильтры — удобство: не запомнились — в следующий раз будут по умолчанию
        }
    }
}
