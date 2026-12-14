namespace Aerodynamics.Core.Balance;

/// <summary>Лист экспорта: есть ли схема и какие строки таблиц на нём.</summary>
public sealed record SheetPage(bool Schematic, int DamperStart, int DamperCount, int PathStart, int PathCount);

/// <summary>
/// Разбивка экспорта балансировки на листы (05 §13, Б17): до 18 дросселей и 18 путей — один лист;
/// иначе первый лист — схема с первыми 18 дросселями и 18 путями, остальное порциями по 28.
/// </summary>
public static class BalanceSheet
{
    public const int FirstPageRows = 18;
    public const int NextPageRows = 28;

    public static IReadOnlyList<SheetPage> Plan(int dampers, int paths)
    {
        if (dampers <= FirstPageRows && paths <= FirstPageRows)
            return [new SheetPage(true, 0, dampers, 0, paths)];
        var pages = new List<SheetPage> { new(true, 0, Math.Min(FirstPageRows, dampers), 0, Math.Min(FirstPageRows, paths)) };
        for (var start = FirstPageRows; start < dampers; start += NextPageRows)
            pages.Add(new SheetPage(false, start, Math.Min(NextPageRows, dampers - start), 0, 0));
        for (var start = FirstPageRows; start < paths; start += NextPageRows)
            pages.Add(new SheetPage(false, 0, 0, start, Math.Min(NextPageRows, paths - start)));
        return pages;
    }
}
