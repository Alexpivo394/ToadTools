namespace Aerodynamics.Core.Fittings;

/// <summary>Дроссель-клапан по Идельчику: 9-17 (круглый) и 9-18 (прямоугольный); 0° — открыт.</summary>
public static class DamperCurve
{
    public const string Caption = "И. Е. Идельчик, 3-е изд., 1992: диагр. 9-17 (круглые ДК) и диагр. 9-18 (прямоугольные ДК); 0° — открыто, тонкий диск δ/D≈0,03";
    public const string RoundCaption = "И. Е. Идельчик, 1992, диагр. 9-17, круглая поворотная заслонка, δ/D≈0,03";
    public const string RectangularCaption = "И. Е. Идельчик, 1992, диагр. 9-18, прямоугольная поворотная заслонка, δ/a≈0,03";
    public const int MaxAngle = 81;

    private static readonly double[] Angles = [0, 10, 20, 30, 40, 50, 60, 65, 70, 75, 80, 81];
    private static readonly double[] Round = [0.20, 0.52, 1.54, 3.91, 10.8, 32.6, 118, 298, 751, 2850, 10800, 16500];
    private static readonly double[] Rectangular = [0.25, 0.34, 0.73, 1.94, 5.59, 17.7, 67.5, 150, 389, 1280, 6700, 10300];

    /// <summary>КМС при угле закрытия (целые градусы, 0…81), логарифмическая интерполяция между узлами.</summary>
    public static double Zeta(double angleDeg, bool rectangular)
    {
        var angle = Math.Max(0, Math.Min(MaxAngle, Math.Round(angleDeg, MidpointRounding.AwayFromZero)));
        var values = rectangular ? Rectangular : Round;
        var (i0, i1, t) = Table2D.Bracket(Angles, angle);
        if (t <= 0)
            return values[i0];
        return Math.Exp(Math.Log(values[i0]) + (Math.Log(values[i1]) - Math.Log(values[i0])) * t);
    }
}
