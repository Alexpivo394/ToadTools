using Aerodynamics.Core;
using Aerodynamics.Core.Physics;
using Aerodynamics.Core.Results;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Aerodynamics.ViewModels;

/// <summary>Что человек выбрал в стартовом окне.</summary>
public enum StartRequest
{
    None,
    Calculate,
    ManualPath
}

/// <summary>
/// Стартовое окно: способ разбиения на системы, система (выбор или ввод с поиском), температура воздуха с подсказкой ρ и μ,
/// запас, параметр потерь устройств, подробный журнал.
/// </summary>
public sealed partial class StartViewModel : ObservableObject
{
    public const string SystemError = "Выберите систему для расчета.";
    public const string TemperatureError = "Введите температуру воздуха от −50 до +150 °C.";
    public const string ReserveError = "Введите корректный процент запаса (0 или больше).";

    private readonly IAeroModel model;
    private readonly Action<AeroFormState> save;

    [ObservableProperty] private IReadOnlyList<SystemInfo> _systems = [];
    [ObservableProperty] private SystemInfo? _selectedSystem;
    [ObservableProperty] private string _systemText = "";
    [ObservableProperty] private int _modeIndex;
    [ObservableProperty] private string _temperatureText;
    [ObservableProperty] private string _reserveText;
    [ObservableProperty] private string? _selectedPressureParameter;
    [ObservableProperty] private bool _verboseLog;
    [ObservableProperty] private string _status = "";

    public StartViewModel(IAeroModel model, AeroFormState state, Action<AeroFormState> save)
    {
        this.model = model;
        this.save = save;
        _modeIndex = state.ModeIndex is 0 or 1 ? state.ModeIndex : 0;
        _temperatureText = string.IsNullOrWhiteSpace(state.TemperatureText) ? "20" : state.TemperatureText;
        _reserveText = string.IsNullOrWhiteSpace(state.ReserveText) ? "10" : state.ReserveText;
        _verboseLog = state.VerboseLog;

        PressureParameters = model.PressureParameterNames();
        _selectedPressureParameter = PressureParameters.FirstOrDefault(p => string.Equals(p, state.PressureParameter, StringComparison.CurrentCultureIgnoreCase))
                                     ?? PressureParameters.FirstOrDefault(p => p == LossSources.DefaultPressureParameter)
                                     ?? PressureParameters.FirstOrDefault();
        LoadSystems(state.SystemName);
    }

    public IReadOnlyList<string> Modes { get; } = ["Тип системы", "Имя системы"];

    public SystemListMode Mode => ModeIndex == 1 ? SystemListMode.BySystemName : SystemListMode.BySystemType;

    public IReadOnlyList<string> PressureParameters { get; }

    public StartRequest Request { get; private set; }

    public event EventHandler? Finished;

    /// <summary>Система к расчёту: выбранная, иначе введённая (точное имя, затем первое содержащее текст).</summary>
    public SystemInfo? ResolvedSystem
    {
        get
        {
            var text = SystemText.Trim();
            if (SelectedSystem is not null && (text.Length == 0 || string.Equals(SelectedSystem.Name, text, StringComparison.CurrentCultureIgnoreCase)))
                return SelectedSystem;
            if (text.Length == 0)
                return null;
            return Systems.FirstOrDefault(s => string.Equals(s.Name, text, StringComparison.CurrentCultureIgnoreCase))
                   ?? Systems.FirstOrDefault(s => s.Name.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0);
        }
    }

    public string SystemSummary => ResolvedSystem is { } s ? $"{s.Summary}" : "Система не выбрана.";

    /// <summary>Свойства воздуха при введённой температуре; null, если ввод неверен.</summary>
    public AirProperties? Air =>
        NumberText.TryParse(TemperatureText, out var t) && t >= AirProperties.MinTemperatureC && t <= AirProperties.MaxTemperatureC
            ? AirProperties.FromTemperature(t)
            : null;

    public bool TemperatureInvalid => Air is null;

    public string AirHint => Air is { } air ? ReportText.AirHint(air) : TemperatureError;

    public double? Reserve => NumberText.TryParse(ReserveText, out var r) && r >= 0 ? r : null;

    public bool CanCalculate => Validate() is null;

    public bool CanPickManual => ValidateManual() is null;

    /// <summary>Тексты ошибок ввода (03 §2.5); null — можно считать.</summary>
    public string? Validate() => ResolvedSystem is null ? SystemError : ValidateManual();

    public string? ValidateManual() => Air is null ? TemperatureError : Reserve is null ? ReserveError : null;

    public void SaveState() => save(new AeroFormState
    {
        ModeIndex = ModeIndex,
        SystemName = ResolvedSystem?.Name ?? SystemText,
        TemperatureText = TemperatureText,
        ReserveText = ReserveText,
        PressureParameter = SelectedPressureParameter ?? "",
        VerboseLog = VerboseLog
    });

    [RelayCommand]
    private void Calculate()
    {
        var error = Validate();
        if (error is not null)
        {
            Status = error;
            return;
        }
        Finish(StartRequest.Calculate);
    }

    [RelayCommand]
    private void PickManual()
    {
        var error = ValidateManual();
        if (error is not null)
        {
            Status = error;
            return;
        }
        Finish(StartRequest.ManualPath);
    }

    private void Finish(StartRequest request)
    {
        SaveState();
        Request = request;
        Finished?.Invoke(this, EventArgs.Empty);
    }

    partial void OnModeIndexChanged(int value) => LoadSystems(SelectedSystem?.Name ?? SystemText);

    partial void OnSelectedSystemChanged(SystemInfo? value)
    {
        if (value is not null && !string.Equals(SystemText, value.Name, StringComparison.CurrentCulture))
            SystemText = value.Name;
        RaiseInputs();
    }

    partial void OnSystemTextChanged(string value) => RaiseInputs();

    partial void OnTemperatureTextChanged(string value) => RaiseInputs();

    partial void OnReserveTextChanged(string value) => RaiseInputs();

    private void LoadSystems(string? preferred)
    {
        try
        {
            Systems = model.ListSystems(Mode);
        }
        catch (Exception ex)
        {
            Systems = [];
            Status = $"Не удалось загрузить системы: {ex.Message}";
            return;
        }
        var match = Systems.FirstOrDefault(s => string.Equals(s.Name, preferred, StringComparison.CurrentCultureIgnoreCase)) ?? Systems.FirstOrDefault();
        SelectedSystem = match;
        SystemText = match?.Name ?? "";
        Status = Systems.Count > 0
            ? $"Найдено систем: {Systems.Count}"
            : Mode == SystemListMode.BySystemName
                ? "В модели нет элементов с именем системы. Можно выбрать ручной участок."
                : "В модели нет элементов с типом системы. Можно выбрать ручной участок.";
    }

    private void RaiseInputs()
    {
        OnPropertyChanged(nameof(ResolvedSystem));
        OnPropertyChanged(nameof(SystemSummary));
        OnPropertyChanged(nameof(Air));
        OnPropertyChanged(nameof(TemperatureInvalid));
        OnPropertyChanged(nameof(AirHint));
        OnPropertyChanged(nameof(Reserve));
        OnPropertyChanged(nameof(CanCalculate));
        OnPropertyChanged(nameof(CanPickManual));
    }
}
