using Aerodynamics.Core;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Physics;
using Aerodynamics.Core.Results;
using Aerodynamics.Core.Schematic;
using Aerodynamics.Core.Storage;
using Aerodynamics.ViewModels;
using Shouldly;
using ToadTools.Tests.Aerodynamics.Fixtures;

namespace ToadTools.Tests.Aerodynamics;

/// <summary>Подставные действия окна отчёта: что сохранено, показано и скопировано.</summary>
public sealed class FakeReportActions : IReportActions
{
    public List<(string System, InputSet Set)> Saves { get; } = [];
    public List<IReadOnlyCollection<long>> Shown { get; } = [];
    public List<string> Copied { get; } = [];
    public SaveResult Next { get; set; } = new(SaveOutcome.Saved, null);

    public Task<SaveResult> SaveInputsAsync(string systemName, InputSet set)
    {
        Saves.Add((systemName, set));
        return Task.FromResult(Next);
    }

    public Task ShowAsync(IReadOnlyCollection<long> ids)
    {
        Shown.Add(ids);
        return Task.CompletedTask;
    }

    public Task CopyAsync(string text)
    {
        Copied.Add(text);
        return Task.CompletedTask;
    }
}

public sealed class ReportViewModelTests
{
    /// <summary>Приток с тройником; у решётки 30 нет потерь (её нужно заполнить).</summary>
    private static (ReportViewModel Vm, FakeReportActions Actions) Create(NetworkFixture? fixture = null)
    {
        var f = fixture ?? Systems.SupplyTee();
        var elements = f.Build().Select(e => e.Id == 30 ? e.With(_ => { }) : e).ToList();
        elements = elements.Select(e => e.Id != 30 ? e : new AirElement
        {
            Id = 30, UniqueId = e.UniqueId, Kind = e.Kind, Section = e.Section, FlowM3S = e.FlowM3S, SystemName = e.SystemName,
            SystemTypeName = e.SystemTypeName, Connectors = e.Connectors
        }).ToList();
        var net = NetworkBuilder.Build(elements, new NetworkDiagnostics());
        var session = new AeroSession(net, new InputSet(), AirProperties.Default, "по умолчанию", LossSources.DefaultPressureParameter, "П1", true, null);
        var actions = new FakeReportActions();
        return (new ReportViewModel(session, session.Calculate(), actions, 10), actions);
    }

    private static ElementRowViewModel Row(ReportViewModel vm, long id) => vm.MainRows.Select(r => r.Element).First(e => e?.Id == id)!;

    [Test]
    public void EditZeta_RecalculatesTotals_NoSaveCall()
    {
        var (vm, actions) = Create();
        var before = vm.TotalPa;
        Row(vm, 10).ZetaText = "1,5";
        vm.TotalPa.ShouldNotBe(before);
        Row(vm, 10).ZetaText.ShouldBe("1,5");
        Row(vm, 10).SourceText.ShouldBe(LossSources.ManualZeta);
        vm.HasUnsavedInputs.ShouldBeTrue();
        actions.Saves.ShouldBeEmpty();
    }

    [Test]
    public void EditSource_Idelchik_RecalculatesRow()
    {
        var (vm, _) = Create();
        var before = Row(vm, 10);
        var total = vm.TotalPa;
        before.Source = LossSources.Idelchik;
        var after = Row(vm, 10);
        after.Source.ShouldBe(LossSources.Idelchik);
        after.ZetaText.ShouldNotBe(before.ZetaText);
        after.TotalText.ShouldNotBe(before.TotalText);
        after.MethodText.ShouldBe("Идельчик 7-21");
        vm.TotalPa.ShouldNotBe(total);
    }

    /// <summary>
    /// Двусторонняя привязка в строке DataGrid попадает в BindingGroup строки, и триггер Default там означает Explicit:
    /// значение не дойдёт до модели, пока строка не зафиксирована (в таблице только для чтения — никогда).
    /// </summary>
    [Test]
    public void ReportGrids_TwoWayBindings_HaveExplicitTrigger()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "source", "Aerodynamics")))
            dir = dir.Parent;
        dir.ShouldNotBeNull();
        var xaml = File.ReadAllText(Path.Combine(dir.FullName, "source", "Aerodynamics", "Views", "ReportView.xaml"));
        // редактируемые элементы строки: их значение уходит в модель
        var bindings = System.Text.RegularExpressions.Regex.Matches(xaml, @"<(TextBox|ComboBox|CheckBox)\b[^>]*>")
            .Cast<System.Text.RegularExpressions.Match>()
            .SelectMany(e => System.Text.RegularExpressions.Regex.Matches(e.Value, @"(SelectedItem|Text|IsChecked|SelectedValue)=""\{Binding Element\.[^}]*\}""")
                .Cast<System.Text.RegularExpressions.Match>())
            .Select(m => m.Value).ToList();
        bindings.ShouldNotBeEmpty();
        bindings.Where(b => !b.Contains("UpdateSourceTrigger=")).ShouldBeEmpty();
    }

    [Test]
    public void EditPa_MakesZetaReadOnly_AndClearClearsIt()
    {
        var (vm, _) = Create();
        Row(vm, 10).PaText = "12.34";
        Row(vm, 10).PaText.ShouldBe("12,3");
        Row(vm, 10).ZetaReadOnly.ShouldBeTrue();
        Row(vm, 10).PaText = "";
        Row(vm, 10).ZetaReadOnly.ShouldBeFalse();
    }

    [Test]
    public async Task BulkApply_MarksUnsaved_AndCloseSaves()
    {
        var (vm, actions) = Create();
        vm.MissingRows.ShouldContain(r => r.Id == 30);
        vm.ApplyBulkPa(15).ShouldBeTrue();
        vm.Result.AllElements.Single(l => l.ElementId == 30).TotalPa.ShouldBe(15);
        vm.MissingRows.ShouldNotContain(r => r.Id == 30 && r.IsElement);
        vm.HasUnsavedInputs.ShouldBeTrue();
        await vm.OnClosingAsync();
        var save = actions.Saves.ShouldHaveSingleItem();
        save.System.ShouldBe("П1");
        save.Set.Get(new InputKey("dev-30", 0, 0, null))!.PressureLossPa.ShouldBe(15);
        vm.HasUnsavedInputs.ShouldBeFalse();
    }

    [Test]
    public void BulkZero_Rejected()
    {
        var (vm, _) = Create();
        vm.ApplyBulkPa(0).ShouldBeFalse();
        vm.Status.ShouldNotBeNullOrEmpty();
        vm.HasUnsavedInputs.ShouldBeFalse();
        vm.UndoBulkCommand.CanExecute(null).ShouldBeFalse();
    }

    [Test]
    public void Undo_RestoresAndIsDisabledAfterManualEdit()
    {
        var (vm, _) = Create();
        vm.ApplyBulkPa(15);
        vm.UndoBulkCommand.CanExecute(null).ShouldBeTrue();
        vm.UndoBulkCommand.Execute(null);
        vm.Result.AllElements.Single(l => l.ElementId == 30).TotalPa.ShouldBe(0);

        vm.ApplyBulkPa(15);
        Row(vm, 10).ZetaText = "2";
        vm.UndoBulkCommand.CanExecute(null).ShouldBeFalse();
    }

    [Test]
    public void SwitchGroup_ChangesSummaryAndMainRows()
    {
        var f = Systems.SupplyTee();
        f.SystemName = "В1";
        f.SystemType = "Вытяжная система";
        f.Duct(4, (-2, 0, 0), (-0.6, 0, 0), 0.315, 800).Terminal(40, (-2, 0, 0), 0.315, 800, pressurePa: 15).Link(4, 1, 100, 0).Link(40, 0, 4, 0);
        var (vm, _) = Create(f);
        vm.Groups.Count.ShouldBe(2);
        var firstIds = vm.MainRows.Where(r => r.IsElement).Select(r => r.Element!.Id).ToList();
        var firstTotal = vm.TotalText;
        vm.SelectedGroupIndex = 1;
        vm.MainRows.Where(r => r.IsElement).Select(r => r.Element!.Id).ShouldNotBe(firstIds);
        vm.TotalText.ShouldNotBe(firstTotal);
    }

    [Test]
    public async Task SaveBusy_KeepsInputsAndShowsMessage()
    {
        var (vm, actions) = Create();
        vm.ApplyBulkPa(15);
        actions.Next = new SaveResult(SaveOutcome.Busy, "Хранилище занято пользователем Иванов");
        await vm.SaveInputsCommand.ExecuteAsync(null);
        vm.HasUnsavedInputs.ShouldBeTrue();
        vm.Status.ShouldContain("Иванов");
    }

    [Test]
    public void ParsesCommaAndDot()
    {
        NumberText.TryParse("1,5", out var a).ShouldBeTrue();
        NumberText.TryParse(" 1.5 ", out var b).ShouldBeTrue();
        a.ShouldBe(1.5);
        b.ShouldBe(1.5);
        NumberText.TryParse("abc", out _).ShouldBeFalse();
        var (vm, _) = Create();
        vm.ReserveText = "12,5";
        vm.ReservePercent.ShouldBe(12.5);
        vm.ReserveText = "-1";
        vm.ReservePercent.ShouldBe(12.5);
        vm.Status.ShouldBe("Введите корректный процент запаса (0 или больше).");
    }

    [Test]
    public void AcceptAsMainChain_UsesChainForSummary()
    {
        var (vm, _) = Create();
        var branch = vm.ChainRows.First(c => c.Path.Items.Any(i => i.Element.Id == 30));
        vm.AcceptAsMainChain(branch);
        vm.MainRows.Where(r => r.IsElement).Select(r => r.Element!.Id).ShouldContain(30);
        vm.TotalPa.ShouldBe(branch.Path.TotalPa, 1e-9);
        Row(vm, 10).ZetaText = "1";
        vm.MainRows.Where(r => r.IsElement).Select(r => r.Element!.Id).ShouldContain(30);
    }

    [Test]
    public async Task CopyId_UsesModelId()
    {
        var (vm, actions) = Create();
        await vm.CopyIdsAsync([Row(vm, 10), Row(vm, 20)]);
        actions.Copied.ShouldHaveSingleItem().ShouldBe($"10{Environment.NewLine}20");
    }

    [Test]
    public void ElementRows_TeeOffMainPath_EditableWithMode()
    {
        var (vm, _) = Create();
        var branch = vm.ChainRows.First(c => c.Path.Items.Any(i => i.Element.Id == 30));
        vm.AcceptAsMainChain(branch);
        var tee = vm.ElementRows.Single(r => r.Element.Id == 10);
        tee.IsEditable.ShouldBeTrue();
        tee.ModeText.ShouldNotBeNullOrEmpty();
    }

    [Test]
    public async Task CloseWithFailedSave_ReportsNotSaved()
    {
        var (vm, actions) = Create();
        vm.ApplyBulkPa(15);
        actions.Next = new SaveResult(SaveOutcome.Busy, "занято");
        (await vm.OnClosingAsync()).ShouldBeFalse();
        vm.HasUnsavedInputs.ShouldBeTrue();
    }

    [Test]
    public void Schematic_BuiltForMainChain()
    {
        var (vm, _) = Create();
        var l = vm.Schematic.ShouldNotBeNull();
        l.Message.ShouldBeNull();
        l.Lines.Where(x => !x.IsBranch).Select(x => x.Node.ElementId).ShouldBe(vm.EffectiveMain!.Items.Select(i => i.Element.Id));
        l.Title.ShouldBe("Аэродинамика: П1 — схема");
    }

    [Test]
    public void Schematic_RebuiltOnReserveAndGroupSwitch()
    {
        var f = Systems.SupplyTee();
        f.SystemName = "В1";
        f.SystemType = "Вытяжная система";
        f.Duct(4, (-2, 0, 0), (-0.6, 0, 0), 0.315, 800).Terminal(40, (-2, 0, 0), 0.315, 800, pressurePa: 15).Link(4, 1, 100, 0).Link(40, 0, 4, 0);
        var (vm, _) = Create(f);
        var before = vm.Schematic!.FooterLine1;
        vm.ReserveText = "25";
        vm.Schematic!.FooterLine1.ShouldNotBe(before);
        vm.Schematic.FooterLine1.ShouldEndWith("|25%");
        var ids = vm.Schematic.Lines.Select(x => x.Node.ElementId).ToList();
        vm.SelectedGroupIndex = 1;
        vm.Schematic!.Lines.Select(x => x.Node.ElementId).ShouldNotBe(ids);
    }

    [Test]
    public void Schematic_ErrorIsShownNotThrown()
    {
        var f = Systems.SupplyTee();
        f.SystemName = "В1";
        f.SystemType = "Вытяжная система";
        f.Duct(4, (20, 0, 0), (25, 0, 0), 0.2, 300);
        var (vm, _) = Create(f);
        vm.SelectedGroupIndex = vm.Result.Groups.ToList().FindIndex(g => g.MainChain is null);
        vm.Schematic!.Message.ShouldBe("Нет элементов основной магистрали");
    }

    [Test]
    public async Task SelectOnSchematic_ShowsIds()
    {
        var (vm, actions) = Create();
        var l = vm.Schematic!;
        var tee = l.Lines.Single(x => !x.IsBranch && x.Node.ElementId == 10);
        var hit = SchematicHitTest.Hit(l, tee.SymbolCenter)!;
        await vm.SelectOnSchematicAsync(hit, wholeSection: true);
        actions.Shown.ShouldHaveSingleItem().ShouldBe([1L, 10L]);
    }
}
