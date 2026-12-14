namespace Aerodynamics.Core.Balance;

/// <summary>Лист экспорта: есть ли схема и какие строки таблиц на нём.</summary>
public sealed record SheetPage(bool Schematic, int DamperStart, int DamperCount, int PathStart, int PathCount);

/// <summary>
/// Разбивка PDF балансировки на листы A4 альбомные (Б17): лист не выше пропорции A4, иначе текст печатается мелко.
/// Всё помещается на один лист — один лист; иначе схема с диагностикой на первом листе, таблицы — на следующих
/// (сначала дроссели, затем пути, сколько строк влезает).
/// </summary>
public static class BalanceSheet
{
    public const double SheetWidth = 1100;
    private const double Header = 72;
    private const double Footer = 44 + 28;
    private const double TableHead = 56;
    private const double Row = 25;
    private const double Gap = 16;

    /// <summary>Высота листа, которую нарисует экспорт (как в рендере листа).</summary>
    public static double EstimatedHeight(SheetPage page, double schematicHeight)
    {
        var height = Header + (page.Schematic ? schematicHeight + 20 : 10) + Footer;
        if (page.DamperCount > 0)
            height += TableHead + page.DamperCount * Row;
        if (page.PathCount > 0)
            height += TableHead + page.PathCount * Row;
        if (page.DamperCount > 0 && page.PathCount > 0)
            height += Gap;
        return height;
    }

    public static IReadOnlyList<SheetPage> Plan(int dampers, int paths, double schematicWidth = 900, double schematicHeight = 520)
    {
        var width = Math.Max(SheetWidth, Math.Min(1800, schematicWidth) + 56);
        var shownWidth = Math.Min(1800, schematicWidth);
        var shownHeight = schematicHeight * shownWidth / Math.Max(1, schematicWidth);
        double Limit(bool schematicPage) => (schematicPage ? width : SheetWidth) * 595 / 842;

        var single = new SheetPage(true, 0, dampers, 0, paths);
        if (EstimatedHeight(single, shownHeight) <= Limit(true))
            return [single];

        var pages = new List<SheetPage> { new(true, 0, 0, 0, 0) };
        int d = 0, p = 0;
        while (d < dampers || p < paths)
        {
            int takeD = 0, takeP = 0;
            while (d + takeD < dampers && EstimatedHeight(new SheetPage(false, 0, takeD + 1, 0, 0), 0) <= Limit(false))
                takeD++;
            while (p + takeP < paths && EstimatedHeight(new SheetPage(false, 0, takeD, 0, takeP + 1), 0) <= Limit(false))
                takeP++;
            if (takeD == 0 && takeP == 0)
                takeD = d < dampers ? 1 : 0;
            if (takeD == 0 && takeP == 0)
                takeP = 1;
            pages.Add(new SheetPage(false, d, takeD, p, takeP));
            d += takeD;
            p += takeP;
        }
        return pages;
    }
}
