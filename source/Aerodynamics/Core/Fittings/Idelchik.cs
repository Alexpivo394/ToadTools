using System.Globalization;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Physics;

namespace Aerodynamics.Core.Fittings;

/// <summary>КМС фасонных частей по диаграммам Идельчика.</summary>
public static class Idelchik
{
    /// <summary>Отвод: 6-1 для круглого, 6-2 для прямоугольного.</summary>
    public static ZetaResult Elbow(AirElement e, FlowContext c, AirProperties air)
    {
        var s = e.Section;
        var angle = e.FittingAngleDeg <= 0 ? 90 : e.FittingAngleDeg;
        var rectangular = s.Shape == SectionShape.Rectangular && s.WidthM > 0 && s.HeightM > 0;

        double zeta;
        if (rectangular)
        {
            var b = s.WidthM;
            var h = s.HeightM;
            var rc = (e.FittingRadiusM > 0 ? e.FittingRadiusM : b) + 0.5 * b;
            var estimate = BendRadius(e);
            if (estimate > 0.0001 && estimate > 0.4 * rc && estimate < 2.5 * rc)
            {
                rc = estimate;
                if (e.FittingRadiusM > 0)
                {
                    var expectedWidth = 2 * Math.Max(0.0001, estimate - e.FittingRadiusM);
                    if (Math.Abs(h - expectedWidth) + 0.0001 < Math.Abs(b - expectedWidth))
                        (b, h) = (h, b);
                }
            }
            var rOverB = rc > 1e-9 && b > 1e-9 ? rc / b : 1;
            zeta = IdelchikTables.ElbowZeta(rOverB, angle, h / b);
        }
        else
        {
            var d = s.Shape == SectionShape.Round || (s.DiameterM > 0 && s.WidthM <= 0)
                ? s.DiameterM > 0 ? s.DiameterM : s.Area > 0 ? Math.Sqrt(4 * s.Area / Math.PI) : s.HydraulicDiameter
                : s.WidthM > 0 && s.HeightM > 0 ? 2 * s.WidthM * s.HeightM / (s.WidthM + s.HeightM)
                : s.HydraulicDiameter > 0 ? s.HydraulicDiameter : s.DiameterM;
            var r = e.FittingRadiusM <= 0 ? d
                : e.FittingRadiusM < 0.4 * d ? e.FittingRadiusM + 0.5 * d
                : e.FittingRadiusM;
            var rOverD = d <= 1e-9 || r <= 1e-9 ? 1 : r / d;
            zeta = IdelchikTables.ElbowZeta(rOverD, angle, null);
        }

        var basis = ElbowMethods.Default(e, c, air);
        var labelAngle = Math.Max(45, Math.Min(90, angle));
        var suffix = Math.Abs(labelAngle - 45) <= 0.01 ? "45" : Math.Abs(labelAngle - 90) <= 0.01 ? "90" : "интерп";
        var label = $"{(rectangular ? "Отвод прямоуг" : "Отвод круглый")} {suffix}";
        return basis with { Zeta = zeta, Label = label, Diagram = rectangular ? "Идельчик 6-2" : "Идельчик 6-1" };
    }

    /// <summary>Переход: внезапный (4-1, 4-9), диффузор (5-2, 5-4), конфузор (5-23), смешанный (5-28).</summary>
    public static ZetaResult Transition(AirElement e, FlowContext c, AirProperties air)
    {
        var small = Positive.Min(c.InArea, c.OutArea, e.MinConnectorArea());
        if (small <= 0)
            small = e.Section.Area;
        var big = Positive.Max(c.InArea, c.OutArea, e.MaxConnectorArea());
        if (big < small)
            big = small;
        var n = small <= 1e-9 || big <= small ? 1 : big / small;

        var expansion = c.OutArea > c.InArea ? true : c.OutArea < c.InArea ? false : c.Mode == FlowMode.Expansion;

        var q = Positive.Min(c.InFlow, c.OutFlow);
        if (q <= 0)
            q = Positive.Max(c.InFlow, c.OutFlow, e.FlowM3S);
        var v = Positive.Velocity(q, small);
        var reference = air.Density * v * v / 2;

        var mixed = e.Connectors.Count >= 2
                    && e.Connectors.Any(x => x.Section.Shape == SectionShape.Round)
                    && e.Connectors.Any(x => x.Section.Shape == SectionShape.Rectangular);
        var outShape = c.OutSection?.Shape ?? SectionShape.Unknown;
        var rectangular = mixed || outShape == SectionShape.Rectangular
                          || (outShape != SectionShape.Round && e.Section.Shape == SectionShape.Rectangular);

        var angle = OpeningAngle(e, c);
        if (angle is null && e.FittingAngleDeg is >= 5 and <= 60)
            angle = e.FittingAngleDeg;

        var expansionLabel = rectangular ? TransitionMethods.ExpansionRectLabel : TransitionMethods.ExpansionRoundLabel;
        double zeta;
        string label, diagram;
        if (angle is null)
        {
            (zeta, label, diagram) = expansion
                ? (IdelchikTables.SuddenExpansion(n), expansionLabel, "Идельчик 4-1")
                : (IdelchikTables.SuddenContraction(n), TransitionMethods.ContractionLabel, "Идельчик 4-9");
        }
        else if (expansion)
        {
            var pyramidal = mixed || rectangular;
            zeta = IdelchikTables.Diffuser(n, angle.Value, pyramidal);
            label = pyramidal ? TransitionMethods.ExpansionRectLabel : TransitionMethods.ExpansionRoundLabel;
            diagram = mixed ? "Идельчик 5-28" : pyramidal ? "Идельчик 5-4" : "Идельчик 5-2";
        }
        else
        {
            zeta = IdelchikTables.Confuser(n, angle.Value);
            label = TransitionMethods.ContractionLabel;
            diagram = mixed ? "Идельчик 5-28" : "Идельчик 5-23";
        }

        var basis = TransitionMethods.Flakt(e, c, air);
        return new ZetaResult(zeta, reference, basis.VelocityMS, basis.FlowM3S, label, diagram);
    }

    /// <summary>Тройник: 7-21 (приток) или 7-4 (вытяжка); Qс, Qп, Qо и площади — по ролям коннекторов.</summary>
    public static ZetaResult Tee(AirElement e, TeeRoles r, IReadOnlyDictionary<int, double> flows, AirProperties air)
    {
        double Area(int i) => e.Connectors.FirstOrDefault(x => x.Index == i)?.Section.Area ?? 0;
        double Flow(int i) => flows.TryGetValue(i, out var q) && q > 0 ? q : 0;

        var f = Area(r.TrunkIndex);
        if (f <= 0)
            f = Positive.Max(e.MaxConnectorArea(), e.Section.Area, 1);
        var fBranch = Area(r.BranchIndex);
        if (fBranch <= 0)
            fBranch = e.MinConnectorArea() > 0 ? e.MinConnectorArea() : f;
        var fPass = Area(r.PassIndex);
        if (fPass <= 0)
            fPass = e.MaxConnectorArea() > 0 ? e.MaxConnectorArea() : f;

        var qc = Flow(r.TrunkIndex);
        var qp = Flow(r.PassIndex);
        var qo = Flow(r.BranchIndex);
        if (qc <= 0)
            qc = Positive.Max(qp + qo, e.FlowM3S);

        var zeta = Zeta(r.IsSupply, r.Mode, qc, qp, qo, f, fBranch, fPass, isTap: false);
        var v = Positive.Velocity(qc, f);
        var label = $"Тройник {(r.IsSupply ? "приток" : "вытяжка")} {(r.Mode == FlowMode.Branch ? "ветка" : "проход")}";
        return new ZetaResult(zeta, air.Density * v * v / 2, v, qc, label, r.IsSupply ? "Идельчик 7-21" : "Идельчик 7-4");
    }

    /// <summary>Врезка: 7-21 / 7-4 по контексту пути.</summary>
    public static ZetaResult Tap(AirElement e, FlowContext c, AirProperties air)
    {
        var f = Positive.Max(c.InFlow >= c.OutFlow ? c.InArea : c.OutArea, 0);
        if (f <= 0)
            f = e.MaxConnectorArea() > 0 ? e.MaxConnectorArea() : Positive.Max(c.InArea, c.OutArea, e.Section.Area, 1);
        var fBranch = c.BranchArea > 0 ? c.BranchArea : e.MinConnectorArea() > 0 ? e.MinConnectorArea() : f;
        var fPass = c.InFlow >= c.OutFlow ? c.OutArea : c.InArea;
        if (fPass <= 0)
            fPass = e.MaxConnectorArea() > 0 ? e.MaxConnectorArea() : Positive.Max(c.InArea, c.OutArea, f);

        var qc = Positive.Max(c.InFlow, c.OutFlow, c.BranchFlow, e.FlowM3S);
        var qp = Positive.Min(c.InFlow, c.OutFlow);
        var qo = c.BranchFlow;
        if (qo <= 0 && qc > 0 && qp > 0)
            qo = Math.Abs(qc - qp);
        if (qc <= 0 && qo > 0 && qp > 0)
            qc = qo + qp;

        var zeta = Zeta(c.IsSupply, c.Mode, qc, qp, qo, f, fBranch, fPass, isTap: true);

        double trunkArea;
        if (c.InFlow >= Math.Max(c.OutFlow, c.BranchFlow) && c.InArea > 0)
            trunkArea = c.InArea;
        else if (c.OutFlow >= c.BranchFlow && c.OutArea > 0)
            trunkArea = c.OutArea;
        else if (c.BranchFlow > Math.Max(c.InFlow, c.OutFlow) && c.BranchArea > 0)
            trunkArea = e.MaxConnectorArea() > 0 ? e.MaxConnectorArea() : c.InArea;
        else
            trunkArea = Positive.Max(c.InArea, c.OutArea, e.MaxConnectorArea(), e.Section.Area);
        var vRef = Positive.Velocity(qc, trunkArea);

        var basis = TeeMethods.FlaktTap(e, c, air);
        var label = $"Врезка {(c.IsSupply ? "приток" : "вытяжка")} {(c.Mode == FlowMode.Branch ? "ветка" : "проход")}";
        return new ZetaResult(zeta, air.Density * vRef * vRef / 2, basis.VelocityMS, basis.FlowM3S, label, c.IsSupply ? "Идельчик 7-21" : "Идельчик 7-4");
    }

    /// <summary>Проверка оцифровки по контрольным значениям справочника.</summary>
    /// <exception cref="InvalidOperationException">Значение вне допуска или нарушено качественное условие.</exception>
    public static void SelfCheck()
    {
        Expect("6-1, R/D=1, 90°", IdelchikTables.ElbowZeta(1, 90, null), 0.21, 1e-9);
        Expect("6-1, R/D=1, 45°", IdelchikTables.ElbowZeta(1, 45, null), 0.126, 0.005);
        Expect("6-1, R/D=1,5, 90°", IdelchikTables.ElbowZeta(1.5, 90, null), 0.14, 0.005);
        Expect("6-2, R/b=1, h/b=1, 90°", IdelchikTables.ElbowZeta(1, 90, 1), 0.21, 0.005);
        Expect("6-2, R/b=0,7, h/b=2,6", IdelchikTables.ElbowZeta(0.7, 90, 2.6), 0.43, 0.05);
        Expect("4-1, n=4", IdelchikTables.SuddenExpansion(4), 9.0 / 16, 0.01);
        Expect("4-9, n=4", IdelchikTables.SuddenContraction(4), 0.375, 0.01);
        Expect("5-2, n=4, 20°", IdelchikTables.Diffuser(4, 20, false), 0.25, 0.08);
        Expect("5-4, n=4, 20°", IdelchikTables.Diffuser(4, 20, true), 0.28, 0.10);
        Expect("5-23, n=4, 30°", IdelchikTables.Confuser(4, 30), 0.13, 0.08);
        Expect("5-2, 180° ≈ 4-1", IdelchikTables.Diffuser(4, 180, false), IdelchikTables.SuddenExpansion(4), 0.08);
        Expect("5-23, 180° ≈ 4-9", IdelchikTables.Confuser(4, 180), IdelchikTables.SuddenContraction(4), 0.08);
        Expect("7-21, ответвление", IdelchikTables.TeeZeta(true, FlowMode.Branch, 0.5, 0.5, 1), 0.70, 0.005);
        Expect("7-21, проход", IdelchikTables.TeeZeta(true, FlowMode.Pass, 0.5, 1, 1), 0.10, 0.005);
        Expect("7-4, ответвление", IdelchikTables.TeeZeta(false, FlowMode.Branch, 0.5, 1, 1), 1.0625, 0.005);
        Expect("7-4, проход, Lo=0,5", IdelchikTables.TeeZeta(false, FlowMode.Pass, 0.5, 1, 1), 0.25, 0.005);
        Expect("7-4, проход, Lo=0,8", IdelchikTables.TeeZeta(false, FlowMode.Pass, 0.8, 1, 1), 0.64, 0.005);

        var small = IdelchikTables.TeeZeta(false, FlowMode.Pass, 0.0086, 0.8, 1);
        if (small > 0.005)
            throw new InvalidOperationException($"Диаграмма 7-4: при малом Lo проход должен давать ζ≈0, получено {Format(small)}.");
        if (IdelchikTables.ElbowZeta(1, 90, null) <= IdelchikTables.ElbowZeta(1, 45, null))
            throw new InvalidOperationException("Диаграмма 6-1: ζ(90°) должен быть больше ζ(45°).");
        if (IdelchikTables.Diffuser(4, 20, true) < IdelchikTables.Diffuser(4, 20, false) - 0.02)
            throw new InvalidOperationException("Диаграмма 5-4: ζ пирамидального диффузора должен быть не ниже круглого 5-2.");
        if (IdelchikTables.Diffuser(4, 8, false) >= IdelchikTables.Diffuser(4, 20, false))
            throw new InvalidOperationException("Диаграмма 5-2: ζ(8°) должен быть меньше ζ(20°).");

        CheckDamper(false, "Некорректная характеристика дросселя 9-17.");
        CheckDamper(true, "Характеристика дросселя 9-18 должна быть монотонной.");
        if (DamperCurve.Zeta(40, false) <= DamperCurve.Zeta(40, true))
            throw new InvalidOperationException("Круглая характеристика 9-17 на средних углах должна быть круче прямоугольной 9-18.");
    }

    private static double Zeta(bool supply, FlowMode mode, double qc, double qp, double qo, double f, double fBranch, double fPass, bool isTap)
    {
        var lo = qc <= 1e-12 ? 0 : Math.Max(0, Math.Min(0.999, qo / qc));
        var fo = Math.Max(0.05, Math.Min(1, fBranch / f));
        var fn = Math.Max(0.05, Math.Min(1.5, fPass / f));
        if (isTap && Math.Abs(fn - 1) <= 0.05)
            fn = 1;
        return IdelchikTables.TeeZeta(supply, mode, lo, fo, fn);
    }

    /// <summary>Полный угол раскрытия перехода по торцевым размерам и длине; null, если не найден.</summary>
    private static double? OpeningAngle(AirElement e, FlowContext c)
    {
        var length = e.FittingLengthM > 0.001 ? e.FittingLengthM : e.LengthM > 0.001 ? e.LengthM : 0;
        if (length <= 0.001)
            return null;

        var first = c.InSection;
        var second = c.OutSection;
        if (first is null || second is null)
        {
            var ordered = e.Connectors.Where(x => x.Section.Area > 0).OrderBy(x => x.Section.Area).ToList();
            if (ordered.Count >= 2)
            {
                first = ordered[0].Section;
                second = ordered[^1].Section;
            }
        }

        static bool HasSides(Section? s) => s is { WidthM: > 0, HeightM: > 0 };
        if (HasSides(first) && HasSides(second))
        {
            var aa = 2 * Math.Atan(Math.Abs(second!.WidthM - first!.WidthM) / (2 * length));
            var ab = 2 * Math.Atan(Math.Abs(second.HeightM - first.HeightM) / (2 * length));
            var alpha = (aa + ab) / 2 * 180 / Math.PI;
            return alpha is >= 1 and <= 170 ? alpha : null;
        }

        double Width(Section? s, double fallbackArea)
        {
            if (s is { Shape: SectionShape.Round, DiameterM: > 0 })
                return s.DiameterM;
            if (HasSides(s))
                return Math.Sqrt(s!.WidthM * s.HeightM);
            var area = s?.Area > 0 ? s.Area : fallbackArea;
            return e.Section.Shape == SectionShape.Round && s is null ? Math.Sqrt(4 * area / Math.PI) : Math.Sqrt(area);
        }

        var w1 = Width(first, e.MinConnectorArea());
        var w2 = Width(second, e.MaxConnectorArea());
        var wSmall = Math.Min(w1, w2);
        var wBig = Math.Max(w1, w2);
        if (wBig > wSmall + 0.0001)
        {
            var alpha = 2 * Math.Atan((wBig - wSmall) / (2 * length)) * 180 / Math.PI;
            return alpha is >= 1 and <= 170 ? alpha : null;
        }
        return null;
    }

    /// <summary>Радиус поворота прямоугольного отвода по положению и направлениям двух коннекторов, м; 0, если не найден.</summary>
    private static double BendRadius(AirElement e)
    {
        var two = e.Connectors.Where(x => x.Section.Area > 0).OrderByDescending(x => x.Section.Area).Take(2).ToList();
        if (two.Count < 2)
            return 0;
        var d1 = Unit(two[0].Direction);
        var d2 = Unit(two[1].Direction);
        var normal = Cross(d1, d2);
        if (normal.Length <= 1e-9)
            return 0;
        normal = Unit(normal);
        var p1 = Unit(Cross(normal, d1));
        var p2 = Unit(Cross(normal, d2));

        var best = double.MaxValue;
        var radius = 0.0;
        foreach (var s1 in new[] { 1.0, -1.0 })
        foreach (var s2 in new[] { 1.0, -1.0 })
        {
            if (!ClosestPoint(two[0].Origin, p1 * s1, two[1].Origin, p2 * s2, out var center, out var gap) || gap >= 0.3048)
                continue;
            var r1 = center.DistanceTo(two[0].Origin);
            var r2 = center.DistanceTo(two[1].Origin);
            if (r1 <= 0 || r2 <= 0)
                continue;
            var spread = Math.Abs(r1 - r2) / Math.Max(r1, r2);
            var cos1 = Math.Abs(Unit(center - two[0].Origin).Dot(d1));
            var cos2 = Math.Abs(Unit(center - two[1].Origin).Dot(d2));
            if (spread >= 0.15 || cos1 >= 0.25 || cos2 >= 0.25)
                continue;
            var score = spread + cos1 + cos2;
            if (score < best)
            {
                best = score;
                radius = (r1 + r2) / 2;
            }
        }
        return radius > 0.0001 ? radius : 0;
    }

    private static bool ClosestPoint(Point3 a, Vector3 u, Point3 b, Vector3 v, out Point3 middle, out double gap)
    {
        var w = a - b;
        var uu = u.Dot(u);
        var uv = u.Dot(v);
        var vv = v.Dot(v);
        var uw = u.Dot(w);
        var vw = v.Dot(w);
        var den = uu * vv - uv * uv;
        middle = default;
        gap = double.MaxValue;
        if (Math.Abs(den) < 1e-12)
            return false;
        var s = (uv * vw - vv * uw) / den;
        var t = (uu * vw - uv * uw) / den;
        var pa = a + u * s;
        var pb = b + v * t;
        middle = new Point3((pa.X + pb.X) / 2, (pa.Y + pb.Y) / 2, (pa.Z + pb.Z) / 2);
        gap = pa.DistanceTo(pb);
        return true;
    }

    private static Vector3 Cross(Vector3 a, Vector3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    private static Vector3 Unit(Vector3 v) => v.Length > 0 ? v * (1 / v.Length) : v;

    private static void CheckDamper(bool rectangular, string message)
    {
        var previous = 0.0;
        for (var angle = 0; angle <= DamperCurve.MaxAngle; angle++)
        {
            var zeta = DamperCurve.Zeta(angle, rectangular);
            if (double.IsNaN(zeta) || double.IsInfinity(zeta) || zeta <= 0 || zeta < previous - 1e-10)
                throw new InvalidOperationException(message);
            previous = zeta;
        }
    }

    private static void Expect(string label, double actual, double expected, double tolerance)
    {
        if (double.IsNaN(actual) || Math.Abs(actual - expected) > tolerance)
            throw new InvalidOperationException($"Оцифровка Идельчика ({label}): ожидалось {Format(expected)}, получено {Format(actual)}.");
    }

    private static string Format(double value) => value.ToString("0.####", CultureInfo.GetCultureInfo("ru-RU"));
}
