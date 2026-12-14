using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;

namespace Aerodynamics.Core.Results;

/// <summary>Элемент на пути: снимок (у арматуры — с геометрией воздуховода), контекст потока, роли тройника и потери.</summary>
public sealed record PathItem(AirElement Element, FlowContext? Context, TeeRoles? Roles, ElementLoss Loss, string SectionNumber);

/// <summary>Путь (цепочка или главная ветвь) с итогом.</summary>
public sealed record PathResult(string Name, IReadOnlyList<PathItem> Items, double TotalPa, long StartId, long EndId)
{
    public double LinearPa => Items.Sum(i => i.Loss.LinearPa);

    public double LocalPa => Items.Sum(i => i.Loss.LocalPa);

    public double LengthM => Items.Sum(i => i.Element.LengthM);
}
