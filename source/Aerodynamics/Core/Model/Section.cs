namespace Aerodynamics.Core.Model;

/// <summary>Поперечное сечение воздуховода или коннектора, размеры в метрах.</summary>
public sealed record Section(SectionShape Shape, double DiameterM, double WidthM, double HeightM)
{
    public static Section None { get; } = new(SectionShape.Unknown, 0, 0, 0);

    public static Section Round(double diameter) => new(SectionShape.Round, diameter, 0, 0);

    public static Section Rectangular(double width, double height) => new(SectionShape.Rectangular, 0, width, height);

    public static Section Oval(double width, double height) => new(SectionShape.Oval, 0, width, height);

    /// <summary>Площадь, м². Овал считается эллипсом с осями ширина × высота.</summary>
    public double Area => Shape switch
    {
        SectionShape.Round => Math.PI * DiameterM * DiameterM / 4,
        SectionShape.Rectangular => WidthM * HeightM,
        SectionShape.Oval => Math.PI * WidthM * HeightM / 4,
        _ => 0
    };

    /// <summary>Периметр, м. Для овала — формула Рамануджана по полуосям.</summary>
    public double Perimeter
    {
        get
        {
            switch (Shape)
            {
                case SectionShape.Round:
                    return Math.PI * DiameterM;
                case SectionShape.Rectangular:
                    return 2 * (WidthM + HeightM);
                case SectionShape.Oval:
                    var a = WidthM / 2;
                    var b = HeightM / 2;
                    return Math.PI * (3 * (a + b) - Math.Sqrt((3 * a + b) * (a + 3 * b)));
                default:
                    return 0;
            }
        }
    }

    /// <summary>Гидравлический диаметр, м. Овал — эквивалентный диаметр 1,55·A^0,625/P^0,25.</summary>
    public double HydraulicDiameter => Shape switch
    {
        SectionShape.Round => DiameterM,
        SectionShape.Rectangular when WidthM + HeightM > 0 => 2 * WidthM * HeightM / (WidthM + HeightM),
        SectionShape.Oval when Perimeter > 0 => 1.55 * Math.Pow(Area, 0.625) / Math.Pow(Perimeter, 0.25),
        _ => 0
    };

    public bool IsRectangular => Shape == SectionShape.Rectangular;

    /// <summary>Подпись размера: «D200» или «400x200», в миллиметрах.</summary>
    public string SizeText => Shape switch
    {
        SectionShape.Round => $"D{Math.Round(DiameterM * 1000, MidpointRounding.AwayFromZero)}",
        SectionShape.Rectangular or SectionShape.Oval =>
            $"{Math.Round(WidthM * 1000, MidpointRounding.AwayFromZero)}x{Math.Round(HeightM * 1000, MidpointRounding.AwayFromZero)}",
        _ => ""
    };
}
