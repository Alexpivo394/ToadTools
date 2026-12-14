namespace Aerodynamics.Core.Fittings;

/// <summary>КМС фасонной части на пути до округления.</summary>
/// <param name="Zeta">КМС, отнесённый к опорному динамическому давлению.</param>
/// <param name="ReferenceDynamicPressurePa">Опорное Pд, Па, на которое умножается КМС.</param>
/// <param name="VelocityMS">Отображаемая скорость элемента, м/с.</param>
/// <param name="FlowM3S">Отображаемый расход элемента, м³/с.</param>
/// <param name="Label">Метка методики; пустая, если КМС не подобран.</param>
public sealed record ZetaResult(double Zeta, double ReferenceDynamicPressurePa, double VelocityMS, double FlowM3S, string Label)
{
    public static ZetaResult None(double referencePa, double velocity, double flow) => new(0, referencePa, velocity, flow, "");
}
