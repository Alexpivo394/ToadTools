using Aerodynamics.Core;
using Aerodynamics.Core.Model;
using Aerodynamics.ViewModels;
using Shouldly;

namespace ToadTools.Tests.Aerodynamics;

public sealed class FakeAeroModel : IAeroModel
{
    public IReadOnlyList<SystemInfo> ListSystems(SystemListMode mode) => mode == SystemListMode.BySystemName
        ? [new SystemInfo("В1", "вытяжка", 10), new SystemInfo("П1", "приток", 20), new SystemInfo("П12", "приток", 5)]
        : [new SystemInfo("Вытяжная", "", 10), new SystemInfo("Приточная", "", 25)];

    public IReadOnlyList<string> PressureParameterNames() => ["ADSK_Потеря давления воздуха", "Потеря_Па"];

    public IReadOnlyList<AirElement> ReadSystem(string name, SystemListMode mode, string pressureParameter, Action<string, int, int>? progress) => [];

    public IReadOnlyList<AirElement> ReadAround(IReadOnlyCollection<long> seeds, string pressureParameter, Action<string, int, int>? progress) => [];

    public double DuctSettingsDensity() => 1.2;
}

public sealed class StartViewModelTests
{
    private static StartViewModel Create(AeroFormState? state = null) => new(new FakeAeroModel(), state ?? new AeroFormState(), _ => { });

    [Test]
    public void Defaults()
    {
        var vm = Create();
        vm.TemperatureText.ShouldBe("20");
        vm.ReserveText.ShouldBe("10");
        vm.SelectedPressureParameter.ShouldBe("ADSK_Потеря давления воздуха");
        vm.ModeIndex.ShouldBe(0);
        vm.Systems.Count.ShouldBe(2);
        vm.Validate().ShouldBeNull();
    }

    [Test]
    public void AirHint_UpdatesWithTemperature()
    {
        var vm = Create();
        vm.AirHint.ShouldBe("ρ = 1,204 кг/м³, μ = 1,81·10⁻⁵ Па·с");
        vm.TemperatureText = "60";
        vm.AirHint.ShouldBe("ρ = 1,060 кг/м³, μ = 2,00·10⁻⁵ Па·с");
        vm.TemperatureText = "-20,5";
        vm.Air!.TemperatureC.ShouldBe(-20.5);
    }

    [Test]
    public void Temperature_OutOfRange_Invalid()
    {
        var vm = Create();
        vm.TemperatureText = "151";
        vm.Air.ShouldBeNull();
        vm.TemperatureInvalid.ShouldBeTrue();
        vm.Validate().ShouldBe("Введите температуру воздуха от −50 до +150 °C.");
        vm.CanCalculate.ShouldBeFalse();
    }

    [Test]
    public void Reserve_Negative_Invalid()
    {
        var vm = Create();
        vm.ReserveText = "-5";
        vm.Validate().ShouldBe("Введите корректный процент запаса (0 или больше).");
    }

    [Test]
    public void RestoresSavedState()
    {
        var saved = new AeroFormState
        {
            ModeIndex = 1, SystemName = "п12", TemperatureText = "25", ReserveText = "15", PressureParameter = "потеря_па", VerboseLog = true
        };
        var vm = Create(saved);
        vm.ModeIndex.ShouldBe(1);
        vm.SelectedSystem!.Name.ShouldBe("П12");
        vm.TemperatureText.ShouldBe("25");
        vm.ReserveText.ShouldBe("15");
        vm.SelectedPressureParameter.ShouldBe("Потеря_Па");
        vm.VerboseLog.ShouldBeTrue();
    }

    [Test]
    public void SystemText_PartialMatch_SelectsSystem()
    {
        var vm = Create(new AeroFormState { ModeIndex = 1 });
        vm.SystemText = "П1";
        vm.ResolvedSystem!.Name.ShouldBe("П1");
        vm.SystemText = "12";
        vm.ResolvedSystem!.Name.ShouldBe("П12");
        vm.SystemText = "нет такой";
        vm.ResolvedSystem.ShouldBeNull();
        vm.SystemSummary.ShouldBe("Система не выбрана.");
        vm.Validate().ShouldBe("Выберите систему для расчета.");
    }

    [Test]
    public void SaveState_WritesFields()
    {
        AeroFormState? written = null;
        var vm = new StartViewModel(new FakeAeroModel(), new AeroFormState(), s => written = s);
        vm.TemperatureText = "18";
        vm.SaveState();
        written!.TemperatureText.ShouldBe("18");
        written.SystemName.ShouldBe("Вытяжная");
    }
}
