namespace Aerodynamics.Core.Schematic;

/// <summary>Цвет без прозрачности.</summary>
public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>Цвета участков схемы (04 §5.1).</summary>
public static class SchematicPalette
{
    private static readonly Rgb[] Sections =
    [
        new(31, 111, 181), new(18, 163, 139), new(224, 108, 58), new(91, 140, 42), new(196, 77, 122), new(42, 138, 168),
        new(201, 138, 44), new(74, 111, 165), new(142, 90, 60), new(47, 155, 114), new(184, 78, 62), new(90, 122, 94)
    ];

    public static readonly Rgb NoSection = new(0x2B, 0x3A, 0x4E);

    /// <summary>Участок k → палитра по кругу; k ≤ 0 — тёмно-синий.</summary>
    public static Rgb Section(int k) => k <= 0 ? NoSection : Sections[(k - 1) % Sections.Length];
}
