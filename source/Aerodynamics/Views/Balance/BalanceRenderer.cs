using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Aerodynamics.Core.Balance;
using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Schematic;
using Aerodynamics.ViewModels;
using FormattedText = System.Windows.Media.FormattedText;
using MediaColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;

namespace Aerodynamics.Views.Balance;

/// <summary>
/// Растр схемы балансировки (05 §11.5–11.7): сетка, линии по тепловой карте давления (критические — толще, без данных — пунктир),
/// маркеры источника, узлов, дросселей (ромб с лопаткой по углу), решёток; приглушение по фильтру; подписи.
/// Лист экспорта (05 §13): заголовок, схема, таблицы дросселей и путей, диагностика, примечание.
/// </summary>
public static class BalanceRenderer
{
    private static readonly Typeface Regular = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface SemiBold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public static BitmapSource Render(BalanceViewModel vm, BalanceCanvas canvas, double scale = 1)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(scale, scale));
            DrawCanvas(dc, vm, canvas);
            dc.Pop();
        }
        return Bitmap(visual, canvas.Width, canvas.Height, scale);
    }

    private static void DrawCanvas(DrawingContext dc, BalanceViewModel vm, BalanceCanvas canvas)
    {
        dc.DrawRectangle(new SolidColorBrush(Rgb(0xFC, 0xFD, 0xFE)), null, new Rect(0, 0, canvas.Width, canvas.Height));
        var grid = new Pen(new SolidColorBrush(Rgb(236, 240, 244)), 0.55);
        for (var x = 20.0; x < canvas.Width; x += 40)
            dc.DrawLine(grid, new WpfPoint(x, 0), new WpfPoint(x, canvas.Height));
        for (var y = 20.0; y < canvas.Height; y += 40)
            dc.DrawLine(grid, new WpfPoint(0, y), new WpfPoint(canvas.Width, y));

        var r = vm.Result;
        if (r.IsBlocked)
        {
            Text(dc, "Балансировка заблокирована.\nОткройте раздел «Диагностика» и исправьте исходные данные.", SemiBold, 18, Rgb(168, 61, 53), new WpfPoint(220, 210), canvas.Width - 240, 2);
            return;
        }

        var state = vm.State;
        var missing = r.Graph.Missing;
        foreach (var line in canvas.Lines)
        {
            var lit = state.IsHighlighted(line.ElementId, vm.Filter);
            var critical = state.Critical.TryGetValue(line.ElementId, out var c) && c;
            var heat = BalanceLayouter.Heat(state.HeatOf(line.ElementId));
            var color = MediaColor.FromArgb((byte)(lit ? 255 : 46), heat.R, heat.G, heat.B);
            var pts = line.Points.Select(p => new WpfPoint(p.X, p.Y)).ToList();
            if (critical && lit)
                Poly(dc, pts, new Pen(new SolidColorBrush(MediaColor.FromArgb(90, 232, 106, 31)), 12) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
            var pen = new Pen(new SolidColorBrush(color), critical ? 5.2 : 2.6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (missing.Contains(line.ElementId))
                pen.DashStyle = new DashStyle([5, 3], 0);
            Poly(dc, pts, pen);
        }

        foreach (var node in canvas.Nodes)
        {
            var lit = state.IsHighlighted(node.ElementId, vm.Filter);
            dc.PushOpacity(lit ? 1 : 0.18);
            var c = new WpfPoint(node.Center.X, node.Center.Y);
            var mismatch = state.Mismatch.TryGetValue(node.ElementId, out var m) && m;
            var noData = missing.Contains(node.ElementId);
            string? label = null;
            switch (node.Kind)
            {
                case BalanceNodeKind.Source:
                    dc.DrawEllipse(new SolidColorBrush(Rgb(44, 126, 179)), new Pen(Brushes.White, 2), c, 11, 11);
                    label = "ИСТОЧНИК";
                    break;
                case BalanceNodeKind.Branch:
                    dc.DrawEllipse(new SolidColorBrush(Rgb(241, 164, 51)), new Pen(Brushes.White, 1.5), c, 6, 6);
                    break;
                case BalanceNodeKind.Damper:
                {
                    var d = r.Dampers.First(x => x.ElementId == node.ElementId);
                    var angle = state.DamperAngles[d.ElementId];
                    var fill = new SolidColorBrush(mismatch ? Rgb(211, 84, 69) : Rgb(34, 150, 116));
                    dc.PushTransform(new RotateTransform(45, c.X, c.Y));
                    dc.DrawRectangle(fill, new Pen(Brushes.White, 2), new Rect(c.X - 11, c.Y - 11, 22, 22));
                    dc.Pop();
                    // лопатка заслонки повёрнута на угол
                    var a = (angle - 45) * Math.PI / 180;
                    var blade = new Vector(Math.Cos(a), Math.Sin(a)) * 8;
                    dc.DrawLine(new Pen(Brushes.White, 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, c - blade, c + blade);
                    var zeta = DamperCurve.Zeta(angle, d.Rectangular);
                    label = vm.ShowLabels
                        ? $"{d.Number}  {angle}°  ζ={DamperRowViewModel.ZetaFormat(zeta)}  {(zeta * d.Pd).ToString("0.#", Ru)} Па"
                        : $"{d.Number}  {angle}°";
                    break;
                }
                case BalanceNodeKind.Terminal:
                {
                    var p = r.Paths.First(x => x.TerminalId == node.ElementId);
                    dc.DrawRoundedRectangle(new SolidColorBrush(mismatch ? Rgb(211, 84, 69) : Rgb(66, 152, 98)), new Pen(Brushes.White, 1.5), new Rect(c.X - 10, c.Y - 10, 20, 20), 4, 4);
                    var value = p.BasePa + (p.FinalPa - p.BasePa) * vm.Progress;
                    var mis = state.CriticalPa > 1e-9 ? Math.Abs(state.CriticalPa - value) / state.CriticalPa * 100 : 0;
                    label = vm.ShowLabels ? $"ВРУ  {mis.ToString("0.#", Ru)}%" : "ВРУ";
                    break;
                }
                default:
                    if (noData)
                    {
                        dc.DrawEllipse(new SolidColorBrush(Rgb(224, 163, 58)), null, c, 8, 8);
                        label = "нет КМС";
                    }
                    else
                    {
                        dc.DrawEllipse(new SolidColorBrush(Rgb(84, 103, 121)), null, c, 2.5, 2.5);
                    }
                    break;
            }
            if (label is not null)
            {
                var text = Format(label, Regular, 11, Rgb(43, 58, 78), 360);
                // решётки — листья дерева, подпись справа; остальным справа мешают линия и следующий узел — подпись над маркером
                var box = node.Kind == BalanceNodeKind.Terminal
                    ? new Rect(c.X + 14, c.Y - text.Height / 2 - 2, text.Width + 10, text.Height + 4)
                    : new Rect(c.X - 8, c.Y - 16 - text.Height - 4, text.Width + 10, text.Height + 4);
                var border = noData ? Rgb(224, 163, 58) : mismatch ? Rgb(211, 84, 69) : Rgb(190, 200, 212);
                dc.DrawRoundedRectangle(new SolidColorBrush(MediaColor.FromArgb(238, 255, 255, 255)), new Pen(new SolidColorBrush(border), 1), box, 4, 4);
                dc.DrawText(text, new WpfPoint(box.X + 5, box.Y + 2));
            }
            dc.Pop();
        }
    }

    /// <summary>Лист экспорта: шапка, схема (если есть), таблицы по разбивке, диагностика (на первом листе), примечание.</summary>
    public static BitmapSource Sheet(BalanceViewModel vm, BitmapSource? schematic, SheetPage page, int pageNumber, bool allRows = false)
    {
        var r = vm.Result;
        var damperRows = allRows ? r.Dampers.ToList() : r.Dampers.Skip(page.DamperStart).Take(page.DamperCount).ToList();
        var pathRows = allRows ? r.Paths.ToList() : r.Paths.Skip(page.PathStart).Take(page.PathCount).ToList();
        var showDampers = allRows || page.Schematic || page.DamperCount > 0;
        var showPaths = allRows || page.Schematic || page.PathCount > 0;
        var diagnostics = page.Schematic ? r.Diagnostics : [];
        var schemaWidth = schematic is null ? 0 : Math.Min(1800, schematic.Width);
        var schemaHeight = schematic is null ? 0 : schematic.Height * schemaWidth / Math.Max(1, schematic.Width);
        var width = Math.Max(1100, schemaWidth + 56);
        double Block(int rows) => 56 + Math.Max(1, rows) * 25;
        var height = 72 + (page.Schematic ? schemaHeight + 20 : 10)
                     + (showDampers ? Block(damperRows.Count) : 0) + (showDampers && showPaths ? 16 : 0) + (showPaths ? Block(pathRows.Count) : 0)
                     + (diagnostics.Count > 0 ? 30 + diagnostics.Count * 22 : 0) + 44 + 28;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            dc.DrawRectangle(null, new Pen(new SolidColorBrush(Rgb(43, 58, 78)), 1.4), new Rect(10, 10, width - 20, height - 20));
            var title = page.Schematic ? $"Балансировка системы {r.SystemName}" : $"Балансировка системы {r.SystemName} — лист {pageNumber}";
            Text(dc, title, SemiBold, 20, Rgb(26, 36, 51), new WpfPoint(28, 18), width - 56);
            Text(dc, $"Критический путь: {r.CriticalPa.ToString("0.#", Ru)} Па   |   max невязка: {r.MaxMismatch.ToString("0.#", Ru)}%   |   ВРУ: {r.Paths.Count}",
                Regular, 12, Rgb(107, 120, 138), new WpfPoint(28, 46), width - 56);
            var y = 72.0;
            if (page.Schematic && schematic is not null)
            {
                dc.DrawImage(schematic, new Rect((width - schemaWidth) / 2, y, schemaWidth, schemaHeight));
                y += schemaHeight + 20;
            }
            else
            {
                y += 10;
            }
            if (showDampers)
            {
                y = Table(dc, "Дроссели", ["№", "Revit ID", "Ветвь / ВРУ", "Диагр.", "Угол", "КМС", "ΔP", "Невязка", "Статус"],
                    [0.08, 0.09, 0.16, 0.08, 0.08, 0.10, 0.11, 0.10, 0.20], [16, 16, 32, 16, 16, 16, 16, 32, 16],
                    damperRows.Select(d => new[]
                    {
                        d.Number, d.DisplayId.ToString(Ru), d.Branches, d.Curve, $"{d.Angle}°", DamperRowViewModel.ZetaFormat(d.Zeta),
                        d.PressurePa.ToString("0.#", Ru) + " Па", d.MaxMismatch.ToString("0.#", Ru) + "%", d.Status
                    }).ToList(), "Подходящие дроссели не найдены", width, y);
                if (showPaths)
                    y += 16;
            }
            if (showPaths)
            {
                y = Table(dc, "ВРУ / пути", ["ВРУ", "Revit ID", "Расход, м³/ч", "Исходный ΔP", "Итоговый ΔP", "Невязка, %", "Требуется, Па", "Требуется КМС", "Статус"],
                    [0.18, 0.09, 0.10, 0.11, 0.11, 0.09, 0.10, 0.10, 0.12], [28, 14, 14, 14, 14, 14, 14, 14, 28],
                    pathRows.Select(p => new[]
                    {
                        p.Name, p.TerminalDisplayId.ToString(Ru), (p.FlowM3S * 3600).ToString("0.#", Ru), p.BasePa.ToString("0.#", Ru), p.FinalPa.ToString("0.#", Ru),
                        p.Mismatch.ToString("0.#", Ru), p.RequiredPa.ToString("0.#", Ru), p.RequiredZeta is { } z ? z.ToString("0.##", Ru) : "не определено", p.Status
                    }).ToList(), "Пути до ВРУ не построены", width, y);
            }
            if (diagnostics.Count > 0)
            {
                y += 10;
                Text(dc, "Диагностика", SemiBold, 13, Rgb(123, 92, 22), new WpfPoint(28, y), width - 56);
                y += 22;
                foreach (var d in diagnostics)
                {
                    Text(dc, "• " + d.Message, Regular, 11, d.Level == DiagnosticLevel.Error ? Rgb(184, 46, 46) : Rgb(123, 92, 22), new WpfPoint(36, y), width - 72);
                    y += 22;
                }
            }
            dc.DrawLine(new Pen(new SolidColorBrush(Rgb(208, 213, 221)), 1), new WpfPoint(28, height - 52), new WpfPoint(width - 28, height - 52));
            Text(dc, vm.ExportNote, Regular, 11, Rgb(107, 120, 138), new WpfPoint(28, height - 44), width - 56);
        }
        return Bitmap(visual, width, height, 1);
    }

    private static double Table(DrawingContext dc, string caption, string[] header, double[] widths, int[] limits, List<string[]> rows, string empty, double pageWidth, double y)
    {
        Text(dc, caption, SemiBold, 13, Rgb(26, 36, 51), new WpfPoint(28, y), 400);
        y += 26;
        var left = 28.0;
        var tableWidth = pageWidth - 56;
        dc.DrawRectangle(new SolidColorBrush(Rgb(233, 240, 247)), null, new Rect(left, y, tableWidth, 30));
        var x = left;
        for (var i = 0; i < header.Length; i++)
        {
            Text(dc, header[i], SemiBold, 10, Rgb(51, 51, 51), new WpfPoint(x + 6, y + 8), widths[i] * tableWidth - 8);
            x += widths[i] * tableWidth;
        }
        y += 30;
        if (rows.Count == 0)
        {
            Text(dc, empty, Regular, 10, Rgb(107, 120, 138), new WpfPoint(left + 6, y + 6), tableWidth);
            return y + 25;
        }
        for (var r = 0; r < rows.Count; r++)
        {
            if (r % 2 == 1)
                dc.DrawRectangle(new SolidColorBrush(Rgb(247, 249, 252)), null, new Rect(left, y, tableWidth, 25));
            x = left;
            for (var i = 0; i < header.Length; i++)
            {
                var cell = rows[r][i];
                if (cell.Length > limits[i])
                    cell = cell.Substring(0, limits[i] - 1) + "…";
                Text(dc, cell, Regular, 9.5, Rgb(26, 36, 51), new WpfPoint(x + 6, y + 5), widths[i] * tableWidth - 8);
                x += widths[i] * tableWidth;
            }
            y += 25;
        }
        return y;
    }

    private static BitmapSource Bitmap(Visual visual, double width, double height, double scale)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static void Poly(DrawingContext dc, List<WpfPoint> pts, Pen pen)
    {
        if (pts.Count < 2)
            return;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(pts[0], false, false);
            for (var i = 1; i < pts.Count; i++)
                c.LineTo(pts[i], true, true);
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    private static void Text(DrawingContext dc, string text, Typeface face, double size, MediaColor color, WpfPoint at, double maxWidth, int lines = 1) =>
        dc.DrawText(Format(text, face, size, color, maxWidth, lines), at);

    private static FormattedText Format(string text, Typeface face, double size, MediaColor color, double maxWidth, int lines = 1) =>
        new(text, Ru, FlowDirection.LeftToRight, face, size, new SolidColorBrush(color), 1.0)
        {
            MaxTextWidth = Math.Max(20, maxWidth),
            MaxLineCount = lines,
            Trimming = TextTrimming.CharacterEllipsis
        };

    private static MediaColor Rgb(byte r, byte g, byte b) => MediaColor.FromRgb(r, g, b);
}
