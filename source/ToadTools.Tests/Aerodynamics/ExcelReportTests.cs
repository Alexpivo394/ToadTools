using Aerodynamics.Core.Export;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Physics;
using ClosedXML.Excel;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class ExcelReportTests
{
    [Test]
    public void Save_WritesNumericCellsAndHeader()
    {
        var net = NetworkBuilder.Build(Systems.SupplyTee().Build(), new NetworkDiagnostics());
        var r = new SystemCalculator(AirProperties.Default, "по умолчанию", (_, _) => null).Calculate("П1", net);
        var path = Path.Combine(Path.GetTempPath(), $"aero-{Guid.NewGuid():N}.xlsx");
        try
        {
            ExcelReport.Save(path, r, r.Groups[0], null, 10);
            using var book = new XLWorkbook(path);
            book.Worksheets.Select(w => w.Name).ShouldBe(["Сводка", "Основное направление", "Цепочки", "Недостающие данные"]);

            var summary = book.Worksheet("Сводка");
            var texts = summary.CellsUsed().Select(c => c.GetFormattedString()).ToList();
            texts.ShouldContain(t => t.Contains("20 °C"));
            texts.ShouldContain(t => t.Contains("1,204"));
            var total = summary.CellsUsed().First(c => c.GetString() == "Суммарная магистраль").CellRight();
            total.DataType.ShouldBe(XLDataType.Number);
            total.GetDouble().ShouldBe(Math.Round(r.Groups[0].TotalPa, 1, MidpointRounding.AwayFromZero), 1e-9);

            var main = book.Worksheet("Основное направление");
            main.Cell(1, 1).GetString().ShouldBe("N");
            var last = main.LastRowUsed()!;
            last.Cell(1).GetString().ShouldBe("Итого по основной магистрали:");
            last.Cell(11).DataType.ShouldBe(XLDataType.Number);
            main.Column(4).CellsUsed().Skip(1).Where(c => c.Style.NumberFormat.Format == "0").ShouldNotBeEmpty();
            main.Cell(2, 1).GetString().ShouldBe("Уч.№1");
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>PNG 1×1, белый пиксель.</summary>
    private static readonly byte[] TinyPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4//8/AAX+Av4N70a4AAAAAElFTkSuQmCC");

    [Test]
    public void Save_WithSchematic_AddsPictureSheet()
    {
        var net = NetworkBuilder.Build(Systems.SupplyTee().Build(), new NetworkDiagnostics());
        var r = new SystemCalculator(AirProperties.Default, "по умолчанию", (_, _) => null).Calculate("П1", net);
        var path = Path.Combine(Path.GetTempPath(), $"aero-{Guid.NewGuid():N}.xlsx");
        try
        {
            ExcelReport.Save(path, r, r.Groups[0], null, 10, TinyPng);
            using var book = new XLWorkbook(path);
            book.Worksheets.Select(w => w.Name).ShouldBe(["Сводка", "Основное направление", "Цепочки", "Схема", "Недостающие данные"]);
            var sheet = book.Worksheet("Схема");
            sheet.Pictures.Count.ShouldBe(1);
            sheet.Cell(1, 1).GetString().ShouldBe("Аэродинамика: П1 — схема");
        }
        finally
        {
            File.Delete(path);
        }
    }
}
