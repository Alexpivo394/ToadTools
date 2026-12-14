using System.Globalization;
using Aerodynamics.Core.Balance;
using Aerodynamics.Core.Fittings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Aerodynamics.ViewModels;

/// <summary>Строка таблицы «Дроссели» при текущем прогрессе.</summary>
public sealed class DamperRowViewModel(DamperResult d, int angle, double maxMismatch)
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public DamperResult Damper { get; } = d;
    public string Number => Damper.Number;
    public long Id => Damper.DisplayId;
    public string TypeName => Damper.TypeName;
    public string Branches => Damper.Branches;
    public string Size => Damper.Size;
    public string Curve => Damper.Curve;
    public int Angle { get; } = angle;
    public string AngleText => $"{Angle}°";
    public double Zeta => DamperCurve.Zeta(Angle, Damper.Rectangular);
    public string ZetaText => ZetaFormat(Zeta);
    public string PressureText => (Zeta * Damper.Pd).ToString("0.#", Ru) + " Па";
    public string MismatchText => maxMismatch.ToString("0.#", Ru) + "%";
    public string Status => Angle == Damper.Angle ? Damper.Status : Angle == 0 ? "Открыт" : "Подбор…";

    public static string ZetaFormat(double zeta) => zeta >= 100 ? zeta.ToString("0", Ru) : zeta.ToString("0.##", Ru);
}

/// <summary>Строка таблицы «ВРУ / пути» при текущем прогрессе.</summary>
public sealed class BalancePathRowViewModel(BalancePath p, double finalPa, double mismatch, bool final)
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public BalancePath Path { get; } = p;
    public string Name => Path.Name;
    public long Id => Path.TerminalDisplayId;
    public string FlowText => (Path.FlowM3S * 3600).ToString("0.#", Ru);
    public string BaseText => Path.BasePa.ToString("0.#", Ru);
    public string FinalText => finalPa.ToString("0.#", Ru);
    public string MismatchText => mismatch.ToString("0.#", Ru);
    public bool IsBalanced => mismatch <= BalanceSolver.Tolerance;
    public string RequiredText => (final ? Path.RequiredPa : 0).ToString("0.#", Ru);
    public string RequiredZetaText => !final ? "" : Path.RequiredZeta is { } z ? z.ToString("0.##", Ru) : "не определено";
    public string Status => final ? Path.Status : IsBalanced ? "Отбалансировано" : "Не отбалансировано";
}

/// <summary>
/// Окно балансировки: карточки, схема и таблицы при прогрессе «до / после» (только отображение, итог не меняется — Б1),
/// запись подобранных КМС в отчёт, текст примечания экспорта (Б15).
/// </summary>
public sealed partial class BalanceViewModel : ObservableObject
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    private readonly ReportViewModel report;

    [ObservableProperty] private double _progress = 1;
    [ObservableProperty] private BalanceView _view = BalanceView.Tree;
    [ObservableProperty] private BalanceFilter _filter = BalanceFilter.All;
    [ObservableProperty] private bool _showLabels = true;
    [ObservableProperty] private string _toast = "";
    [ObservableProperty] private bool _saved;

    /// <summary>Идёт анимация: таблицы обновляются только в начале и в конце.</summary>
    public bool Animating { get; set; }

    public BalanceViewModel(BalanceResult result, ReportViewModel report)
    {
        Result = result;
        this.report = report;
        Diagnostics = result.Diagnostics.Select(d => d.Text).ToList();
    }

    public BalanceResult Result { get; }

    public ReportViewModel Report => report;

    public string Title => string.IsNullOrWhiteSpace(Result.SystemName) ? "БАЛАНСИРОВКА СИСТЕМЫ (BETA)" : $"БАЛАНСИРОВКА: {Result.SystemName.ToUpper(Ru)} (BETA)";

    private BalanceState? state;

    /// <summary>Состояние при текущем прогрессе; строится один раз на значение прогресса.</summary>
    public BalanceState State => state ??= BalanceState.At(Result, Progress);

    public bool CanUseTools => !Result.IsBlocked && Result.Dampers.Count > 0;

    public bool IsBlocked => Result.IsBlocked;

    /// <summary>Экспорт доступен и без дросселей (отчёт о невязках), но не при блоке.</summary>
    public bool CanExport => !Result.IsBlocked;

    public string CriticalText => Result.IsBlocked ? "—" : State.CriticalPa.ToString("0.#", Ru) + " Па";

    public string MismatchText => Result.IsBlocked ? "—" : State.MaxMismatch.ToString("0.#", Ru) + "%";

    public bool MismatchOk => State.MaxMismatch <= BalanceSolver.Tolerance + 1e-9;

    public string PathsText => $"{State.BalancedPaths} / {Result.Paths.Count}";

    public IReadOnlyList<string> Diagnostics { get; }

    public string CurveText => BalanceResult.CurveSource;

    /// <summary>Примечание на листе экспорта: «не записан» — только пока КМС не сохраняли (Б15).</summary>
    public string ExportNote => Saved
        ? "Характеристика Идельчика, beta. 0° — полностью открыто; КМС дросселей записан в отчёт."
        : "Характеристика Идельчика, beta. 0° — полностью открыто; расчёт не записан в модель Revit.";

    public IReadOnlyList<DamperRowViewModel> DamperRows
    {
        get
        {
            var state = State;
            var final = Progress >= 0.999999;
            return Result.Dampers.Select(d => new DamperRowViewModel(d, state.DamperAngles[d.ElementId],
                final ? d.MaxMismatch : Result.Paths.Where(p => d.Affected.Contains(p.TerminalId)).Select(p => Mismatch(p, state)).DefaultIfEmpty(0).Max())).ToList();
        }
    }

    public IReadOnlyList<BalancePathRowViewModel> PathRows
    {
        get
        {
            var state = State;
            var final = Progress >= 0.999999;
            return Result.Paths.Select(p => new BalancePathRowViewModel(p, p.BasePa + (p.FinalPa - p.BasePa) * Progress, Mismatch(p, state), final)).ToList();
        }
    }

    private double Mismatch(BalancePath p, BalanceState state)
    {
        var value = p.BasePa + (p.FinalPa - p.BasePa) * Progress;
        return state.CriticalPa > 1e-9 ? Math.Abs(state.CriticalPa - value) / state.CriticalPa * 100 : 0;
    }

    /// <summary>Исходное состояние: все заслонки открыты.</summary>
    [RelayCommand]
    public void Reset() => Progress = 0;

    [RelayCommand]
    public void ShowFinal() => Progress = 1;

    /// <summary>Подобранные КМС (из итога, не из отображения) — в ручной КМС строк отчёта.</summary>
    [RelayCommand]
    public void SaveDamperResistance()
    {
        if (Result.IsBlocked || Result.Dampers.Count == 0)
        {
            Toast = "Нет подобранных дросселей для записи в отчёт.";
            return;
        }
        int missing;
        try
        {
            missing = report.ApplyDamperZetas(Result.Dampers.Select(d => (d.ElementId, d.Zeta)));
        }
        catch (Exception ex)
        {
            Toast = $"Не удалось записать сопротивление дросселей в отчёт: {ex.Message}";
            return;
        }
        if (missing == Result.Dampers.Count)
        {
            Toast = "Не удалось сопоставить дроссели со строками отчёта.";
            return;
        }
        Saved = true;
        Toast = missing > 0 ? $"КМС записан в отчёт · не найдено: {missing}" : "КМС записан в отчёт";
    }

    partial void OnProgressChanged(double value)
    {
        state = null;
        RaiseState();
    }

    partial void OnSavedChanged(bool value) => OnPropertyChanged(nameof(ExportNote));

    private void RaiseState()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(CriticalText));
        OnPropertyChanged(nameof(MismatchText));
        OnPropertyChanged(nameof(MismatchOk));
        OnPropertyChanged(nameof(PathsText));
        // таблицы обновляются в крайних точках: при анимации не пересобираются на каждом кадре
        if (Progress <= 1e-6 || Progress >= 0.999999 || !Animating)
        {
            OnPropertyChanged(nameof(DamperRows));
            OnPropertyChanged(nameof(PathRows));
        }
    }
}
