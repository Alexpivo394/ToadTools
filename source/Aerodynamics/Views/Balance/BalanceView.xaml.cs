using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Aerodynamics.Core.Balance;
using Aerodynamics.Core.Export;
using Aerodynamics.Core.Schematic;
using Aerodynamics.ViewModels;
using Aerodynamics.Views.Schematic;
using Microsoft.Win32;
using ToadTools.UI.Services;
using WpfVisibility = System.Windows.Visibility;

namespace Aerodynamics.Views.Balance;

/// <summary>
/// Окно балансировки: схема с тепловой картой, «Сбросить» / «Показать расчёт» (анимация прогресса — только отображение, Б1),
/// фильтр и подписи, клик по маркеру → строка таблицы и выделение в Revit, экспорт PNG/PDF (ошибки сообщением — Б16).
/// </summary>
public sealed partial class BalanceView
{
    private const double AnimationMs = 520;
    private readonly BalanceViewModel viewModel;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(2.4) };
    private BalanceCanvas? canvas;
    private DateTime animationStart;

    public BalanceView(BalanceViewModel viewModel)
    {
        InitializeComponent();
        ThemePreference.Apply();
        this.viewModel = viewModel;
        DataContext = viewModel;
        timer.Tick += OnTick;
        toastTimer.Tick += (_, _) =>
        {
            toastTimer.Stop();
            ToastBox.Visibility = WpfVisibility.Collapsed;
        };
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BalanceViewModel.Progress))
                Redraw();
            if (e.PropertyName == nameof(BalanceViewModel.Toast) && !string.IsNullOrEmpty(viewModel.Toast))
            {
                ToastBox.Visibility = WpfVisibility.Visible;
                toastTimer.Stop();
                toastTimer.Start();
            }
        };
        Loaded += (_, _) =>
        {
            Relayout();
            Fit();
        };
        if (viewModel.IsBlocked)
            DiagnosticsTab.IsChecked = true;
    }

    private void Relayout()
    {
        canvas = BalanceLayouter.Layout(viewModel.Result, viewModel.Report.Session.Network, viewModel.View);
        Redraw();
    }

    private void Redraw()
    {
        if (canvas is null)
            return;
        var scale = Math.Max(1, VisualTreeHelper.GetDpi(this).DpiScaleX);
        Picture.Source = BalanceRenderer.Render(viewModel, canvas, scale);
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        StopAnimation();
        viewModel.Reset();
    }

    /// <summary>Анимация «до → после»: прогресс растёт на 1/n за 520 мс на каждый дроссель; повторное нажатие — итог.</summary>
    private void OnPlay(object sender, RoutedEventArgs e)
    {
        if (timer.IsEnabled)
        {
            StopAnimation();
            viewModel.ShowFinal();
            return;
        }
        viewModel.Animating = true;
        viewModel.Progress = 0;
        animationStart = DateTime.Now;
        PlayButton.Content = "Остановить";
        timer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var total = AnimationMs * Math.Max(1, viewModel.Result.Dampers.Count);
        var s = Math.Min(1, (DateTime.Now - animationStart).TotalMilliseconds / total);
        viewModel.Progress = s * s * (3 - 2 * s);
        if (s >= 1)
        {
            StopAnimation();
            viewModel.ShowFinal();
            Fit();
        }
    }

    private void StopAnimation()
    {
        timer.Stop();
        viewModel.Animating = false;
        PlayButton.Content = "Показать расчёт";
    }

    private void OnViewChanged(object sender, SelectionChangedEventArgs e)
    {
        if (viewModel is null)
            return;
        StopAnimation();
        viewModel.View = ViewBox.SelectedIndex == 1 ? Core.Balance.BalanceView.Isometric : Core.Balance.BalanceView.Tree;
        Relayout();
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (viewModel is null)
            return;
        viewModel.Filter = (BalanceFilter)FilterBox.SelectedIndex;
        Redraw();
    }

    private void OnLabelsChanged(object sender, RoutedEventArgs e)
    {
        if (viewModel is not null)
            Redraw();
    }

    private void OnFit(object sender, RoutedEventArgs e) => Fit();

    private void Fit()
    {
        if (canvas is null || Scroller.ViewportWidth < 10 || Scroller.ViewportHeight < 10)
            return;
        ZoomSlider.Value = Math.Max(ZoomSlider.Minimum, Math.Min(ZoomSlider.Maximum,
            Math.Min(Scroller.ViewportWidth / canvas.Width, Scroller.ViewportHeight / canvas.Height) * 0.96));
        Scroller.ScrollToHome();
    }

    private void OnZoomChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (Picture is null)
            return;
        Picture.LayoutTransform = new ScaleTransform(e.NewValue, e.NewValue);
        ZoomText.Text = $"{e.NewValue * 100:0}%";
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
            return;
        ZoomSlider.Value += e.Delta > 0 ? 0.1 : -0.1;
        e.Handled = true;
    }

    /// <summary>Клик по маркеру: выделить в Revit; дроссель или решётка — выбрать строку таблицы.</summary>
    private async void OnCanvasClick(object sender, MouseButtonEventArgs e)
    {
        if (canvas is null)
            return;
        var p = e.GetPosition(Picture);
        var node = canvas.Nodes.Select(n => (Node: n, D: SchematicLayouter.Distance(n.Center, new Point2(p.X, p.Y))))
            .Where(x => x.D <= 14).OrderBy(x => x.D).Select(x => x.Node).FirstOrDefault();
        if (node is null)
            return;
        var network = viewModel.Report.Session.Network;
        if (node.Kind == BalanceNodeKind.Damper)
        {
            DampersTab.IsChecked = true;
            DamperGrid.SelectedItem = DamperGrid.Items.OfType<DamperRowViewModel>().FirstOrDefault(r => r.Damper.ElementId == node.ElementId);
            if (DamperGrid.SelectedItem is not null)
                DamperGrid.ScrollIntoView(DamperGrid.SelectedItem);
        }
        else if (node.Kind == BalanceNodeKind.Terminal)
        {
            PathsTab.IsChecked = true;
            PathGrid.SelectedItem = PathGrid.Items.OfType<BalancePathRowViewModel>().FirstOrDefault(r => r.Path.TerminalId == node.ElementId);
            if (PathGrid.SelectedItem is not null)
                PathGrid.ScrollIntoView(PathGrid.SelectedItem);
        }
        await viewModel.Report.ShowIdsAsync([network.PhysicalId(node.ElementId)]);
    }

    private async void OnDamperDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DamperGrid.SelectedItem is DamperRowViewModel row)
            await viewModel.Report.ShowIdsAsync([row.Id]);
    }

    private async void OnPathDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PathGrid.SelectedItem is BalancePathRowViewModel row)
        {
            var network = viewModel.Report.Session.Network;
            await viewModel.Report.ShowIdsAsync(row.Path.ElementIds.Select(network.PhysicalId));
        }
    }

    private async void OnDiagnosticDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var index = DiagnosticList.SelectedIndex;
        if (index >= 0 && index < viewModel.Result.Diagnostics.Count)
            await viewModel.Report.ShowIdsAsync(viewModel.Result.Diagnostics[index].ElementIds);
    }

    private void OnSave(object sender, RoutedEventArgs e) => viewModel.SaveDamperResistance();

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Экспорт берёт итог балансировки (Б1) и всю систему с подписями: холст рисуется при прогрессе 1 без фильтра,
    /// отображение окна потом возвращается как было.
    /// </summary>
    private BitmapSource FinalSchematic()
    {
        var (progress, filter, labels) = (viewModel.Progress, viewModel.Filter, viewModel.ShowLabels);
        try
        {
            viewModel.Progress = 1;
            viewModel.Filter = BalanceFilter.All;
            viewModel.ShowLabels = true;
            var layout = BalanceLayouter.Layout(viewModel.Result, viewModel.Report.Session.Network, viewModel.View);
            return BalanceRenderer.Render(viewModel, layout);
        }
        finally
        {
            viewModel.Progress = progress;
            viewModel.Filter = filter;
            viewModel.ShowLabels = labels;
        }
    }

    private void OnExportPng(object sender, RoutedEventArgs e) => Export(pdf: false);

    private void OnExportPdf(object sender, RoutedEventArgs e) => Export(pdf: true);

    private void Export(bool pdf)
    {
        var name = string.Concat((string.IsNullOrWhiteSpace(viewModel.Result.SystemName) ? "system" : viewModel.Result.SystemName)
            .Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var dialog = new SaveFileDialog
        {
            Title = pdf ? "Экспорт балансировки в PDF" : "Экспорт балансировки в PNG",
            Filter = pdf ? "PDF (*.pdf)|*.pdf" : "PNG (*.png)|*.png",
            FileName = $"Балансировка_{name}"
        };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            var schematic = FinalSchematic();
            if (pdf)
            {
                var pages = BalanceSheet.Plan(viewModel.Result.Dampers.Count, viewModel.Result.Paths.Count, schematic.Width, schematic.Height)
                    .Select((page, i) => BalanceRenderer.Sheet(viewModel, page.Schematic ? schematic : null, page, i + 1))
                    .Select(b => (b.PixelWidth, b.PixelHeight, SchematicRenderer.Rgb(b)))
                    .ToList();
                File.WriteAllBytes(dialog.FileName, PdfImage.WritePages(pages, 96));
            }
            else
            {
                var sheet = BalanceRenderer.Sheet(viewModel, schematic, new SheetPage(true, 0, 0, 0, 0), 1, allRows: true);
                File.WriteAllBytes(dialog.FileName, SchematicRenderer.Png(sheet));
            }
            viewModel.Toast = $"Сохранено: {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception ex)
        {
            viewModel.Toast = $"Не удалось выполнить экспорт: {ex.Message}";
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        timer.Stop();
        toastTimer.Stop();
        base.OnClosed(e);
    }
}
