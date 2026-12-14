using Aerodynamics.Core.Physics;
using Shouldly;

namespace ToadTools.Tests.Aerodynamics;

public sealed class DuctFrictionTests
{
    [Test]
    public void Turbulent_SwameeJain()
    {
        // D200, v = 5 м/с, L = 10 м, ε = 0,1 мм, 20 °C
        var air = AirProperties.FromTemperature(20);
        DuctFriction.Reynolds(5, 0.2, air).ShouldBe(66404, 1);
        DuctFriction.Lambda(66404, 0.0001, 0.2).ShouldBe(0.02162, 0.00001);
        DuctFriction.PressureLossPa(5, 0.2, 10, 0.0001, air).ShouldBe(16.269, 0.001);
    }

    [Test]
    public void Laminar_64OverRe() => DuctFriction.Lambda(663, 0.0001, 0.01).ShouldBe(64.0 / 663, 1e-9);

    [Test]
    public void ZeroRe_ZeroLambda() => DuctFriction.Lambda(0, 0.0001, 0.2).ShouldBe(0);

    [Test]
    [Arguments(0.0, 0.2, 10.0, 0.0001)]
    [Arguments(5.0, 0.0, 10.0, 0.0001)]
    [Arguments(5.0, 0.2, 0.0, 0.0001)]
    [Arguments(5.0, 0.2, 10.0, 0.0)]
    public void ZeroInputs_GiveZeroLoss(double v, double dh, double length, double roughness) =>
        DuctFriction.PressureLossPa(v, dh, length, roughness, AirProperties.Default).ShouldBe(0);
}
