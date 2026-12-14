namespace Aerodynamics.ViewModels;

/// <summary>Состояние стартового окна между запусками (в настройках пользователя, не в модели).</summary>
public sealed class AeroFormState
{
    public int ModeIndex { get; set; }
    public string SystemName { get; set; } = "";
    public string TemperatureText { get; set; } = "20";
    public string ReserveText { get; set; } = "10";
    public string PressureParameter { get; set; } = "";
    public bool VerboseLog { get; set; }
}
