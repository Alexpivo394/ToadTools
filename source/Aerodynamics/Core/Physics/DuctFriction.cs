namespace Aerodynamics.Core.Physics;

/// <summary>Потери на трение по Дарси–Вейсбаху: λ по Свами–Джейну, в ламинарном режиме 64/Re.</summary>
public static class DuctFriction
{
    public const string MethodName = "Дарси-Вейсбах";
    private const double LaminarLimit = 2300;

    /// <summary>Число Рейнольдса; 0, если скорость, диаметр или плотность не положительны.</summary>
    public static double Reynolds(double velocity, double dh, AirProperties air) =>
        velocity <= 0 || dh <= 0 || air.Density <= 0 ? 0 : air.Density * velocity * dh / air.Viscosity;

    /// <summary>Коэффициент трения λ.</summary>
    public static double Lambda(double re, double roughness, double dh)
    {
        if (re <= 1e-9)
            return 0;
        if (re < LaminarLimit)
            return 64 / re;
        var argument = roughness / (3.7 * dh) + 5.74 / Math.Pow(re, 0.9);
        if (argument <= 0)
            return 0.02;
        var log = Math.Log10(argument);
        return Math.Abs(log) < 1e-12 ? 0.02 : 0.25 / (log * log);
    }

    /// <summary>Потери на трение, Па; 0, если длина, диаметр, скорость или шероховатость не положительны.</summary>
    public static double PressureLossPa(double velocity, double dh, double length, double roughness, AirProperties air)
    {
        if (length <= 0 || dh <= 0 || velocity <= 0 || roughness <= 0)
            return 0;
        var lambda = Lambda(Reynolds(velocity, dh, air), roughness, dh);
        return Math.Max(0, lambda * (length / dh) * air.Density * velocity * velocity / 2);
    }
}
