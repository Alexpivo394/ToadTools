namespace Aerodynamics.Core.Fittings;

/// <summary>Двумерная таблица с линейной интерполяцией; за краями — крайний узел, без экстраполяции.</summary>
public static class Table2D
{
    /// <summary>Сначала линейно по столбцу в двух соседних строках, затем по строке.</summary>
    public static double Interpolate(double[] rows, double[] cols, double[,] values, double row, double col)
    {
        var (r0, r1, rt) = Bracket(rows, row);
        var (c0, c1, ct) = Bracket(cols, col);
        var lower = Lerp(values[r0, c0], values[r0, c1], ct);
        var upper = Lerp(values[r1, c0], values[r1, c1], ct);
        return Lerp(lower, upper, rt);
    }

    /// <summary>Одномерная интерполяция по узлам с тем же правилом краёв.</summary>
    public static double Interpolate(double[] xs, double[] ys, double x)
    {
        var (i0, i1, t) = Bracket(xs, x);
        return Lerp(ys[i0], ys[i1], t);
    }

    internal static (int Lower, int Upper, double T) Bracket(double[] nodes, double x)
    {
        if (x <= nodes[0])
            return (0, 0, 0);
        var last = nodes.Length - 1;
        if (x >= nodes[last])
            return (last, last, 0);
        var i = 0;
        while (x > nodes[i + 1])
            i++;
        return (i, i + 1, (x - nodes[i]) / (nodes[i + 1] - nodes[i]));
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
}
