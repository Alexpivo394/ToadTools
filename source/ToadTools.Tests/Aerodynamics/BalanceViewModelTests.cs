using Aerodynamics.Core;
using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Physics;
using Aerodynamics.Core.Results;
using Aerodynamics.Core.Storage;
using Aerodynamics.ViewModels;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

public sealed class BalanceViewModelTests
{
    private static ReportViewModel Report(bool manual = false)
    {
        var net = NetworkBuilder.Build(BalanceLayoutTests.Elements(), new NetworkDiagnostics());
        var session = new AeroSession(net, new InputSet(), AirProperties.Default, "по умолчанию", LossSources.DefaultPressureParameter, "П1", true,
            manual ? (5, 1) : null);
        return new ReportViewModel(session, session.Calculate(), new FakeReportActions(), 10);
    }

    [Test]
    public void Title_Upper()
    {
        var report = Report();
        new BalanceViewModel(report.CreateBalance(), report).Title.ShouldBe("БАЛАНСИРОВКА: П1 (BETA)");
    }

    [Test]
    public void SaveAfterReset_WritesSelectedZeta()
    {
        var report = Report();
        var vm = new BalanceViewModel(report.CreateBalance(), report);
        var damper = vm.Result.Dampers.Single();
        damper.Angle.ShouldBeGreaterThan(0);
        vm.Reset();
        vm.Progress.ShouldBe(0);
        vm.DamperRows.Single().AngleText.ShouldBe("0°");
        vm.SaveDamperResistance();
        var key = new InputKey("g-6", 0, 0, null);
        report.Session.Inputs.Get(key)!.Zeta.ShouldBe(Math.Round(DamperCurve.Zeta(damper.Angle, damper.Rectangular), 2, MidpointRounding.AwayFromZero));
        vm.Toast.ShouldBe("КМС записан в отчёт");
    }

    [Test]
    public void Save_MarksReportUnsaved_AndChangesNote()
    {
        var report = Report();
        var vm = new BalanceViewModel(report.CreateBalance(), report);
        vm.ExportNote.ShouldContain("не записан");
        vm.SaveDamperResistance();
        report.HasUnsavedInputs.ShouldBeTrue();
        vm.ExportNote.ShouldNotContain("не записан");
        report.Result.AllElements.Single(l => l.ElementId == 6).Zeta.ShouldNotBeNull();
    }

    [Test]
    public void ManualPathReport_CannotBalance()
    {
        var report = Report(manual: true);
        report.CanBalance.ShouldBeFalse();
        report.BalanceTooltip.ShouldBe("Балансировка доступна только после полного расчёта системы");
        Report().CanBalance.ShouldBeTrue();
    }

    [Test]
    public void Progress_MovesCardsBetweenBaseAndFinal()
    {
        var report = Report();
        var vm = new BalanceViewModel(report.CreateBalance(), report);
        // дроссель догружает лёгкую ветвь: критический путь тот же, меняется невязка
        var final = vm.MismatchText;
        vm.Reset();
        vm.MismatchText.ShouldNotBe(final);
        vm.MismatchOk.ShouldBeFalse();
        vm.Progress = 1;
        vm.MismatchText.ShouldBe(final);
        vm.MismatchOk.ShouldBeTrue();
        vm.PathsText.ShouldBe($"{vm.Result.BalancedCount} / {vm.Result.Paths.Count}");
    }

    [Test]
    public void Blocked_DisablesTools()
    {
        var report = Report();
        var blocked = report.CreateBalance() with { IsBlocked = true, Dampers = [] };
        var vm = new BalanceViewModel(blocked, report);
        vm.CanUseTools.ShouldBeFalse();
        vm.CriticalText.ShouldBe("—");
    }
}
