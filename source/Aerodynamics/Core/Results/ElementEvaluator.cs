using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Physics;

namespace Aerodynamics.Core.Results;

/// <summary>
/// Потери одного элемента на пути: порядок источников 02 §4.1 (без ASHRAE), автоматический КМС фасонной части
/// с округлением до 0,01 перед умножением на опорное Pд, ручной ввод. Элемент не меняется.
/// </summary>
public sealed class ElementEvaluator(AirProperties air, string fittingMethod, string pressureParameterName = LossSources.DefaultPressureParameter)
{
    private const double Epsilon = 1e-6;

    public AirProperties Air => air;

    public string FittingMethod => fittingMethod;

    public ElementLoss Evaluate(AirElement e, FlowContext? context, TeeRoles? roles, IReadOnlyDictionary<int, double>? connectorFlows, ManualInput? input) =>
        e.IsDuct ? Duct(e, input)
        : e.Kind == AirElementKind.Fitting ? Fitting(e, context, roles, connectorFlows, input)
        : Device(e, input);

    /// <summary>Округление автоматического КМС: 2 знака, если вышло 0 — 3, затем 4; отрицательный — 0.</summary>
    public static double RoundZeta(double zeta)
    {
        foreach (var digits in new[] { 2, 3, 4 })
        {
            var rounded = Math.Round(zeta, digits, MidpointRounding.AwayFromZero);
            if (rounded > 0)
                return rounded;
        }
        return 0;
    }

    public static bool IsSupply(string? systemTypeOrClassification)
    {
        var text = systemTypeOrClassification ?? "";
        return new[] { "приточ", "приток", "supply" }.Any(k => text.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private ElementLoss Duct(AirElement e, ManualInput? input)
    {
        var velocity = e.Velocity;
        var pd = DynamicPressure(velocity);
        var dh = e.Section.HydraulicDiameter;
        var source = input?.Source ?? "";
        var formula = e.RoughnessM > 0 && (source.Length == 0 || LossSources.IsFrictionMethod(source)
                                           || source is LossSources.RequiresInput or LossSources.NoRbsPressureDrop);
        var lambda = e.RoughnessM > 0 && velocity > 0 && dh > 0
            ? DuctFriction.Lambda(DuctFriction.Reynolds(velocity, dh, air), e.RoughnessM, dh)
            : velocity > 0 && dh > 0 ? 0.02 : 0;
        var friction = DuctFriction.PressureLossPa(velocity, dh, e.LengthM, e.RoughnessM, air);
        var revit = e.RevitPressureDropPa ?? 0;

        double linear;
        string text;
        ElementStatus status;
        if (input?.HasPressure == true)
        {
            linear = input.PressureLossPa!.Value;
            text = LossSources.ManualPa;
            status = ElementStatus.Filled;
        }
        else if (formula)
        {
            linear = friction;
            text = LossSources.DarcyWeisbach;
            status = ElementStatus.DarcyWeisbach;
        }
        else if (revit > 0)
        {
            linear = revit;
            text = LossSources.Revit;
            status = ElementStatus.RevitParameter;
        }
        else
        {
            linear = e.RoughnessM > 0 ? friction : 0;
            text = e.RoughnessM > 0 ? LossSources.DarcyWeisbach : LossSources.NoRbsPressureDrop;
            status = e.RoughnessM > 0 ? ElementStatus.DarcyWeisbach : ElementStatus.NoLoss;
        }
        linear = Math.Max(0, linear);
        if (linear <= 0)
            status = ElementStatus.NoLoss;

        return new ElementLoss(e.Id, e.FlowM3S, velocity, pd, pd, null, false, linear, 0, linear, lambda,
            formula ? LossSources.DarcyWeisbach : source, text, null, status, false);
    }

    private ElementLoss Fitting(AirElement e, FlowContext? context, TeeRoles? roles, IReadOnlyDictionary<int, double>? flows, ManualInput? input)
    {
        var selected = input?.Source ?? "";
        var method = LossSources.IsMethod(selected) ? selected : fittingMethod;
        var auto = AutoZeta(e, context, roles, flows, method);
        // без методики расход берётся с пути: собственный расход фасонной части Revit пересчитывает не всегда
        var pathFlow = auto is null && context is not null ? Positive.Max(context.InFlow, context.OutFlow) : 0;
        var flow = auto is { FlowM3S: > 0 } ? auto.FlowM3S : pathFlow > 0 ? pathFlow : e.FlowM3S;
        var pathArea = Positive.Max(context?.InArea ?? 0, context?.OutArea ?? 0, e.Section.Area);
        var velocity = auto is { VelocityMS: > 0 } ? auto.VelocityMS : pathFlow > 0 && pathArea > 0 ? pathFlow / pathArea : e.Velocity;
        var pd = DynamicPressure(velocity);
        var reference = auto is { ReferenceDynamicPressurePa: > 0 } ? auto.ReferenceDynamicPressurePa : pd;
        var revit = e.RevitPressureDropPa ?? 0;
        var lambda = velocity > 0 && e.Section.HydraulicDiameter > 0 ? 0.02 : 0;
        var defaultMethod = LossSources.IsIdelchik(method) ? LossSources.Idelchik : LossSources.DefaultMethod(e, method);
        // «Метод КМС»: у Идельчика — номер диаграммы («Идельчик 7-21»), иначе метка методики по умолчанию
        var autoLabel = auto is null ? null
            : !string.IsNullOrEmpty(auto.Diagram) ? auto.Diagram
            : string.IsNullOrEmpty(auto.Label) ? null : auto.Label;

        ElementLoss Make(double? zeta, bool automatic, double local, string source, string text, string? label, ElementStatus status, bool requiresInput)
        {
            local = Math.Max(0, local);
            if (local <= 0)
                status = ElementStatus.NoLoss;
            return new ElementLoss(e.Id, flow, velocity, pd, reference, zeta, automatic, 0, local, local, lambda, source, text, label, status, requiresInput);
        }

        if (input?.HasPressure == true)
            return Make(null, false, input.PressureLossPa!.Value, LossSources.ManualPa, LossSources.ManualPa, null, ElementStatus.Filled, false);

        if (selected == LossSources.Revit && revit > 0)
        {
            double? zeta = reference > 1e-9 ? Math.Max(0, Math.Round(revit / reference, 2, MidpointRounding.AwayFromZero)) : null;
            return Make(zeta, true, revit, LossSources.Revit, LossSources.Revit, LossSources.FromRevitLabel, ElementStatus.RevitParameter, false);
        }

        if (input?.Zeta is { } manual)
            return Make(manual, false, Math.Max(0, manual) * reference, LossSources.ManualZeta, LossSources.ManualZeta, autoLabel, ElementStatus.Filled, false);

        if (auto is not null)
        {
            var zeta = RoundZeta(auto.Zeta);
            return Make(zeta, true, zeta * reference, defaultMethod, defaultMethod, autoLabel, ElementStatus.Filled, false);
        }

        if (revit > 0)
            return Make(null, false, revit, LossSources.RequiresInput, LossSources.Revit, null, ElementStatus.RevitParameter, false);
        return Make(null, false, 0, LossSources.RequiresInput, LossSources.RequiresInput, null, ElementStatus.RequiresInput, true);
    }

    private ElementLoss Device(AirElement e, ManualInput? input)
    {
        var velocity = e.Velocity;
        var pd = DynamicPressure(velocity);
        var parameter = e.DevicePressureLossPa ?? 0;
        var lambda = velocity > 0 && e.Section.HydraulicDiameter > 0 ? 0.02 : 0;
        var source = input?.Source ?? "";

        double local;
        double? zeta = null;
        string text;
        ElementStatus status;
        var requiresInput = false;
        if (input?.HasPressure == true)
        {
            local = input.PressureLossPa!.Value;
            text = LossSources.ManualPa;
            status = ElementStatus.Filled;
        }
        else if (input?.Zeta is { } manual)
        {
            zeta = manual;
            local = Math.Max(0, manual) * pd;
            text = LossSources.ManualZeta;
            status = ElementStatus.Filled;
        }
        else if (parameter > 0)
        {
            local = parameter;
            text = string.IsNullOrEmpty(pressureParameterName) ? LossSources.Parameter : pressureParameterName;
            status = ElementStatus.RevitParameter;
        }
        else
        {
            local = 0;
            text = LossSources.RequiresInput;
            status = ElementStatus.RequiresInput;
            requiresInput = true;
        }
        local = Math.Max(0, local);
        if (local <= 0)
            status = ElementStatus.NoLoss;
        return new ElementLoss(e.Id, e.FlowM3S, velocity, pd, pd, zeta, false, 0, local, local, lambda, source, text, null, status, requiresInput);
    }

    /// <summary>Автоматический КМС по виду; null, если вид не распознан (нужен ручной ввод).</summary>
    private ZetaResult? AutoZeta(AirElement e, FlowContext? context, TeeRoles? roles, IReadOnlyDictionary<int, double>? flows, string method)
    {
        var isSupply = context?.IsSupply ?? roles?.IsSupply ?? (IsSupply(e.SystemTypeName) || IsSupply(e.SystemClassification));
        var c = context ?? DefaultContext(e, isSupply);
        var idelchik = LossSources.IsIdelchik(method);
        switch (e.FittingKind)
        {
            case FittingKind.Elbow:
                return idelchik ? Idelchik.Elbow(e, c, air) : ElbowMethods.Default(e, c, air);
            case FittingKind.Transition:
                return idelchik ? Idelchik.Transition(e, c, air)
                    : LossSources.IsVsn(method) ? TransitionMethods.Vsn(e, c, air)
                    : TransitionMethods.Flakt(e, c, air);
            case FittingKind.Tee:
                var connectorFlows = flows ?? e.Connectors.ToDictionary(x => x.Index, x => x.FlowM3S);
                var r = roles ?? TeeRoleResolver.Resolve(e, -1, -1, isSupply, connectorFlows);
                return idelchik ? Idelchik.Tee(e, r, connectorFlows, air) : TeeMethods.FlaktTee(e, r, connectorFlows, air);
            case FittingKind.Tap:
                return idelchik ? Idelchik.Tap(e, c, air) : TeeMethods.FlaktTap(e, c, air);
            default:
                return null;
        }
    }

    private static FlowContext DefaultContext(AirElement e, bool isSupply)
    {
        var first = e.Connectors.Count > 0 ? e.Connectors[0].Section : e.Section;
        var second = e.Connectors.Count > 1 ? e.Connectors[1].Section : e.Section;
        return new FlowContext(e.FlowM3S, e.FlowM3S, 0, first, second, null, FlowMode.Pass, isSupply);
    }

    private double DynamicPressure(double velocity) => air.Density * velocity * velocity / 2;
}
