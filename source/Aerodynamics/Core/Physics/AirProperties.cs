namespace Aerodynamics.Core.Physics;

/// <summary>Свойства воздуха при заданной температуре и нормальном атмосферном давлении.</summary>
/// <param name="TemperatureC">Температура воздуха, °C.</param>
/// <param name="Density">Плотность, кг/м³.</param>
/// <param name="Viscosity">Динамическая вязкость, Па·с.</param>
public sealed record AirProperties(double TemperatureC, double Density, double Viscosity)
{
    public const double MinTemperatureC = -50;
    public const double MaxTemperatureC = 150;

    private const double AtmosphericPressurePa = 101325;
    private const double GasConstant = 287.05;
    private const double Kelvin = 273.15;
    private const double SutherlandMu0 = 1.716e-5;
    private const double SutherlandS = 110.4;

    /// <summary>Воздух при 20 °C.</summary>
    public static AirProperties Default { get; } = FromTemperature(20);

    /// <summary>Плотность по уравнению состояния идеального газа, вязкость по формуле Сазерленда.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Температура вне −50…+150 °C.</exception>
    public static AirProperties FromTemperature(double celsius)
    {
        if (double.IsNaN(celsius) || celsius < MinTemperatureC || celsius > MaxTemperatureC)
            throw new ArgumentOutOfRangeException(nameof(celsius), celsius, $"Температура воздуха должна быть от {MinTemperatureC} до {MaxTemperatureC} °C.");

        var t = celsius + Kelvin;
        var density = AtmosphericPressurePa / (GasConstant * t);
        var viscosity = SutherlandMu0 * Math.Pow(t / Kelvin, 1.5) * (Kelvin + SutherlandS) / (t + SutherlandS);
        return new AirProperties(celsius, density, viscosity);
    }
}
