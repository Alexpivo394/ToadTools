using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Aerodynamics.Core.Export;
using Shouldly;

namespace ToadTools.Tests.Aerodynamics;

public sealed class PdfImageTests
{
    private static byte[] Pixels(int w, int h) => Enumerable.Range(0, w * h * 3).Select(i => (byte)(i * 7 % 251)).ToArray();

    private static string Text(byte[] pdf) => Encoding.GetEncoding(28591).GetString(pdf);

    [Test]
    public void Pdf_HasFlateImageAndValidXref()
    {
        var pdf = PdfImage.Write(40, 20, Pixels(40, 20));
        var text = Text(pdf);
        text.ShouldStartWith("%PDF-1.4");
        text.ShouldContain("/Filter /FlateDecode");
        text.ShouldContain("/MediaBox [0 0 842 595]");
        text.TrimEnd().ShouldEndWith("%%EOF");
        var startxref = int.Parse(Regex.Match(text, @"startxref\s+(\d+)").Groups[1].Value);
        text.Substring(startxref, 4).ShouldBe("xref");
        var offsets = Regex.Matches(text.Substring(startxref), @"(\d{10}) 00000 n").Cast<Match>().Select(m => int.Parse(m.Groups[1].Value)).ToList();
        offsets.Count.ShouldBe(5);
        for (var i = 0; i < offsets.Count; i++)
            text.Substring(offsets[i]).ShouldStartWith($"{i + 1} 0 obj");
    }

    [Test]
    public void Pdf_SmallImage_NotUpscaled()
    {
        // 100×50 px при 200 dpi = 36×18 pt — по центру A4 альбомной
        var text = Text(PdfImage.Write(100, 50, Pixels(100, 50)));
        text.ShouldContain("q 36 0 0 18 403 288.5 cm /Im0 Do Q");
    }

    [Test]
    public void Pdf_LargeImage_FitsA4()
    {
        var text = Text(PdfImage.Write(4000, 2000, Pixels(4000, 2000)));
        text.ShouldContain("q 794 0 0 397 24 99 cm /Im0 Do Q");
    }

    [Test]
    public void Pdf_RoundTripsPixels()
    {
        var pixels = Pixels(30, 10);
        var pdf = PdfImage.Write(30, 10, pixels);
        var text = Text(pdf);
        var length = int.Parse(Regex.Match(text, @"/FlateDecode /Length (\d+)").Groups[1].Value);
        var start = text.IndexOf("stream\n", text.IndexOf("/FlateDecode", StringComparison.Ordinal), StringComparison.Ordinal) + "stream\n".Length;
        // zlib: 2 байта заголовка, затем Deflate
        using var zlib = new DeflateStream(new MemoryStream(pdf, start + 2, length - 2), CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        output.ToArray().ShouldBe(pixels);
    }

    [Test]
    public void Pdf_MultiPage_ValidXref()
    {
        var pdf = PdfImage.WritePages([(20, 10, Pixels(20, 10)), (30, 10, Pixels(30, 10)), (10, 10, Pixels(10, 10))]);
        var text = Text(pdf);
        text.ShouldContain("/Count 3");
        var startxref = int.Parse(Regex.Match(text, @"startxref\s+(\d+)").Groups[1].Value);
        var offsets = Regex.Matches(text.Substring(startxref), @"(\d{10}) 00000 n").Cast<Match>().Select(m => int.Parse(m.Groups[1].Value)).ToList();
        offsets.Count.ShouldBe(11);
        for (var i = 0; i < offsets.Count; i++)
            text.Substring(offsets[i]).ShouldStartWith($"{i + 1} 0 obj");
        Regex.Matches(text, "/Type /Page /Parent").Count.ShouldBe(3);
    }
}
