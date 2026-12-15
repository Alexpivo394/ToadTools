using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Physics;
using Aerodynamics.Core.Results;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class ElementEvaluatorTests
{
    private static readonly AirProperties Air = AirProperties.Default;
    private static readonly ElementEvaluator Default = new(Air, "по умолчанию");
    private static readonly Section D200 = Section.Round(0.2);

    private static AirElement Device(AirElementKind kind, double? parameter = null) => new()
    {
        Id = 10,
        Kind = kind,
        Section = D200,
        FlowM3S = 0.1,
        DevicePressureLossPa = parameter,
        Connectors = [Elements.Connector(0, new Point3(0, 0, 0), new Vector3(-1, 0, 0), D200)]
    };

    private static AirElement Duct(double roughness, double? revitDrop = null) => new()
    {
        Id = 20,
        Kind = AirElementKind.Duct,
        Section = D200,
        FlowM3S = 5 * D200.Area,
        VelocityMS = 5,
        LengthM = 10,
        RoughnessM = roughness,
        RevitPressureDropPa = revitDrop
    };

    private static ElementLoss Elbow(double angle, ManualInput? input = null, double? revitDrop = null)
    {
        var e = Elements.Elbow(D200, angle).With(b => b.RevitPressureDropPa = revitDrop);
        return Default.Evaluate(e, FlowContext.Through(0.1, D200, D200), null, null, input);
    }

    private static double Pd => Air.Density * Math.Pow(0.1 / D200.Area, 2) / 2;

    [Test]
    public void ManualPa_WinsOverEverything()
    {
        var loss = Elbow(90, new ManualInput(0.5, 12.3, "Revit"), revitDrop: 7);
        loss.LocalPa.ShouldBe(12.3);
        loss.TotalPa.ShouldBe(12.3);
        loss.Zeta.ShouldBeNull();
        loss.SourceText.ShouldBe("Введено Па");
        loss.Status.ShouldBe(ElementStatus.Filled);
    }

    [Test]
    public void RevitSource_OnFitting_UsesParameter()
    {
        var loss = Elbow(90, new ManualInput(null, null, LossSources.Revit), revitDrop: 7);
        loss.LocalPa.ShouldBe(7);
        loss.Zeta.ShouldBe(Math.Round(7 / Pd, 2, MidpointRounding.AwayFromZero));
        loss.MethodLabel.ShouldBe("из Revit");
        loss.SourceText.ShouldBe("Revit");
        loss.Status.ShouldBe(ElementStatus.RevitParameter);
    }

    [Test]
    public void AutoZeta_RoundedBeforeMultiply()
    {
        // ζ = 0,23 + 0,12·(α − 45)/45 = 0,2749 при α = 61,8375
        var loss = Elbow(61.8375);
        loss.Zeta.ShouldBe(0.27);
        loss.ZetaIsAutomatic.ShouldBeTrue();
        loss.LocalPa.ShouldBe(0.27 * Pd, 1e-9);
        loss.SourceText.ShouldBe("Краснов");
        loss.MethodLabel.ShouldBe("Отвод круглый интерп");
    }

    [Test]
    [Arguments(0.2749, 0.27)]
    [Arguments(0.0042, 0.004)]
    [Arguments(0.00042, 0.0004)]
    [Arguments(0.00004, 0.0)]
    [Arguments(-0.3, 0.0)]
    public void TinyZeta_RoundsTo3Then4Digits(double raw, double expected) =>
        ElementEvaluator.RoundZeta(raw).ShouldBe(expected, 1e-12);

    [Test]
    public void RecognizedFitting_ZeroZeta_IsWritten_NoRequiresInput()
    {
        var e = Elements.Transition(D200, D200);
        var loss = Default.Evaluate(e, FlowContext.Through(0.1, D200, D200, FlowMode.Expansion), null, null, null);
        loss.Zeta.ShouldBe(0);
        loss.LocalPa.ShouldBe(0);
        loss.RequiresInput.ShouldBeFalse();
        loss.Status.ShouldBe(ElementStatus.NoLoss);
    }

    [Test]
    public void ManualZeta_UsesReferencePressure()
    {
        var loss = Elbow(90, new ManualInput(1.5, null, null));
        loss.LocalPa.ShouldBe(1.5 * Pd, 1e-9);
        loss.ZetaIsAutomatic.ShouldBeFalse();
        loss.SourceText.ShouldBe("Введен КМС");
    }

    [Test]
    public void Damper_WithoutData_ZeroAndRequiresInput()
    {
        var loss = Default.Evaluate(Device(AirElementKind.Accessory), null, null, null, null);
        loss.TotalPa.ShouldBe(0);
        loss.RequiresInput.ShouldBeTrue();
        loss.Status.ShouldBe(ElementStatus.NoLoss);
        loss.SourceText.ShouldBe("Требуется ввод");
    }

    [Test]
    public void Terminal_DeviceParameter_Used()
    {
        var loss = Default.Evaluate(Device(AirElementKind.Terminal, 25), null, null, null, null);
        loss.LocalPa.ShouldBe(25);
        loss.RequiresInput.ShouldBeFalse();
        loss.Status.ShouldBe(ElementStatus.RevitParameter);
        loss.SourceText.ShouldBe("ADSK_Потеря давления воздуха");
    }

    [Test]
    public void Terminal_ManualZeta_BeatsParameter()
    {
        var loss = Default.Evaluate(Device(AirElementKind.Terminal, 25), null, null, null, new ManualInput(2, null, null));
        loss.LocalPa.ShouldBe(2 * loss.DynamicPressurePa, 1e-9);
        loss.Status.ShouldBe(ElementStatus.Filled);
    }

    [Test]
    public void Duct_LocalIsZero_TotalIsLinear()
    {
        var loss = Default.Evaluate(Duct(0.0001), null, null, null, null);
        loss.LocalPa.ShouldBe(0);
        loss.LinearPa.ShouldBe(DuctFriction.PressureLossPa(5, 0.2, 10, 0.0001, Air), 1e-9);
        loss.TotalPa.ShouldBe(loss.LinearPa);
        loss.SourceText.ShouldBe("Дарси-Вейсбах");
        loss.Status.ShouldBe(ElementStatus.DarcyWeisbach);
        loss.FrictionFactor.ShouldBeGreaterThan(0);
    }

    [Test]
    public void Duct_NoRoughness_UsesRevitDrop()
    {
        var loss = Default.Evaluate(Duct(0, 4.2), null, null, null, null);
        loss.LinearPa.ShouldBe(4.2);
        loss.SourceText.ShouldBe("Revit");
        loss.Status.ShouldBe(ElementStatus.RevitParameter);
    }

    [Test]
    public void Duct_NoData_NoRbsPressureDrop()
    {
        var loss = Default.Evaluate(Duct(0), null, null, null, null);
        loss.TotalPa.ShouldBe(0);
        loss.SourceText.ShouldBe("Нет RBS_PRESSURE_DROP");
        loss.RequiresInput.ShouldBeFalse();
    }

    [Test]
    public void UnknownFitting_RequiresInput_ButUsesRevitDropIfPresent()
    {
        var cap = new AirElement { Id = 5, Kind = AirElementKind.Fitting, FittingKind = FittingKind.Cap, Section = D200, FlowM3S = 0.1, RevitPressureDropPa = 3 };
        var loss = Default.Evaluate(cap, null, null, null, null);
        loss.LocalPa.ShouldBe(3);
        loss.Zeta.ShouldBeNull();

        var bare = Default.Evaluate(cap.With(b => b.RevitPressureDropPa = null), null, null, null, null);
        bare.RequiresInput.ShouldBeTrue();
        bare.SourceText.ShouldBe("Требуется ввод");
    }

    [Test]
    public void StatusRbsPressureDrop_OnlyWhenFromParameter()
    {
        // Revit-потери есть, но источник по умолчанию: КМС автоматический → «Заполнено», не «RBS_PRESSURE_DROP»
        Elbow(90, revitDrop: 7).Status.ShouldBe(ElementStatus.Filled);
    }

    [Test]
    public void IdelchikMethod_ChangesElbowZeta()
    {
        var idelchik = new ElementEvaluator(Air, "Идельчик");
        var loss = idelchik.Evaluate(Elements.Elbow(D200, 90), FlowContext.Through(0.1, D200, D200), null, null, null);
        loss.Zeta.ShouldBe(0.21);
        loss.SourceText.ShouldBe("Идельчик");
        loss.MethodLabel.ShouldBe("Идельчик 6-1");
    }

    [Test]
    public void ElementSource_Idelchik_ChangesZetaAndMethodLabel()
    {
        var elbow = Elements.Elbow(D200, 90);
        var context = FlowContext.Through(0.1, D200, D200);
        var krasnov = Default.Evaluate(elbow, context, null, null, null);
        var idelchik = Default.Evaluate(elbow, context, null, null, new ManualInput(null, null, LossSources.Idelchik));
        krasnov.MethodLabel.ShouldBe("Отвод круглый 90");
        idelchik.Zeta.ShouldBe(0.21);
        idelchik.Zeta.ShouldNotBe(krasnov.Zeta);
        idelchik.LocalPa.ShouldNotBe(krasnov.LocalPa);
        idelchik.SourceText.ShouldBe(LossSources.Idelchik);
        idelchik.MethodLabel.ShouldBe("Идельчик 6-1");
    }

    [Test]
    public void ElementSource_Flakt_OverridesGlobalVsn()
    {
        var a = Section.Round(0.2);
        var b = Section.Round(0.3);
        var vsn = new ElementEvaluator(Air, "ВСН");
        var c = FlowContext.Through(0.1, a, b, FlowMode.Expansion);
        var flakt = TransitionMethods.Flakt(Elements.Transition(a, b), c, Air);
        var loss = vsn.Evaluate(Elements.Transition(a, b), c, null, null, new ManualInput(null, null, LossSources.Flakt));
        loss.Zeta.ShouldBe(ElementEvaluator.RoundZeta(flakt.Zeta));
        loss.SourceText.ShouldBe(LossSources.Flakt);
    }

    [Test]
    public void UnknownFitting_OnPath_ShowsPathFlow()
    {
        var cross = new AirElement { Id = 6, Kind = AirElementKind.Fitting, FittingKind = FittingKind.Cross, Section = D200, FlowM3S = 0.05 };
        var loss = Default.Evaluate(cross, new FlowContext(0.2, 0.1, 0, D200, D200, null, FlowMode.Pass, true), null, null, null);
        loss.FlowM3S.ShouldBe(0.2);
        loss.VelocityMS.ShouldBe(0.2 / D200.Area, 1e-9);
    }

    [Test]
    public void Status_Texts() => ElementStatus.RequiresInput.Text().ShouldBe("Требует КМС/Па");
}
