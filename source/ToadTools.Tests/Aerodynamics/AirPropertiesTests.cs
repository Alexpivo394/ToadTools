using Aerodynamics.Core.Physics;
using Shouldly;

namespace ToadTools.Tests.Aerodynamics;

public sealed class AirPropertiesTests
{
    [Test]
    [Arguments(-20.0, 1.3944, 1.6153e-5)]
    [Arguments(20.0, 1.2041, 1.8133e-5)]
    [Arguments(60.0, 1.0595, 1.9987e-5)]
    public void FromTemperature_GivesDensityAndViscosity(double t, double rho, double mu)
    {
        var air = AirProperties.FromTemperature(t);
        air.TemperatureC.ShouldBe(t);
        air.Density.ShouldBe(rho, 0.0001);
        air.Viscosity.ShouldBe(mu, 0.0001e-5);
    }

    [Test]
    [Arguments(-51.0)]
    [Arguments(151.0)]
    public void FromTemperature_OutOfRange_Throws(double t) =>
        Should.Throw<ArgumentOutOfRangeException>(() => AirProperties.FromTemperature(t));

    [Test]
    public void Default_Is20C() => AirProperties.Default.TemperatureC.ShouldBe(20);
}
