using Aerodynamics.Core;
using Aerodynamics.Core.Balance;
using Aerodynamics.Core.Export;
using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Results;
using Aerodynamics.Core.Schematic;
using Aerodynamics.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Aerodynamics.ViewModels;

/// <summary>
/// Окно отчёта: сводка и таблицы выбранной группы, правка КМС, Па и источника с пересчётом без Revit,
/// пакетное Па с отменой, ручная главная ветвь, запись ручного ввода в модель при закрытии и по кнопке.
/// </summary>
public sealed partial class ReportViewModel : ObservableObject
{
    public const string ReserveError = "Введите корректный процент запаса (0 или больше).";
    private const double Tiny = 1e-6;

    private readonly IReportActions actions;
    private Dictionary<InputKey, ManualInput?>? undo;
    private IReadOnlyList<long>? manualMainIds;
    private bool recalculating;

    [ObservableProperty] private SystemResult _result;
    [ObservableProperty] private int _selectedGroupIndex;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _hasUnsavedInputs;
    [ObservableProperty] private string _bulkPaText = "15";
    [ObservableProperty] private IReadOnlyList<MainRowViewModel> _mainRows = [];
    [ObservableProperty] private IReadOnlyList<ChainRowViewModel> _chainRows = [];
    [ObservableProperty] private IReadOnlyList<ElementRowViewModel> _elementRows = [];
    [ObservableProperty] private IReadOnlyList<MissingRowViewModel> _missingRows = [];
    [ObservableProperty] private PathResult? _manualMain;
    [ObservableProperty] private SchematicLayout? _schematic;
    [ObservableProperty] private string? _schematicError;
    private double reservePercent;
    private string reserveText;

    public ReportViewModel(AeroSession session, SystemResult first, IReportActions actions, double reservePercent)
    {
        Session = session;
        this.actions = actions;
        _result = first;
        this.reservePercent = reservePercent < 0 ? 10 : reservePercent;
        reserveText = ReportText.Percent(this.reservePercent);
        Rebuild();
    }

    public AeroSession Session { get; }

    public string Title => $"Аэродинамика: {Session.SystemName}";

    public IReadOnlyList<string> Groups => Result.Groups.Select(g => g.SystemTypeName).ToList();

    public bool HasSeveralGroups => Result.Groups.Count > 1;

    public GroupResult? SelectedGroup => Result.Groups.Count == 0 ? null : Result.Groups[Math.Max(0, Math.Min(SelectedGroupIndex, Result.Groups.Count - 1))];

    /// <summary>Главная ветвь для сводки: выбранная человеком цепочка, иначе главная ветвь группы.</summary>
    public PathResult? EffectiveMain => ManualMain ?? SelectedGroup?.MainChain;

    public double TotalPa => EffectiveMain?.TotalPa ?? 0;

    public string Summary => ReportText.Summary(Result, EffectiveMain, Session.ManualRange);

    public string LinearText => $"Линейные: {ReportText.Pa(EffectiveMain?.LinearPa ?? 0)}";

    public string LocalText => $"Местные: {ReportText.Pa(EffectiveMain?.LocalPa ?? 0)}";

    public string TotalText => $"Суммарная магистраль: {ReportText.Pa(TotalPa)}";

    public string ReserveAmountText => ReportText.Pa(TotalPa * ReservePercent / 100);

    public string TotalWithReserveText => $"Сумма с запасом: {ReportText.Pa(TotalPa * (1 + ReservePercent / 100))}";

    public int UnfilledCount => Result.AllElements.Count(l => l.TotalPa <= 0);

    public string UnfilledText => $"Не заполнено {UnfilledCount} · на магистрали {EffectiveMain?.Items.Count(i => i.Loss.TotalPa <= 0) ?? 0}";

    public double ReservePercent => reservePercent;

    /// <summary>Запас, %: число ≥ 0 с «,» или «.»; неверный ввод оставляет прежнее значение.</summary>
    public string ReserveText
    {
        get => reserveText;
        set
        {
            if (NumberText.TryParse(value, out var p) && p >= 0)
            {
                reservePercent = p;
                reserveText = ReportText.Percent(p);
            }
            else
            {
                Status = ReserveError;
            }
            OnPropertyChanged();
            RaiseSummary();
            BuildSchematic();
        }
    }

    partial void OnSelectedGroupIndexChanged(int value)
    {
        if (recalculating)
            return;
        ManualMain = null;
        manualMainIds = null;
        Rebuild();
    }

    // ---- правка ввода ----

    internal void EditZeta(ElementRowViewModel row, string? text)
    {
        if (!row.IsEditable)
            return;
        var input = row.Input;
        ManualInput next;
        if (string.IsNullOrWhiteSpace(text))
            next = new ManualInput(null, input?.PressureLossPa, input?.Source == LossSources.ManualZeta ? null : input?.Source);
        else if (NumberText.TryParse(text, out var z) && z >= 0)
            next = new ManualInput(ReportText.Round(z, 2), null, input?.Source == LossSources.ManualPa ? null : input?.Source);
        else
        {
            Status = "Введите КМС числом (0 или больше).";
            return;
        }
        Apply(row.Key, next, manual: true);
    }

    internal void EditPa(ElementRowViewModel row, string? text)
    {
        if (!row.IsEditable)
            return;
        var input = row.Input;
        ManualInput next;
        if (string.IsNullOrWhiteSpace(text))
            next = new ManualInput(input?.Zeta, null, input?.Source == LossSources.ManualPa ? null : input?.Source);
        else if (NumberText.TryParse(text, out var pa))
            next = pa <= Tiny
                ? new ManualInput(input?.Zeta, null, input?.Source)
                : new ManualInput(null, ReportText.Round(pa, 1), input?.Source == LossSources.ManualZeta ? null : input?.Source);
        else
        {
            Status = "Введите сопротивление числом, Па.";
            return;
        }
        Apply(row.Key, next, manual: true);
    }

    internal void EditSource(ElementRowViewModel row, string? source)
    {
        if (!row.IsEditable || string.IsNullOrWhiteSpace(source))
            return;
        var input = row.Input;
        var next = new ManualInput(
            source == LossSources.ManualZeta ? input?.Zeta : null,
            source == LossSources.ManualPa ? input?.PressureLossPa : null,
            source is LossSources.ManualPa or LossSources.ManualZeta ? null : source);
        // Выбор приходит из выпадающего списка строки: пересчёт заменяет строки таблицы, и список, отцепленный посреди
        // своего выбора, бросает исключение. Поэтому пересчёт — после того, как выбор завершится.
        if (SynchronizationContext.Current is { } context)
            context.Post(_ => Apply(row.Key, next, manual: true), null);
        else
            Apply(row.Key, next, manual: true);
    }

    private void Apply(InputKey key, ManualInput? value, bool manual)
    {
        if (manual)
        {
            undo = null;
            UndoBulkCommand.NotifyCanExecuteChanged();
        }
        Session.Inputs.Set(key, value);
        HasUnsavedInputs = true;
        Recalculate();
    }

    // ---- пакетное Па ----

    /// <summary>Па всем арматуре, решёткам и оборудованию без потерь из списка «Недостающие данные»; только &gt; 0 (О3).</summary>
    public bool ApplyBulkPa(double pa)
    {
        if (pa <= Tiny)
        {
            Status = "Пакетное сопротивление должно быть больше 0. Для очистки — «Очистить ручное Па».";
            return false;
        }
        var targets = MissingRows.Where(r => r.Element is { } e && BulkEligible(e)).Select(r => r.Element!).ToList();
        if (targets.Count == 0)
        {
            Status = "В списке нет арматуры, решёток и оборудования без потерь.";
            return false;
        }
        var snapshot = new Dictionary<InputKey, ManualInput?>();
        foreach (var row in targets)
        {
            snapshot[row.Key] = row.Input;
            Session.Inputs.Set(row.Key, new ManualInput(null, ReportText.Round(pa, 1), row.Input?.Source));
        }
        undo = snapshot;
        UndoBulkCommand.NotifyCanExecuteChanged();
        HasUnsavedInputs = true;
        Status = $"Сопротивление {ReportText.Pa(pa)} записано элементам: {targets.Count}.";
        Recalculate();
        return true;
    }

    [RelayCommand]
    private void ApplyBulk()
    {
        if (NumberText.TryParse(BulkPaText, out var pa))
            ApplyBulkPa(pa);
        else
            Status = "Введите сопротивление числом, Па.";
    }

    /// <summary>Отмена последнего пакетного Па — доступна до следующей ручной правки (О4).</summary>
    [RelayCommand(CanExecute = nameof(CanUndoBulk))]
    private void UndoBulk()
    {
        if (undo is null)
            return;
        foreach (var (key, value) in undo)
            Session.Inputs.Set(key, value);
        undo = null;
        UndoBulkCommand.NotifyCanExecuteChanged();
        HasUnsavedInputs = true;
        Status = "Пакетное сопротивление отменено.";
        Recalculate();
    }

    private bool CanUndoBulk() => undo is not null;

    [RelayCommand]
    private void ClearManualPa()
    {
        var count = 0;
        foreach (var row in ElementRows.Concat(MainRows.Where(r => r.IsElement).Select(r => r.Element!)))
        {
            if (row.Input?.HasPressure != true || row.Element.Kind is not (AirElementKind.Accessory or AirElementKind.Terminal or AirElementKind.Equipment))
                continue;
            Session.Inputs.Set(row.Key, new ManualInput(row.Input.Zeta, null, row.Input.Source));
            count++;
        }
        if (count == 0)
        {
            Status = "Ручного сопротивления у арматуры, решёток и оборудования нет.";
            return;
        }
        undo = null;
        UndoBulkCommand.NotifyCanExecuteChanged();
        HasUnsavedInputs = true;
        Status = $"Ручное сопротивление очищено: {count}.";
        Recalculate();
    }

    private static bool BulkEligible(ElementRowViewModel row) =>
        row.Element.Kind is AirElementKind.Accessory or AirElementKind.Terminal or AirElementKind.Equipment
        && row.Loss.TotalPa <= 0 && row.Loss.Zeta is null && row.Input?.HasPressure != true && row.Loss.Status != ElementStatus.RevitParameter;

    // ---- главная ветвь вручную ----

    public void AcceptAsMainChain(ChainRowViewModel chain)
    {
        ManualMain = chain.Path;
        manualMainIds = chain.Path.Items.Select(i => i.Element.Id).ToList();
        Status = "Выбранная цепочка назначена главной ветвью.";
        Rebuild();
    }

    // ---- Revit, буфер, Excel ----

    public Task ShowAsync(IEnumerable<ElementRowViewModel> rows)
    {
        var ids = rows.Select(r => r.Id).Distinct().ToList();
        if (ids.Count == 0)
        {
            Status = "Выберите строку отчёта.";
            return Task.CompletedTask;
        }
        return actions.ShowAsync(ids);
    }

    /// <summary>Выделить элементы модели по id (из окна балансировки).</summary>
    public Task ShowIdsAsync(IEnumerable<long> ids)
    {
        var list = ids.Where(id => id != 0).Distinct().ToList();
        return list.Count == 0 ? Task.CompletedTask : actions.ShowAsync(list);
    }

    public Task ShowChainsAsync(IEnumerable<ChainRowViewModel> chains)
    {
        var ids = chains.SelectMany(c => c.Ids).Distinct().ToList();
        if (ids.Count == 0)
        {
            Status = "Выберите цепочку в таблице цепочек.";
            return Task.CompletedTask;
        }
        return actions.ShowAsync(ids);
    }

    [RelayCommand]
    private Task ShowMain()
    {
        var ids = EffectiveMain?.Items.Select(i => i.Element.DisplayElementId).Distinct().ToList() ?? [];
        if (ids.Count == 0)
        {
            Status = "Главная ветвь не найдена.";
            return Task.CompletedTask;
        }
        return actions.ShowAsync(ids);
    }

    /// <summary>Id элементов модели по одному на строку (у участка — id воздуховода, О6).</summary>
    public Task CopyIdsAsync(IEnumerable<ElementRowViewModel> rows)
    {
        var ids = rows.Select(r => r.Id).Distinct().ToList();
        if (ids.Count == 0)
        {
            Status = "Выберите строку с элементом.";
            return Task.CompletedTask;
        }
        return actions.CopyAsync(string.Join(Environment.NewLine, ids));
    }

    public Task CopyTextAsync(string text) => actions.CopyAsync(text);

    public Task CopyRowsAsync(IEnumerable<ElementRowViewModel> rows)
    {
        var lines = rows.Select(r => string.Join("\t", r.Id, r.TypeText, r.SizeText, r.FlowText, r.VelocityText, r.TotalText, r.SourceText)).ToList();
        if (lines.Count == 0)
        {
            Status = "Выберите строку для копирования.";
            return Task.CompletedTask;
        }
        return actions.CopyAsync(string.Join(Environment.NewLine, lines));
    }

    /// <summary>Картинка схемы для Excel (рисует окно: растр строится в WPF).</summary>
    public Func<byte[]?>? SchematicPng { get; set; }

    public void ExportExcel(string path)
    {
        if (SelectedGroup is null)
        {
            Status = "Нет результата для выгрузки.";
            return;
        }
        try
        {
            byte[]? png = null;
            try
            {
                png = SchematicPng?.Invoke();
            }
            catch (Exception)
            {
                // без картинки отчёт всё равно нужен
            }
            ExcelReport.Save(path, Result, SelectedGroup, ManualMain, ReservePercent, png);
            Status = $"Отчёт сохранён: {path}";
        }
        catch (Exception ex)
        {
            Status = $"Не удалось сохранить Excel: {ex.Message}";
        }
    }

    // ---- балансировка ----

    /// <summary>Балансировка — только после полного расчёта системы и при найденной главной ветви группы.</summary>
    public bool CanBalance => !Session.IsManual && SelectedGroup?.MainChain is not null;

    public string BalanceTooltip => CanBalance
        ? "Подобрать углы дросселей при фиксированных проектных расходах (beta)"
        : "Балансировка доступна только после полного расчёта системы";

    /// <summary>Балансировка выбранной группы по текущему расчёту.</summary>
    public BalanceResult CreateBalance() =>
        BalanceSolver.Solve(Session.Network, SelectedGroup!, Result.AllElements.GroupBy(l => l.ElementId).ToDictionary(g => g.Key, g => g.First()),
            Session.Air, Session.SystemName);

    /// <summary>Подобранные КМС дросселей — в ручной КМС отчёта (округление до 0,01); возвращает число ненайденных.</summary>
    public int ApplyDamperZetas(IEnumerable<(long ElementId, double Zeta)> zetas)
    {
        var missing = 0;
        var applied = 0;
        foreach (var (id, zeta) in zetas)
        {
            if (!Session.Network.Contains(id))
            {
                missing++;
                continue;
            }
            Session.Inputs.Set(InputKey.For(Session.Network.Get(id), null), new ManualInput(ReportText.Round(zeta, 2), null, null));
            applied++;
        }
        if (applied > 0)
        {
            undo = null;
            UndoBulkCommand.NotifyCanExecuteChanged();
            HasUnsavedInputs = true;
            Status = $"КМС дросселей записан в отчёт: {applied}.";
            Recalculate();
        }
        return missing;
    }

    // ---- запись в модель ----

    [RelayCommand]
    private async Task SaveInputs()
    {
        if (!HasUnsavedInputs)
        {
            Status = "Несохранённого ручного ввода нет.";
            return;
        }
        SaveResult result;
        try
        {
            result = await actions.SaveInputsAsync(Session.SystemName, Session.Inputs);
        }
        catch (Exception ex)
        {
            result = new SaveResult(SaveOutcome.Failed, $"Не удалось сохранить ручной ввод: {ex.Message}");
        }
        if (result.Outcome == SaveOutcome.Saved)
        {
            Session.Inputs.ClearChanged();
            HasUnsavedInputs = false;
            Status = result.Message ?? "Ручной ввод сохранён в модели.";
            return;
        }
        Status = result.Message ?? result.Outcome switch
        {
            SaveOutcome.Busy => "Хранилище ручного ввода занято другим пользователем — ввод не сохранён.",
            SaveOutcome.ReadOnly => "Модель открыта только для чтения — ввод не сохранён.",
            _ => "Не удалось сохранить ручной ввод."
        };
    }

    /// <summary>Закрытие окна: несохранённый ввод записывается в модель (О2).</summary>
    /// <returns>false — ввод записать не удалось, он остался только в окне.</returns>
    public async Task<bool> OnClosingAsync()
    {
        if (HasUnsavedInputs)
            await SaveInputsCommand.ExecuteAsync(null);
        return !HasUnsavedInputs;
    }

    // ---- пересчёт и строки ----

    private void Recalculate()
    {
        var index = SelectedGroupIndex;
        Result = Session.Calculate();
        if (index >= Result.Groups.Count)
        {
            recalculating = true;
            SelectedGroupIndex = 0;
            recalculating = false;
        }
        if (manualMainIds is not null)
        {
            var same = SelectedGroup?.AllChains.FirstOrDefault(c => c.Items.Select(i => i.Element.Id).SequenceEqual(manualMainIds));
            if (same is null)
            {
                ManualMain = null;
                manualMainIds = null;
                Status = "Ручная главная ветвь сброшена: после пересчёта такой цепочки нет.";
            }
            else
            {
                ManualMain = same;
            }
        }
        Rebuild();
    }

    private void Rebuild()
    {
        var main = EffectiveMain;
        var rows = new List<MainRowViewModel>();
        var mainRows = new Dictionary<long, ElementRowViewModel>();
        if (main is not null)
        {
            string? section = null;
            List<PathItem> group = [];
            void Flush()
            {
                if (section is null)
                    return;
                rows.Add(new MainRowViewModel(MainRowKind.Subtotal, section, null, group.Sum(i => i.Loss.LinearPa), group.Sum(i => i.Loss.LocalPa), group.Sum(i => i.Loss.TotalPa)));
            }
            foreach (var item in main.Items)
            {
                var n = item.SectionNumber.Split('.')[0];
                if (n != section)
                {
                    Flush();
                    section = n;
                    group = [];
                    rows.Add(new MainRowViewModel(MainRowKind.Header, n, null, 0, 0, 0));
                }
                group.Add(item);
                var row = RowFor(item);
                mainRows[item.Element.Id] = row;
                rows.Add(new MainRowViewModel(MainRowKind.Element, n, row, 0, 0, 0));
            }
            Flush();
        }
        MainRows = rows;
        ChainRows = SelectedGroup?.AllChains.Select(c => new ChainRowViewModel(c, SelectedGroup.SystemTypeName)).ToList() ?? [];

        // Вне главной ветви — в контексте самого нагруженного пути через элемент (там известен режим тройника и врезки).
        var pathRows = new Dictionary<long, ElementRowViewModel>();
        var otherChains = (SelectedGroup?.AllChains ?? []).OrderByDescending(c => c.TotalPa)
            .Concat(Result.Groups.Where(g => g != SelectedGroup).SelectMany(g => g.AllChains).OrderByDescending(c => c.TotalPa));
        foreach (var chain in otherChains)
        foreach (var item in chain.Items)
            if (!mainRows.ContainsKey(item.Element.Id) && !pathRows.ContainsKey(item.Element.Id))
                pathRows[item.Element.Id] = RowFor(item, "");
        var all = Result.AllElements
            .Where(l => Session.Network.Contains(l.ElementId))
            .Select(l => mainRows.TryGetValue(l.ElementId, out var r) ? r
                : pathRows.TryGetValue(l.ElementId, out var p) ? p
                : new ElementRowViewModel(this, Session.Network.Get(l.ElementId), l, null, false, ""))
            .ToList();
        ElementRows = all;
        MissingRows = BuildMissing(all);
        RaiseSummary();
        BuildSchematic();
    }

    /// <summary>Схема эффективной главной ветви; ошибка построения — текстом в области схемы (С18).</summary>
    private void BuildSchematic()
    {
        try
        {
            var main = EffectiveMain;
            var model = main is null
                ? new SchematicModel($"{Title} — схема", Session.SystemName, [], [], 0, ReservePercent, 0)
                : SchematicBuilder.Build(main, Session.Network, $"{Title} — схема", Session.SystemName, ReservePercent);
            Schematic = SchematicLayouter.Layout(model);
            SchematicError = null;
        }
        catch (Exception ex)
        {
            Schematic = null;
            SchematicError = $"Не удалось построить схему: {ex.Message}";
        }
    }

    /// <summary>Клик по схеме: элемент, участок (Ctrl или номерок) или элемент ответвления — выделение в Revit (С11).</summary>
    public Task SelectOnSchematicAsync(SchematicHit hit, bool wholeSection)
    {
        if (Schematic is null)
            return Task.CompletedTask;
        var ids = SchematicHitTest.Selection(Schematic, hit, wholeSection);
        if (ids.Count == 0)
        {
            Status = "Не удалось найти элементы участка в модели.";
            return Task.CompletedTask;
        }
        return actions.ShowAsync(ids);
    }

    private ElementRowViewModel RowFor(PathItem item, string? section = null)
    {
        FlowMode? mode = item.Roles?.Mode ?? (item.Element.FittingKind == FittingKind.Tap ? item.Context?.Mode : null);
        return new ElementRowViewModel(this, item.Element, item.Loss, mode, true, section ?? item.SectionNumber);
    }

    private List<MissingRowViewModel> BuildMissing(List<ElementRowViewModel> all)
    {
        var byId = all.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        var rows = new List<MissingRowViewModel>();
        foreach (var group in Result.Missing.GroupBy(m => m.Kind).OrderBy(g => g.Key))
        {
            var items = group.OrderBy(m => m.ElementId).ToList();
            var groupText = MissingDataCollector.GroupText(group.Key);
            rows.Add(new MissingRowViewModel(group.Key, groupText, items.Count, null, 0, ""));
            foreach (var m in items)
                rows.Add(new MissingRowViewModel(group.Key, groupText, 0, byId.TryGetValue(m.ElementId, out var r) ? r : null, m.ElementId, m.Text));
        }
        return rows;
    }

    private void RaiseSummary()
    {
        OnPropertyChanged(nameof(Groups));
        OnPropertyChanged(nameof(HasSeveralGroups));
        OnPropertyChanged(nameof(SelectedGroup));
        OnPropertyChanged(nameof(EffectiveMain));
        OnPropertyChanged(nameof(TotalPa));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(LinearText));
        OnPropertyChanged(nameof(LocalText));
        OnPropertyChanged(nameof(TotalText));
        OnPropertyChanged(nameof(ReserveAmountText));
        OnPropertyChanged(nameof(TotalWithReserveText));
        OnPropertyChanged(nameof(UnfilledCount));
        OnPropertyChanged(nameof(UnfilledText));
        OnPropertyChanged(nameof(CanBalance));
        OnPropertyChanged(nameof(BalanceTooltip));
    }
}
