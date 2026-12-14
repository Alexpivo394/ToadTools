namespace Aerodynamics.Core.Fittings;

/// <summary>Таблицы КМС переходов по ВСН.</summary>
internal static class VsnTables
{
    public static readonly double[] ExpansionRectAreaRatios = [0.20, 0.25, 0.40, 0.60];
    public static readonly double[] ExpansionRectAngles = [20, 24, 32, 40];

    public static readonly double[,] ExpansionRect =
    {
        { 0.31, 0.40, 0.59, 0.69 },
        { 0.27, 0.35, 0.52, 0.61 },
        { 0.18, 0.23, 0.34, 0.40 },
        { 0.09, 0.11, 0.16, 0.19 }
    };

    public static readonly double[] ExpansionRoundAreaRatios = [0.20, 0.25, 0.40, 0.60];
    public static readonly double[] ExpansionRoundAngles = [16, 24, 30, 40];

    public static readonly double[,] ExpansionRound =
    {
        { 0.19, 0.32, 0.43, 0.61 },
        { 0.17, 0.28, 0.37, 0.49 },
        { 0.12, 0.19, 0.25, 0.35 },
        { 0.07, 0.10, 0.12, 0.17 }
    };

    public static readonly double[] ContractionRelativeLengths = [0.10, 0.15, 0.60];
    public static readonly double[] ContractionAngles = [10, 20, 30, 40];

    public static readonly double[,] Contraction =
    {
        { 0.41, 0.34, 0.27, 0.24 },
        { 0.39, 0.29, 0.22, 0.18 },
        { 0.29, 0.20, 0.15, 0.13 }
    };
}
