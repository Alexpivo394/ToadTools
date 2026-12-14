using Aerodynamics.Core.Model;
using Aerodynamics.Core.Results;
using Shouldly;

namespace ToadTools.Tests.Aerodynamics;

public sealed class ReportTextTests
{
    [Test]
    public void TypeText_Fitting_PrefixesKind() =>
        ReportText.TypeText(new AirElement { Kind = AirElementKind.Fitting, FittingKindText = "Тройник", TypeName = "Стандартное" }).ShouldBe("Тройник · Стандартное");

    [Test]
    public void TypeText_Segment_HasNumber() =>
        ReportText.TypeText(new AirElement { Kind = AirElementKind.Duct, TypeName = "Воздуховод", SourceElementId = 5, SegmentIndex = 1, SegmentCount = 3 }).ShouldBe("Воздуховод [уч.2/3]");

    [Test]
    public void Loss_SmallValue_TwoDigits() => ReportText.Loss(0.04).ShouldBe("0,04");
}
