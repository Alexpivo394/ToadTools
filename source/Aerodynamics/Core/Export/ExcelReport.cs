using System.IO;
using Aerodynamics.Core.Results;
using ClosedXML.Excel;

namespace Aerodynamics.Core.Export;

/// <summary>Выгрузка отчёта в Excel: сводка, главная ветвь по участкам, все цепочки, недостающие данные. Числа — числами с форматом.</summary>
public static class ExcelReport
{
    private static readonly XLColor TitleFill = XLColor.FromArgb(125, 134, 150);
    private static readonly XLColor HeaderFill = XLColor.FromArgb(240, 242, 245);
    private static readonly XLColor HeaderText = XLColor.FromArgb(51, 51, 51);
    private static readonly XLColor MutedText = XLColor.FromArgb(125, 134, 150);
    private static readonly XLColor LabelFill = XLColor.FromArgb(250, 251, 252);
    private static readonly XLColor SectionFill = XLColor.FromArgb(221, 230, 240);
    private static readonly XLColor SectionTotalFill = XLColor.FromArgb(238, 242, 247);
    private static readonly XLColor BorderColor = XLColor.FromArgb(208, 213, 221);

    /// <param name="manualMain">Ветвь, выбранная человеком как главная (иначе главная ветвь группы).</param>
    /// <param name="schematicPng">Картинка схемы (PNG) для листа «Схема»; null — без листа.</param>
    public static void Save(string path, SystemResult r, GroupResult group, PathResult? manualMain, double reservePercent, byte[]? schematicPng = null)
    {
        var main = manualMain ?? group.MainChain;
        using var book = new XLWorkbook();
        Summary(book.AddWorksheet("Сводка"), r, main, reservePercent);
        MainSheet(book.AddWorksheet("Основное направление"), main);
        Chains(book.AddWorksheet("Цепочки"), group);
        if (schematicPng is { Length: > 0 })
            Schematic(book.AddWorksheet("Схема"), $"Аэродинамика: {r.SystemName} — схема", schematicPng);
        Missing(book.AddWorksheet("Недостающие данные"), r);
        foreach (var ws in book.Worksheets)
            ws.ShowGridLines = false;
        book.Worksheet(1).SetTabActive();
        book.SaveAs(path);
    }

    private static void Summary(IXLWorksheet ws, SystemResult r, PathResult? main, double reservePercent)
    {
        var title = ws.Range(1, 1, 1, 2).Merge();
        title.Value = $"Аэродинамика: {r.SystemName}";
        TitleStyle(title, ws.Row(1));

        var total = main?.TotalPa ?? 0;
        var reserve = total * reservePercent / 100;
        var rows = new (string Label, object Value, string? Format, bool Bold)[]
        {
            ("Параметр", "Значение", null, true),
            ("Система", r.SystemName, null, false),
            ("Описание", ReportText.Summary(r, main), null, false),
            ("Температура воздуха", ReportText.Temperature(r.Air.TemperatureC), null, false),
            ("Плотность воздуха", $"{ReportText.Density(r.Air.Density)} кг/м³", null, false),
            ("Вязкость воздуха", $"{ReportText.Viscosity(r.Air.Viscosity)} Па·с", null, false),
            ("Линейные потери", ReportText.Round(main?.LinearPa ?? 0, 1), "#,##0.0\" Па\"", false),
            ("Местные потери", ReportText.Round(main?.LocalPa ?? 0, 1), "#,##0.0\" Па\"", false),
            ("Суммарная магистраль", ReportText.Round(total, 1), "#,##0.0\" Па\"", true),
            ("Запас, %", reservePercent, "0.##", false),
            ("Запас", ReportText.Round(reserve, 1), "#,##0.0\" Па\"", false),
            ("Сумма с запасом", ReportText.Round(total + reserve, 1), "#,##0.0\" Па\"", true)
        };
        var row = 3;
        foreach (var (label, value, format, bold) in rows)
        {
            var a = ws.Cell(row, 1);
            a.Value = label;
            a.Style.Font.FontColor = MutedText;
            a.Style.Fill.BackgroundColor = LabelFill;
            var b = ws.Cell(row, 2);
            b.Value = value is double d ? d : value.ToString();
            if (format is not null)
                b.Style.NumberFormat.Format = format;
            b.Style.Alignment.WrapText = true;
            b.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            b.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
            if (bold)
            {
                a.Style.Font.Bold = true;
                b.Style.Font.Bold = true;
            }
            row++;
        }
        Borders(ws.Range(3, 1, row - 1, 2));
        ws.Column(1).Width = 28;
        ws.Column(2).Width = 72;
    }

    private static void MainSheet(IXLWorksheet ws, PathResult? main)
    {
        string[] header = ["N", "ID", "Тип", "Расход, м3/ч", "Скорость, м/с", "Размер", "Длина, м", "КМС", "Метод КМС", "Сопр., Па", "Итого, Па", "Источник"];
        Header(ws, header);
        var row = 2;
        var items = main?.Items ?? [];
        string? section = null;
        double sectionSum = 0;

        void SectionTotal()
        {
            if (section is null)
                return;
            ws.Range(row, 1, row, header.Length).Style.Fill.BackgroundColor = SectionTotalFill;
            var k = ws.Cell(row, 11);
            k.Value = ReportText.Round(sectionSum, 1);
            k.Style.NumberFormat.Format = "#,##0.0";
            k.Style.Font.Bold = true;
            row++;
        }

        foreach (var item in items)
        {
            var n = item.SectionNumber.Split('.')[0];
            if (n != section)
            {
                SectionTotal();
                section = n;
                sectionSum = 0;
                ws.Range(row, 1, row, header.Length).Style.Fill.BackgroundColor = SectionFill;
                ws.Cell(row, 1).Value = $"Уч.№{n}";
                ws.Cell(row, 1).Style.Font.Bold = true;
                row++;
            }
            var e = item.Element;
            var l = item.Loss;
            ws.Cell(row, 1).Value = item.SectionNumber;
            ws.Cell(row, 2).Value = e.DisplayElementId;
            ws.Cell(row, 3).Value = ReportText.TypeText(e);
            Number(ws.Cell(row, 4), ReportText.FlowM3H(l.FlowM3S), "0");
            Number(ws.Cell(row, 5), ReportText.Round(l.VelocityMS, 2), "0.00");
            ws.Cell(row, 6).Value = e.Section.SizeText;
            if (e.IsDuct)
                Number(ws.Cell(row, 7), ReportText.Round(e.LengthM, 2), "0.00");
            else
                ws.Cell(row, 7).Value = "-";
            if (l.Zeta is { } z)
                Number(ws.Cell(row, 8), z, "0.###");
            ws.Cell(row, 9).Value = l.MethodLabel ?? "";
            var shown = l.Source == LossSources.ManualPa || l.Status == ElementStatus.RevitParameter || l.Status == ElementStatus.DarcyWeisbach;
            if (shown)
                Number(ws.Cell(row, 10), ReportText.Round(l.TotalPa, 1), "0.0");
            var oneDigit = ReportText.Round(l.TotalPa, 1);
            Number(ws.Cell(row, 11), oneDigit == 0 && l.TotalPa != 0 ? ReportText.Round(l.TotalPa, 2) : oneDigit, "0.0#");
            ws.Cell(row, 12).Value = l.SourceText;
            ws.Cell(row, 12).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
            ws.Cell(row, 3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
            ws.Cell(row, 9).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
            sectionSum += l.TotalPa;
            row++;
        }
        SectionTotal();

        var label = ws.Range(row, 1, row, 10).Merge();
        label.Value = "Итого по основной магистрали:";
        label.Style.Font.Bold = true;
        label.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        ws.Range(row, 1, row, header.Length).Style.Fill.BackgroundColor = HeaderFill;
        var total = ws.Cell(row, 11);
        total.Value = ReportText.Round(main?.TotalPa ?? 0, 1);
        total.Style.NumberFormat.Format = "#,##0.0";
        total.Style.Font.Bold = true;

        Borders(ws.Range(1, 1, row, header.Length));
        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, Math.Max(1, row - 1), header.Length).SetAutoFilter();
        ws.Columns(1, header.Length).AdjustToContents();
        MinWidth(ws, 3, 24);
        MinWidth(ws, 9, 22);
        MinWidth(ws, 12, 18);
    }

    private static void Chains(IXLWorksheet ws, GroupResult group)
    {
        string[] header = ["Цепочка", "Тип системы", "Элементов", "Длина, м", "Сопр., Па", "Расход, м3/ч", "<=0 Па", "Маршрут по ID"];
        Header(ws, header);
        var row = 2;
        foreach (var c in group.AllChains)
        {
            var flows = c.Items.Select(i => ReportText.FlowM3H(i.Loss.FlowM3S)).ToList();
            var ids = c.Items.Select(i => i.Element.DisplayElementId).ToList();
            ws.Cell(row, 1).Value = c.Name;
            ws.Cell(row, 2).Value = group.SystemTypeName;
            ws.Cell(row, 3).Value = c.Items.Count;
            Number(ws.Cell(row, 4), ReportText.Round(c.LengthM, 2), "0.00");
            Number(ws.Cell(row, 5), ReportText.Round(c.TotalPa, 1), "0.0");
            ws.Cell(row, 6).Value = flows.Count == 0 ? "" : $"{flows.Min():0} - {flows.Max():0}";
            ws.Cell(row, 7).Value = c.Items.Count(i => i.Loss.TotalPa <= 0);
            ws.Cell(row, 8).Value = string.Join(" -> ", ids.Take(8)) + (ids.Count > 8 ? " -> ..." : "");
            row++;
        }
        Borders(ws.Range(1, 1, Math.Max(1, row - 1), header.Length));
        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, Math.Max(1, row - 1), header.Length).SetAutoFilter();
        ws.Columns(1, header.Length).AdjustToContents();
        MinWidth(ws, 8, 36);
    }

    /// <summary>Лист схемы: заголовок и картинка 1:1 в точке (10, 40).</summary>
    private static void Schematic(IXLWorksheet ws, string title, byte[] png)
    {
        var range = ws.Range(1, 1, 1, 4);
        ws.Cell(1, 1).Value = title;
        TitleStyle(range, ws.Row(1));
        ws.Column(1).Width = 20;
        using var stream = new MemoryStream(png);
        ws.AddPicture(stream).MoveTo(10, 40);
    }

    private static void Missing(IXLWorksheet ws, SystemResult r)
    {
        string[] header = ["Группа", "ID", "Что не так"];
        Header(ws, header);
        var row = 2;
        foreach (var m in r.Missing)
        {
            ws.Cell(row, 1).Value = MissingDataCollector.GroupText(m.Kind);
            ws.Cell(row, 2).Value = m.ElementId;
            ws.Cell(row, 3).Value = m.Text;
            row++;
        }
        Borders(ws.Range(1, 1, Math.Max(1, row - 1), header.Length));
        ws.SheetView.FreezeRows(1);
        ws.Columns(1, header.Length).AdjustToContents();
        MinWidth(ws, 3, 50);
    }

    private static void Number(IXLCell cell, double value, string format)
    {
        cell.Value = value;
        cell.Style.NumberFormat.Format = format;
        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
    }

    private static void Header(IXLWorksheet ws, string[] header)
    {
        for (var i = 0; i < header.Length; i++)
        {
            var c = ws.Cell(1, i + 1);
            c.Value = header[i];
            c.Style.Fill.BackgroundColor = HeaderFill;
            c.Style.Font.Bold = true;
            c.Style.Font.FontColor = HeaderText;
            c.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }
    }

    private static void TitleStyle(IXLRange range, IXLRow row)
    {
        range.Style.Font.Bold = true;
        range.Style.Font.FontSize = 14;
        range.Style.Font.FontColor = XLColor.White;
        range.Style.Fill.BackgroundColor = TitleFill;
        range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        row.Height = 28;
    }

    private static void Borders(IXLRange range)
    {
        range.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        range.Style.Border.InsideBorderColor = BorderColor;
        range.Style.Border.OutsideBorderColor = BorderColor;
    }

    private static void MinWidth(IXLWorksheet ws, int column, double width)
    {
        if (ws.Column(column).Width < width)
            ws.Column(column).Width = width;
    }
}
