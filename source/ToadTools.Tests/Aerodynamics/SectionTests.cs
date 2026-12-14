using Aerodynamics.Core.Model;
using Shouldly;

namespace ToadTools.Tests.Aerodynamics;

public sealed class SectionTests
{
    [Test]
    public void Round_D200()
    {
        var s = Section.Round(0.2);
        s.Area.ShouldBe(0.031416, 0.000001);
        s.HydraulicDiameter.ShouldBe(0.2, 1e-12);
        s.Perimeter.ShouldBe(Math.PI * 0.2, 1e-12);
    }

    [Test]
    public void Rectangular_400x200() => Section.Rectangular(0.4, 0.2).HydraulicDiameter.ShouldBe(0.2667, 0.0001);

    [Test]
    public void Oval_400x200_Ramanujan()
    {
        var s = Section.Oval(0.4, 0.2);
        s.Area.ShouldBe(0.062832, 0.000001);
        s.Perimeter.ShouldBe(0.96884, 0.00001);
        s.HydraulicDiameter.ShouldBe(0.27710, 0.0001);
    }

    [Test]
    public void Unknown_IsZero() => Section.None.Area.ShouldBe(0);

    [Test]
    public void Vector_AngleTo_Degrees() =>
        new Vector3(1, 0, 0).AngleTo(new Vector3(0, 2, 0)).ShouldBe(90, 1e-9);
}
