using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Aerodynamics.ViewModels;
using Microsoft.Win32;
using ToadTools.UI.Models;
using ToadTools.UI.Services;

namespace Aerodynamics.Views;

public sealed partial class ReportView
{
    private readonly ReportViewModel viewModel;
    private bool closingSaved;

    public ReportView(ReportViewModel viewModel)
    {
        InitializeComponent();
        ThemePreference.Apply();
        this.viewModel = viewModel;
        DataContext = viewModel;
        viewModel.SchematicPng = () => viewModel.Schematic is { Message: null } layout
            ? Schematic.SchematicRenderer.Png(Schematic.SchematicRenderer.Render(layout))
            : null;
    }

    /// <summary>Закрытие: несохранённый ручной ввод сначала записывается в модель.</summary>
    protected override async void OnClosing(CancelEventArgs e)
    {
        if (!closingSaved && viewModel.HasUnsavedInputs)
        {
            e.Cancel = true;
            if (!await viewModel.OnClosingAsync())
            {
                var answer = ToadDialogService.Show("Аэродинамика",
                    $"{viewModel.Status}\n\nЗакрыть отчёт без сохранения? Ручной ввод будет потерян.",
                    DialogButtons.YesNo, DialogIcon.Warning);
                if (answer != "Yes")
                    return;
            }
            closingSaved = true;
            Close();
            return;
        }
        base.OnClosing(e);
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    /// <summary>Балансировка выбранной группы: ввод сохраняется в модель, отчёт сворачивается до закрытия окна балансировки.</summary>
    private bool balancing;

    private async void OnBalance(object sender, RoutedEventArgs e)
    {
        if (balancing)
            return;
        if (!viewModel.CanBalance)
        {
            viewModel.Status = "Балансировка недоступна для ручного участка. Выполните полный расчёт системы.";
            return;
        }
        balancing = true;
        try
        {
            if (viewModel.HasUnsavedInputs)
                await viewModel.SaveInputsCommand.ExecuteAsync(null);
            // окно балансировки подчинено отчёту; отчёт не сворачивается — иначе Windows прячет и подчинённое окно
            var window = new Balance.BalanceView(new BalanceViewModel(viewModel.CreateBalance(), viewModel)) { Owner = this };
            window.Closed += (_, _) =>
            {
                balancing = false;
                Activate();
            };
            window.Show();
        }
        catch (Exception ex)
        {
            balancing = false;
            ToadDialogService.Show("Аэродинамика", $"Не удалось выполнить балансировку:\n{ex.Message}", DialogButtons.OK, DialogIcon.Error);
        }
    }

    private static IEnumerable<ElementRowViewModel> MainSelection(DataGrid grid) =>
        grid.SelectedItems.OfType<MainRowViewModel>().Where(r => r.Element is not null).Select(r => r.Element!);

    private static IEnumerable<ElementRowViewModel> MissingSelection(DataGrid grid) =>
        grid.SelectedItems.OfType<MissingRowViewModel>().Where(r => r.Element is not null).Select(r => r.Element!);

    private async void Show(IEnumerable<ElementRowViewModel> rows)
    {
        var list = rows.ToList();
        await viewModel.ShowAsync(list);
        if (list.Count > 0)
            WindowState = WindowState.Minimized;
    }

    private void OnMainDoubleClick(object sender, MouseButtonEventArgs e) => Show(MainSelection(MainGrid));

    private void OnShowMainSelected(object sender, RoutedEventArgs e) => Show(MainSelection(MainGrid));

    private void OnElementDoubleClick(object sender, MouseButtonEventArgs e) => Show(ElementGrid.SelectedItems.OfType<ElementRowViewModel>());

    private void OnShowElementsSelected(object sender, RoutedEventArgs e) => Show(ElementGrid.SelectedItems.OfType<ElementRowViewModel>());

    private void OnMissingDoubleClick(object sender, MouseButtonEventArgs e) => Show(MissingSelection(MissingGrid));

    private void OnShowMissingSelected(object sender, RoutedEventArgs e) => Show(MissingSelection(MissingGrid));

    private void OnShowSelected(object sender, RoutedEventArgs e)
    {
        var rows = MainSelection(MainGrid).Concat(ElementGrid.SelectedItems.OfType<ElementRowViewModel>()).Concat(MissingSelection(MissingGrid)).ToList();
        if (rows.Count > 0)
            Show(rows);
        else
            OnShowChains(sender, e);
    }

    private async void OnChainDoubleClick(object sender, MouseButtonEventArgs e) => await viewModel.ShowChainsAsync(ChainGrid.SelectedItems.OfType<ChainRowViewModel>());

    private async void OnShowChains(object sender, RoutedEventArgs e) => await viewModel.ShowChainsAsync(ChainGrid.SelectedItems.OfType<ChainRowViewModel>());

    private void OnAcceptChain(object sender, RoutedEventArgs e)
    {
        if (ChainGrid.SelectedItem is ChainRowViewModel chain)
        {
            viewModel.AcceptAsMainChain(chain);
            MainTab.IsChecked = true;
        }
        else
        {
            viewModel.Status = "Выберите цепочку в таблице цепочек.";
        }
    }

    private async void OnCopyMainIds(object sender, RoutedEventArgs e) => await viewModel.CopyIdsAsync(MainSelection(MainGrid));

    private async void OnCopyMainRows(object sender, RoutedEventArgs e) => await viewModel.CopyRowsAsync(MainSelection(MainGrid));

    private async void OnCopyElementIds(object sender, RoutedEventArgs e) => await viewModel.CopyIdsAsync(ElementGrid.SelectedItems.OfType<ElementRowViewModel>());

    private async void OnCopyElementRows(object sender, RoutedEventArgs e) => await viewModel.CopyRowsAsync(ElementGrid.SelectedItems.OfType<ElementRowViewModel>());

    private async void OnCopyMissingIds(object sender, RoutedEventArgs e) => await viewModel.CopyIdsAsync(MissingSelection(MissingGrid));

    private async void OnCopyChainIds(object sender, RoutedEventArgs e)
    {
        var ids = ChainGrid.SelectedItems.OfType<ChainRowViewModel>().SelectMany(c => c.Ids).Distinct().ToList();
        if (ids.Count == 0)
        {
            viewModel.Status = "Выберите цепочку в таблице цепочек.";
            return;
        }
        await viewModel.CopyTextAsync(string.Join(Environment.NewLine, ids));
    }

    private void OnUnfilledClick(object sender, MouseButtonEventArgs e) => MissingTab.IsChecked = true;

    private void OnExportExcel(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Выгрузить отчёт в Excel",
            Filter = "Книга Excel (*.xlsx)|*.xlsx",
            FileName = $"Аэродинамика {string.Concat(viewModel.Session.SystemName.Split(System.IO.Path.GetInvalidFileNameChars()))}.xlsx"
        };
        if (dialog.ShowDialog(this) != true)
            return;
        viewModel.ExportExcel(dialog.FileName);
        if (!System.IO.File.Exists(dialog.FileName))
            return;
        try
        {
            Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Excel не установлен — файл всё равно сохранён
        }
    }
}
