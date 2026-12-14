using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Aerodynamics.Core.Schematic;
using FormattedText = System.Windows.Media.FormattedText;
using MediaColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;

namespace Aerodynamics.Views.Schematic;

/// <summary>
/// Растр схемы по раскладке (04 §5–6) с исправлениями: компас по проекции (С1), цветная точка фасонной части (С13),
/// диагональ клапана по трассе (С14), круглый номерок (С5), без номеров участков — цвет участка 1 (С21).
/// </summary>
public static class SchematicRenderer
{
    private static readonly Typeface Regular = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Medium = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    private static readonly Typeface SemiBold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Bold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private static readonly MediaColor Text = Hex(0xFF1A2433);
    private static readonly MediaColor Muted = Hex(0xFF6B788A);
    private static readonly MediaColor SoftWhite = Hex(0xF2FFFFFF);
    private static readonly MediaColor Accent = Hex(0xFF1F6FB5);
    private static readonly MediaColor AccentSoft = Hex(0x281F6FB5);
    private static readonly MediaColor Card = Hex(0xF0FFFFFF);
    private static readonly MediaColor CardBorder = Hex(0x559AA8B8);
    private static readonly MediaColor Shadow = Hex(0x28182838);
    private static readonly MediaColor GridDot = Hex(0x225A7088);
    private static readonly MediaColor Compass = Hex(0xFF7A889A);

    /// <param name="scale">Множитель растра: 1 — экран (96 dpi), 200/96 — для PDF.</param>
    public static BitmapSource Render(SchematicLayout l, double scale = 1.0)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            if (Math.Abs(scale - 1) > 1e-9)
                dc.PushTransform(new ScaleTransform(scale, scale));
            Draw(dc, l);
            if (Math.Abs(scale - 1) > 1e-9)
                dc.Pop();
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(l.Width * scale), (int)Math.Ceiling(l.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    public static byte[] Png(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Пиксели RGB по строкам (фон непрозрачный, альфа отбрасывается).</summary>
    public static byte[] Rgb(BitmapSource bitmap)
    {
        var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Rgb24, null, 0);
        var stride = converted.PixelWidth * 3;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    private static void Draw(DrawingContext dc, SchematicLayout l)
    {
        Background(dc, l.Width, l.Height);
        Header(dc, l);
        CompassRose(dc, l.Width);

        if (l.Message is not null)
        {
            RoundedCard(dc, new Rect(l.Footer.X, l.Footer.Y, l.Footer.Width, l.Footer.Height));
            DrawText(dc, l.Message, Medium, 12, Text, new WpfPoint(l.Footer.X + 16, l.Footer.Y + 18), l.Footer.Width - 24);
            return;
        }

        var main = l.Lines.Where(x => !x.IsBranch).ToList();
        foreach (var line in main)
            Stroke(dc, Points(line), WithAlpha(SectionColor(l, line.Node.Section), 48), line.Node.IsFlexDuct ? 7 : 8.5);
        foreach (var line in l.Lines)
        {
            var color = SectionColor(l, line.Node.Section);
            if (line.IsBranch)
            {
                var pen = new Pen(new SolidColorBrush(WithAlpha(color, 200)), 1.8) { DashStyle = new DashStyle([4, 3], 0), StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                Polyline(dc, line.Points.Select(P).ToList(), pen);
                continue;
            }
            var thickness = line.Node.IsFlexDuct ? 2.6 : 3.0;
            var pts = Points(line);
            Stroke(dc, pts, WithAlpha(Colors.White, 160), thickness + 2.4);
            Stroke(dc, pts, color, thickness);
        }
        foreach (var line in main)
            Symbol(dc, line, SectionColor(l, line.Node.Section));
        foreach (var badge in l.Badges)
            BadgeCircle(dc, badge, SectionColor(l, badge.Section));
        Sparkline(dc, l);
        Footer(dc, l);
    }

    private static void Background(DrawingContext dc, double w, double h)
    {
        var bg = new LinearGradientBrush(new GradientStopCollection
        {
            new(Hex(0xFFF8FAFD), 0), new(Hex(0xFFEEF3F9), 0.55), new(Hex(0xFFE4EBF4), 1)
        }, new WpfPoint(0, 0), new WpfPoint(1, 1));
        dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));
        var dot = new SolidColorBrush(GridDot);
        for (var x = 20.0; x < w; x += 28)
        for (var y = 52.0; y < h - 20; y += 28)
            dc.DrawEllipse(dot, null, new WpfPoint(x, y), 1.05, 1.05);
        var glare = new LinearGradientBrush(MediaColor.FromArgb(85, 255, 255, 255), MediaColor.FromArgb(0, 255, 255, 255), new WpfPoint(0, 0), new WpfPoint(0, 0.22));
        dc.DrawRectangle(glare, null, new Rect(0, 0, w, h * 0.35));
    }

    private static void Header(DrawingContext dc, SchematicLayout l)
    {
        var band = new LinearGradientBrush(Hex(0xF5FFFFFF), Hex(0xB8F0F4FA), 0);
        dc.DrawRectangle(band, null, new Rect(0, 0, l.Width, 52));
        dc.DrawRectangle(new SolidColorBrush(Accent), null, new Rect(0, 0, 4, 52));
        dc.DrawRectangle(new SolidColorBrush(AccentSoft), null, new Rect(4, 50, l.Width - 4, 2));
        DrawText(dc, l.Title, SemiBold, 15, Text, new WpfPoint(40, 8), l.Width - 160);
        DrawText(dc, l.Subtitle, Medium, 11, Muted, new WpfPoint(40, 28), l.Width - 160);
    }

    /// <summary>Компас: лучи X и Y — как оси в проекции (X вправо-вверх, Y влево-вверх), Z вверх (С1).</summary>
    private static void CompassRose(DrawingContext dc, double w)
    {
        var c = new WpfPoint(w - 58, 30);
        dc.DrawEllipse(new SolidColorBrush(Card), new Pen(new SolidColorBrush(CardBorder), 1), c, 22, 22);
        var cos = Math.Sqrt(3) / 2;
        var x = new WpfPoint(c.X + 16 * cos, c.Y - 16 * 0.5);
        var y = new WpfPoint(c.X - 16 * cos, c.Y - 16 * 0.5);
        var z = new WpfPoint(c.X, c.Y - 16);
        var compassPen = new Pen(new SolidColorBrush(Compass), 1.35) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawLine(compassPen, c, x);
        dc.DrawLine(compassPen, c, y);
        dc.DrawLine(new Pen(new SolidColorBrush(Accent), 1.6) { EndLineCap = PenLineCap.Triangle }, c, z);
        DrawText(dc, "Z", Bold, 8, Accent, new WpfPoint(z.X + 3, z.Y - 6), 20);
        DrawText(dc, "X", SemiBold, 8, Compass, new WpfPoint(x.X + 1, x.Y - 8), 20);
        DrawText(dc, "Y", SemiBold, 8, Compass, new WpfPoint(y.X - 8, y.Y - 8), 20);
    }

    private static void Symbol(DrawingContext dc, Polyline line, MediaColor color)
    {
        var c = P(line.SymbolCenter);
        var t = Normalize(new Vector(line.Tangent.X, line.Tangent.Y));
        var n = new Vector(-t.Y, t.X);
        var pen = new Pen(new SolidColorBrush(color), 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var shadow = new SolidColorBrush(Shadow);
        switch (line.Node.Symbol)
        {
            case SymbolKind.Dot:
                // С13: точка залита цветом участка, белое кольцо
                dc.DrawEllipse(shadow, null, c + new Vector(0.8, 1.0), 5.2, 5.2);
                dc.DrawEllipse(new SolidColorBrush(color), new Pen(new SolidColorBrush(SoftWhite), 1.6), c, 5.06, 5.06);
                break;
            case SymbolKind.Transition:
            {
                var d = line.Node.TipAlongPath ? t : -t;
                var tip = c + d * 11.661;
                var b1 = c - d * 7.774 + n * 8.671;
                var b2 = c - d * 7.774 - n * 8.671;
                dc.DrawGeometry(shadow, null, Polygon(tip + new Vector(1.1, 1.3), b1 + new Vector(1.1, 1.3), b2 + new Vector(1.1, 1.3)));
                var fill = new LinearGradientBrush(Colors.White, Hex(0xFFF0F4F8), 45);
                dc.DrawGeometry(fill, pen, Polygon(tip, b1, b2));
                break;
            }
            case SymbolKind.Accessory:
            {
                dc.DrawEllipse(shadow, null, c + new Vector(0.9, 1.1), 9.8, 9.8);
                var fill = new RadialGradientBrush(Colors.White, Hex(0xFFECF1F7)) { GradientOrigin = new WpfPoint(0.35, 0.3), RadiusX = 0.7, RadiusY = 0.7 };
                dc.DrawEllipse(fill, pen, c, 9.2, 9.2);
                // С14: диагональ под 45° к трассе
                var diag = Normalize(t + n) * 7.176 * Math.Sqrt(2);
                dc.DrawLine(new Pen(new SolidColorBrush(color), 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, c - diag, c + diag);
                break;
            }
            case SymbolKind.Equipment:
            {
                var a = t * 10.35;
                var b = n * 8.05;
                Geometry Box(Vector shift, double k) => Polygon(c + shift - a * k - b * k, c + shift + a * k - b * k, c + shift + a * k + b * k, c + shift - a * k + b * k);
                dc.DrawGeometry(shadow, null, Box(new Vector(1.0, 1.2), 1));
                var fill = new LinearGradientBrush(new GradientStopCollection { new(Colors.White, 0), new(Hex(0xFFEEF3F8), 0.55), new(Lighten(color, 0.55), 1) }, 45);
                dc.DrawGeometry(fill, pen, Box(default, 1));
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(color), 1.2), Box(default, 0.35));
                break;
            }
            case SymbolKind.AirTerminal:
            {
                var face = t.Length < 1e-9 ? new Vector(0, 1) : t;
                var across = new Vector(-face.Y, face.X) * 12.65;
                dc.DrawLine(new Pen(shadow, 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, c - across + new Vector(0.8, 1), c + across + new Vector(0.8, 1));
                dc.DrawLine(new Pen(new SolidColorBrush(color), 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, c - across, c + across);
                var arrow = line.Node.AirLeavesSystem ? face : -face;
                var start = line.Node.AirLeavesSystem ? c : c + face * 17.25;
                var end = start + arrow * 17.25;
                dc.DrawLine(pen, start, end);
                var side = new Vector(-arrow.Y, arrow.X) * 4;
                dc.DrawGeometry(new SolidColorBrush(color), pen, Polygon(end, end - arrow * 8 + side, end - arrow * 8 - side));
                break;
            }
        }
    }

    private static void BadgeCircle(DrawingContext dc, Badge badge, MediaColor color)
    {
        var c = P(badge.Center);
        var r = badge.Diameter / 2;
        dc.DrawEllipse(new SolidColorBrush(Shadow), null, c + new Vector(1, 1.4), r, r);
        var fill = new RadialGradientBrush(new GradientStopCollection { new(Lighten(color, 0.22), 0), new(color, 0.75), new(Darken(color, 0.12), 1) })
        {
            GradientOrigin = new WpfPoint(0.32, 0.28), RadiusX = 0.85, RadiusY = 0.85
        };
        dc.DrawEllipse(fill, new Pen(new SolidColorBrush(SoftWhite), 1.3), c, r - 0.5, r - 0.5);
        var text = Format(badge.Text, Bold, 11, SoftWhite, badge.Diameter);
        dc.DrawText(text, new WpfPoint(c.X - text.Width / 2, c.Y - text.Height / 2 - 0.5));
    }

    private static void Sparkline(DrawingContext dc, SchematicLayout l)
    {
        var profile = l.Profile;
        if (profile.Count < 2)
            return;
        var r = new Rect(l.Sparkline.X, l.Sparkline.Y, l.Sparkline.Width, l.Sparkline.Height);
        RoundedCard(dc, r);
        DrawText(dc, "ΔP вдоль трассы · точки = начало участка", SemiBold, 11, Text, new WpfPoint(r.Left + 14, r.Top + 8), r.Width - 140);
        var total = Format(Pa(profile[^1].CumulativePa), SemiBold, 11, Accent, 200);
        dc.DrawText(total, new WpfPoint(r.Right - 14 - total.Width, r.Top + 8));
        var area = new Rect(r.Left + 16, r.Top + 28, r.Width - 32, r.Height - 52);
        if (area.Width < 20 || area.Height < 12)
            return;
        dc.DrawLine(new Pen(new SolidColorBrush(CardBorder), 1), area.BottomLeft, area.BottomRight);
        var max = Math.Max(1e-9, profile.Max(p => p.CumulativePa));
        var pts = profile.Select((p, i) => new WpfPoint(area.Left + area.Width * i / (profile.Count - 1), area.Bottom - area.Height * p.CumulativePa / max)).ToList();
        var fillGeometry = new StreamGeometry();
        using (var g = fillGeometry.Open())
        {
            g.BeginFigure(new WpfPoint(pts[0].X, area.Bottom), true, true);
            foreach (var p in pts)
                g.LineTo(p, true, false);
            g.LineTo(new WpfPoint(pts[^1].X, area.Bottom), true, false);
        }
        dc.DrawGeometry(new LinearGradientBrush(WithAlpha(Accent, 85), WithAlpha(Accent, 16), 90), null, fillGeometry);
        Polyline(dc, pts, new Pen(new SolidColorBrush(Accent), 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
        for (var i = 0; i < profile.Count; i++)
        {
            var p = profile[i];
            if (!p.Boundary)
                continue;
            var color = p.Section > 0 ? SectionColor(l, p.Section) : Accent;
            dc.DrawEllipse(new SolidColorBrush(SoftWhite), new Pen(new SolidColorBrush(color), 1.6), pts[i], 4, 4);
            var label = Format(p.Label, Bold, 10, color, 48);
            dc.DrawText(label, new WpfPoint(pts[i].X - label.Width / 2, area.Bottom + 4));
            if (p.CumulativePa > 1e-6 || i == profile.Count - 1)
            {
                var value = Format(p.CumulativePa.ToString("0.#", CultureInfo.GetCultureInfo("ru-RU")), Medium, 9, Muted, 56);
                dc.DrawText(value, new WpfPoint(pts[i].X - value.Width / 2, Math.Max(area.Top - 2, pts[i].Y - 6 - value.Height)));
            }
        }
    }

    private static void Footer(DrawingContext dc, SchematicLayout l)
    {
        var r = new Rect(l.Footer.X, l.Footer.Y, l.Footer.Width, l.Footer.Height);
        RoundedCard(dc, r);
        string Part(string line, int i)
        {
            var parts = line.Split('|');
            return parts.Length > i && !string.IsNullOrWhiteSpace(parts[i]) ? parts[i] : "—";
        }
        var cw = (r.Width - 28) / 2;
        var left = r.Left + 16;
        var right = left + cw + 8;
        DrawText(dc, "Магистраль", Medium, 10, Muted, new WpfPoint(left, r.Top + 12), cw);
        DrawText(dc, Part(l.FooterLine1, 0), SemiBold, 14, Text, new WpfPoint(left, r.Top + 30), cw);
        var percent = Part(l.FooterLine1, 1);
        DrawText(dc, percent == "—" ? "С запасом" : $"С запасом · {percent}", Medium, 10, Muted, new WpfPoint(right, r.Top + 12), cw);
        DrawText(dc, Part(l.FooterLine2, 0), SemiBold, 14, Text, new WpfPoint(right, r.Top + 30), cw);
        DrawText(dc, Part(l.FooterLine2, 1), Medium, 10, Muted, new WpfPoint(right, r.Top + 50), cw);
    }

    private static void RoundedCard(DrawingContext dc, Rect r)
    {
        dc.DrawRoundedRectangle(new SolidColorBrush(Shadow), null, new Rect(r.X + 2, r.Y + 3, r.Width, r.Height), 10, 10);
        dc.DrawRoundedRectangle(new SolidColorBrush(Card), new Pen(new SolidColorBrush(CardBorder), 1), r, 10, 10);
        var glare = new LinearGradientBrush(MediaColor.FromArgb(102, 255, 255, 255), MediaColor.FromArgb(0, 255, 255, 255), 90);
        dc.DrawRoundedRectangle(glare, null, new Rect(r.X + 1, r.Y + 1, Math.Max(0, r.Width - 2), Math.Min(18, r.Height * 0.35)), 9, 9);
    }

    /// <summary>Линия ломаной; гибкий воздуховод — зигзагом по нормали ±4,2 px через 4,5 px.</summary>
    private static List<WpfPoint> Points(Polyline line)
    {
        var pts = line.Points.Select(P).ToList();
        return line.Node.IsFlexDuct ? Zigzag(pts) : pts;
    }

    private static List<WpfPoint> Zigzag(List<WpfPoint> pts)
    {
        var result = new List<WpfPoint> { pts[0] };
        var carry = 0.0;
        var sign = 1;
        for (var i = 1; i < pts.Count; i++)
        {
            var seg = pts[i] - pts[i - 1];
            var len = seg.Length;
            if (len < 1e-9)
                continue;
            var dir = seg / len;
            var normal = new Vector(-dir.Y, dir.X);
            var at = 4.5 - carry;
            while (at < len)
            {
                result.Add(pts[i - 1] + dir * at + normal * 4.2 * sign);
                sign = -sign;
                at += 4.5;
            }
            carry = len - (at - 4.5);
        }
        result.Add(pts[^1]);
        return result;
    }

    private static void Stroke(DrawingContext dc, List<WpfPoint> pts, MediaColor color, double thickness) =>
        Polyline(dc, pts, new Pen(new SolidColorBrush(color), thickness) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

    private static void Polyline(DrawingContext dc, List<WpfPoint> pts, Pen pen)
    {
        if (pts.Count < 2)
            return;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(pts[0], false, false);
            for (var i = 1; i < pts.Count; i++)
                g.LineTo(pts[i], true, true);
        }
        geometry.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }

    private static Geometry Polygon(params WpfPoint[] pts)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(pts[0], true, true);
            for (var i = 1; i < pts.Length; i++)
                g.LineTo(pts[i], true, true);
        }
        geometry.Freeze();
        return geometry;
    }

    private static void DrawText(DrawingContext dc, string text, Typeface face, double size, MediaColor color, WpfPoint at, double maxWidth)
    {
        if (string.IsNullOrEmpty(text))
            return;
        dc.DrawText(Format(text, face, size, color, maxWidth), at);
    }

    private static FormattedText Format(string text, Typeface face, double size, MediaColor color, double maxWidth) =>
        new(text, CultureInfo.GetCultureInfo("ru-RU"), FlowDirection.LeftToRight, face, size, new SolidColorBrush(color), 1.0)
        {
            MaxTextWidth = Math.Max(20, maxWidth),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis
        };

    private static string Pa(double value) => Core.Results.ReportText.Pa(value);

    /// <summary>С21: без номеров участков все линии цвета участка 1.</summary>
    private static MediaColor SectionColor(SchematicLayout l, int section)
    {
        var c = SchematicPalette.Section(l.HasSections ? section : 1);
        return MediaColor.FromRgb(c.R, c.G, c.B);
    }

    private static WpfPoint P(Point2 p) => new(p.X, p.Y);

    private static Vector Normalize(Vector v) => v.Length < 1e-9 ? new Vector(1, 0) : v / v.Length;

    private static MediaColor WithAlpha(MediaColor c, byte a) => MediaColor.FromArgb(a, c.R, c.G, c.B);

    private static MediaColor Lighten(MediaColor c, double a) =>
        MediaColor.FromRgb((byte)(c.R + (255 - c.R) * a), (byte)(c.G + (255 - c.G) * a), (byte)(c.B + (255 - c.B) * a));

    private static MediaColor Darken(MediaColor c, double a) => MediaColor.FromRgb((byte)(c.R * (1 - a)), (byte)(c.G * (1 - a)), (byte)(c.B * (1 - a)));

    private static MediaColor Hex(uint argb) => MediaColor.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
}
