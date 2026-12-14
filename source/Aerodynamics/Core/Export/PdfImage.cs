using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Aerodynamics.Core.Export;

/// <summary>
/// PDF 1.4 с одной картинкой на листе A4 альбомной, без сторонних библиотек. Растр сжат без потерь (Flate),
/// размер на листе — по разрешению растра, крупная картинка вписывается в поля 24 pt, мелкая не растягивается (С19).
/// </summary>
public static class PdfImage
{
    private const double PageWidth = 842;
    private const double PageHeight = 595;
    private const double PageMargin = 24;

    /// <param name="rgb">Пиксели по строкам сверху вниз, 3 байта (R, G, B) на пиксель.</param>
    /// <param name="dpi">Разрешение растра: 72/dpi pt на пиксель.</param>
    public static byte[] Write(int widthPx, int heightPx, byte[] rgb, double dpi = 200) => WritePages([(widthPx, heightPx, rgb)], dpi);

    /// <summary>Несколько листов A4 альбомных, по картинке на лист.</summary>
    public static byte[] WritePages(IReadOnlyList<(int Width, int Height, byte[] Rgb)> pages, double dpi = 200)
    {
        if (pages.Count == 0)
            throw new ArgumentException("Нет листов.", nameof(pages));
        foreach (var (w, h, rgb) in pages)
            if (w <= 0 || h <= 0 || rgb.Length != w * h * 3)
                throw new ArgumentException("Размер растра не совпадает с числом пикселей.", nameof(pages));

        using var pdf = new MemoryStream();
        var objectCount = 2 + pages.Count * 3;
        var offsets = new long[objectCount + 1];
        void Ascii(string text)
        {
            var bytes = Encoding.ASCII.GetBytes(text);
            pdf.Write(bytes, 0, bytes.Length);
        }
        void Object(int number, string head, byte[]? stream = null)
        {
            offsets[number] = pdf.Position;
            Ascii($"{number} 0 obj\n{head}\n");
            if (stream is not null)
            {
                Ascii("stream\n");
                pdf.Write(stream, 0, stream.Length);
                Ascii("\nendstream\n");
            }
            Ascii("endobj\n");
        }

        Ascii("%PDF-1.4\n");
        Object(1, "<< /Type /Catalog /Pages 2 0 R >>");
        var kids = string.Join(" ", Enumerable.Range(0, pages.Count).Select(i => $"{3 + i * 3} 0 R"));
        Object(2, $"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>");
        for (var i = 0; i < pages.Count; i++)
        {
            var (widthPx, heightPx, rgb) = pages[i];
            var page = 3 + i * 3;
            var natural = 72 / dpi;
            var fit = Math.Min((PageWidth - 2 * PageMargin) / widthPx, (PageHeight - 2 * PageMargin) / heightPx);
            var s = Math.Min(natural, fit);
            var w = widthPx * s;
            var h = heightPx * s;
            var x = (PageWidth - w) / 2;
            var y = (PageHeight - h) / 2;
            var image = Zlib(rgb);
            var content = Encoding.ASCII.GetBytes($"q {N(w)} 0 0 {N(h)} {N(x)} {N(y)} cm /Im0 Do Q");
            Object(page, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {N(PageWidth)} {N(PageHeight)}] /Resources << /XObject << /Im0 {page + 1} 0 R >> >> /Contents {page + 2} 0 R >>");
            Object(page + 1, $"<< /Type /XObject /Subtype /Image /Width {widthPx} /Height {heightPx} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {image.Length} >>", image);
            Object(page + 2, $"<< /Length {content.Length} >>", content);
        }

        var xref = pdf.Position;
        Ascii($"xref\n0 {objectCount + 1}\n0000000000 65535 f \n");
        for (var i = 1; i <= objectCount; i++)
            Ascii($"{offsets[i]:D10} 00000 n \n");
        Ascii($"trailer\n<< /Size {objectCount + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return pdf.ToArray();
    }

    /// <summary>Поток zlib (RFC 1950): заголовок, Deflate, контрольная сумма Adler-32.</summary>
    private static byte[] Zlib(byte[] data)
    {
        using var output = new MemoryStream();
        output.WriteByte(0x78);
        output.WriteByte(0x9C);
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(data, 0, data.Length);
        uint a = 1, b = 0;
        foreach (var value in data)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }
        var adler = (b << 16) | a;
        output.WriteByte((byte)(adler >> 24));
        output.WriteByte((byte)(adler >> 16));
        output.WriteByte((byte)(adler >> 8));
        output.WriteByte((byte)adler);
        return output.ToArray();
    }

    private static string N(double value) => Math.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture);
}
