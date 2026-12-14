namespace Aerodynamics.Core.Fittings;

/// <summary>
/// Оцифровка диаграмм И. Е. Идельчика («Справочник по гидравлическим сопротивлениям», 3-е изд., 1992).
/// Таблицы одномерные, интерполяция линейная, за краями — крайнее значение.
/// </summary>
public static class IdelchikTables
{
    private static readonly double[] RelativeRadii = [0.5, 0.6, 0.7, 0.8, 0.9, 1.0, 1.25, 1.5, 2.0, 2.5, 3.0, 4.0, 6.0, 8.0, 10.0];
    private static readonly double[] A1 = [1.18, 0.77, 0.51, 0.37, 0.28, 0.21, 0.16, 0.14, 0.12, 0.11, 0.10, 0.09, 0.08, 0.08, 0.08];
    private static readonly double[] ElbowAngles = [20, 30, 45, 60, 75, 90, 110, 130, 150, 180];
    private static readonly double[] B1 = [0.31, 0.45, 0.60, 0.78, 0.90, 1.00, 1.13, 1.20, 1.27, 1.40];
    private static readonly double[] AspectRatios = [0.25, 0.5, 0.75, 1.0, 1.5, 2.0, 3.0, 4.0, 6.0, 8.0];
    private static readonly double[] C1 = [1.30, 1.17, 1.09, 1.00, 0.90, 0.85, 0.85, 0.90, 1.00, 1.00];

    private static readonly double[] DiffuserAngles = [0, 4, 6, 8, 10, 12, 15, 20, 25, 30, 35, 40, 45, 60, 90, 120, 180];
    private static readonly double[] PhiRound = [0, 0.09, 0.11, 0.14, 0.16, 0.22, 0.30, 0.42, 0.56, 0.71, 0.84, 1.00, 1.11, 1.19, 1.10, 1.05, 1.00];
    private static readonly double[] PhiPyramidal = [0, 0.11, 0.14, 0.17, 0.20, 0.26, 0.35, 0.48, 0.64, 0.80, 0.94, 1.08, 1.16, 1.22, 1.12, 1.06, 1.00];
    private static readonly double[] ConfuserAngles = [0, 10, 20, 30, 45, 60, 90, 120, 180];
    private static readonly double[] Psi = [0.08, 0.16, 0.22, 0.32, 0.50, 0.68, 0.90, 0.97, 1.00];

    private static readonly double[] ExhaustBranchAreas = [0.1, 0.2, 0.3, 0.4, 0.6, 0.8, 1.0];
    private static readonly double[] ExhaustBranchA = [1.00, 1.00, 1.00, 1.00, 0.95, 0.90, 0.85];

    private const double FrictionLambda = 0.02;

    /// <summary>Отвод (6-1, 6-2): A1(R/D)·B1(α)·C1(h/b), в [0,01; 5]. Для круглого <paramref name="hOverB"/> = null.</summary>
    public static double ElbowZeta(double rOverD, double angle, double? hOverB)
    {
        if (rOverD <= 1e-9)
            rOverD = 1;
        var a1 = rOverD < 0.5 ? 0.21 / Math.Pow(Math.Max(0.2, rOverD), 2.5)
            : rOverD > 10 ? 0.08
            : Table2D.Interpolate(RelativeRadii, A1, rOverD);
        if (angle <= 0)
            angle = 90;
        var b1 = Table2D.Interpolate(ElbowAngles, B1, Math.Max(20, Math.Min(180, angle)));
        var c1 = hOverB is { } ratio ? Table2D.Interpolate(AspectRatios, C1, Math.Max(0.25, Math.Min(8, ratio))) : 1;
        if (c1 <= 0)
            c1 = 1;
        return Math.Max(0.01, Math.Min(5, a1 * b1 * c1));
    }

    /// <summary>Внезапное расширение (4-1): (1 − 1/n)², в [0; 4].</summary>
    public static double SuddenExpansion(double n)
    {
        n = Normalize(n);
        return Clamp4(Math.Pow(1 - 1 / n, 2));
    }

    /// <summary>Внезапное сужение (4-9): 0,5·(1 − 1/n), в [0; 4].</summary>
    public static double SuddenContraction(double n)
    {
        n = Normalize(n);
        return Clamp4(0.5 * (1 - 1 / n));
    }

    /// <summary>Диффузор: круглый (5-2) или пирамидальный (5-4).</summary>
    public static double Diffuser(double n, double angle, bool pyramidal)
    {
        n = Normalize(n);
        if (angle <= 0)
            angle = 20;
        angle = Math.Max(0, Math.Min(180, angle));
        var phi = Table2D.Interpolate(DiffuserAngles, pyramidal ? PhiPyramidal : PhiRound, angle);
        return Clamp4(phi * Math.Pow(1 - 1 / n, 2) + Friction(n, angle));
    }

    /// <summary>Конфузор (5-23).</summary>
    public static double Confuser(double n, double angle)
    {
        n = Normalize(n);
        if (angle <= 0)
            angle = 30;
        angle = Math.Max(0, Math.Min(180, angle));
        var psi = Table2D.Interpolate(ConfuserAngles, Psi, angle);
        return Clamp4(psi * 0.5 * (1 - 1 / n) + Friction(n, angle));
    }

    /// <summary>Тройник или врезка: 7-21 (приток), 7-4 (вытяжка), в [0; 8].</summary>
    public static double TeeZeta(bool supply, FlowMode mode, double lo, double fo, double fn)
    {
        double zeta;
        if (supply && mode == FlowMode.Branch)
            zeta = 0.35 + 0.35 * Math.Pow(lo / fo, 2);
        else if (supply)
            zeta = 0.4 * lo * lo / Math.Pow(Math.Max(0.05, fn), 0.25);
        else if (mode == FlowMode.Branch)
            zeta = Table2D.Interpolate(ExhaustBranchAreas, ExhaustBranchA, fo) * (1 + Math.Pow(lo / fo, 2));
        else
            zeta = Math.Pow(1 - (1 - lo) / fn, 2);
        return Math.Max(0, Math.Min(8, zeta));
    }

    /// <summary>n &lt; 1 обращается; n ≤ 10⁻⁶ считается 1.</summary>
    public static double Normalize(double n) => n > 1 ? n : n > 1e-6 && n < 1 ? 1 / n : 1;

    private static double Friction(double n, double angle)
    {
        var sin = Math.Sin(Math.Max(2, Math.Min(180, angle)) * Math.PI / 360);
        return sin < 0.0001 ? 0 : FrictionLambda * (1 - 1 / (n * n)) / (8 * sin);
    }

    private static double Clamp4(double zeta) => Math.Max(0, Math.Min(4, zeta));
}
