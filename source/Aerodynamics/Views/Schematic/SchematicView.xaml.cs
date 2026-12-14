using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Aerodynamics.Core.Export;
using Aerodynamics.Core.Schematic;
using Aerodynamics.ViewModels;
using Microsoft.Win32;
using WpfVisibility = System.Windows.Visibility;

namespace Aerodynamics.Views.Schematic;

/// <summary>
/// Схема в отчёте: растр по раскладке модели окна, масштаб (кнопки, Ctrl+колесо, «Подогнать»), подсказка, клик → выделение,
/// копирование и PNG/PDF. Масштаб сохраняется при перестроении схемы; окно по клику не сворачивается (С20).
/// </summary>
public sealed partial class SchematicView
{
    private const double PdfDpi = 200;
    private ReportViewModel? viewModel;
    private BitmapSource? bitmap;
    private double zoom = 1;
    private SchematicHit? lastHit;

    private bool dirty = true;

    public SchematicView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as ReportViewModel);
        // растр строится, только когда раздел виден: правки в таблицах не перерисовывают скрытую схему
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && dirty)
                Redraw();
        };
    }

    /// <summary>Множитель растра под масштаб экрана — схема не размывается при 125–150 %.</summary>
    private double ScreenScale => Math.Max(1, VisualTreeHelper.GetDpi(this).DpiScaleX);

    private void Attach(ReportViewModel? vm)
    {
        if (viewModel is not null)
            viewModel.PropertyChanged -= OnViewModelChanged;
        viewModel = vm;
        if (vm is not null)
            vm.PropertyChanged += OnViewModelChanged;
        Redraw();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ReportViewModel.Schematic) or nameof(ReportViewModel.SchematicError))
            Redraw();
    }

    private void Redraw()
    {
        if (!IsVisible)
        {
            dirty = true;
            return;
        }
        dirty = false;
        HideHover();
        var layout = viewModel?.Schematic;
        var error = viewModel?.SchematicError;
        try
        {
            bitmap = layout is null ? null : SchematicRenderer.Render(layout, ScreenScale);
        }
        catch (Exception ex)
        {
            bitmap = null;
            error = $"Не удалось нарисовать схему: {ex.Message}";
        }
        Picture.Source = bitmap;
        ApplyZoom();
        ErrorText.Text = error ?? "";
        ErrorText.Visibility = string.IsNullOrEmpty(error) ? WpfVisibility.Collapsed : WpfVisibility.Visible;
    }

    private void ApplyZoom()
    {
        zoom = Math.Max(0.35, Math.Min(4.0, zoom));
        Picture.LayoutTransform = new ScaleTransform(zoom, zoom);
    }

    private void OnZoomIn(object sender, RoutedEventArgs e)
    {
        zoom *= 1.2;
        ApplyZoom();
    }

    private void OnZoomOut(object sender, RoutedEventArgs e)
    {
        zoom /= 1.2;
        ApplyZoom();
    }

    private void OnFit(object sender, RoutedEventArgs e)
    {
        if (bitmap is null || Scroller.ViewportWidth < 8 || Scroller.ViewportHeight < 8)
            zoom = 1;
        else
            zoom = Math.Min(Scroller.ViewportWidth / bitmap.Width, Scroller.ViewportHeight / bitmap.Height);
        ApplyZoom();
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
            return;
        zoom *= e.Delta > 0 ? 1.15 : 20.0 / 23;
        ApplyZoom();
        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var layout = viewModel?.Schematic;
        if (layout is null)
            return;
        var p = e.GetPosition(Picture);
        var hit = SchematicHitTest.Hit(layout, new Point2(p.X, p.Y));
        if (hit is null)
        {
            HideHover();
            return;
        }
        lastHit = hit;
        HoverTitle.Text = hit.Hover.Title;
        HoverSize.Text = "Сечение: " + hit.Hover.Size;
        HoverFlow.Text = "Расход: " + hit.Hover.Flow;
        HoverVelocity.Text = "Скорость: " + hit.Hover.Velocity;
        HoverLoss.Text = "ΔP: " + hit.Hover.Loss;
        HoverCard.Visibility = WpfVisibility.Visible;
        HoverCard.UpdateLayout();
        // С10: и обычное положение, и отражение — в координатах с учётом масштаба
        var width = Picture.ActualWidth * zoom;
        var height = Picture.ActualHeight * zoom;
        var left = hit.Anchor.X * zoom;
        var top = hit.Anchor.Y * zoom;
        if (left + HoverCard.ActualWidth > width - 4)
            left = Math.Max(4, left - HoverCard.ActualWidth - 28);
        if (top + HoverCard.ActualHeight > height - 4)
            top = Math.Max(4, top - HoverCard.ActualHeight);
        HoverCard.Margin = new Thickness(Math.Max(4, left), Math.Max(4, top), 0, 0);
    }

    private void OnMouseLeave(object sender, MouseEventArgs e) => HideHover();

    private void HideHover()
    {
        HoverCard.Visibility = WpfVisibility.Collapsed;
        lastHit = null;
    }

    private async void OnClick(object sender, MouseButtonEventArgs e)
    {
        var layout = viewModel?.Schematic;
        if (layout is null || viewModel is null)
            return;
        var p = e.GetPosition(Picture);
        var hit = SchematicHitTest.Hit(layout, new Point2(p.X, p.Y)) ?? lastHit;
        if (hit is null)
            return;
        e.Handled = true;
        await viewModel.SelectOnSchematicAsync(hit, (Keyboard.Modifiers & ModifierKeys.Control) != 0);
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (bitmap is null)
        {
            Status("Схема пуста — копировать нечего.");
            return;
        }
        try
        {
            Clipboard.SetImage(bitmap);
            Status("Схема скопирована в буфер обмена.");
        }
        catch (Exception ex)
        {
            Status($"Не удалось скопировать схему: {ex.Message}");
        }
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var layout = viewModel?.Schematic;
        if (layout is null || viewModel is null)
        {
            Status("Схема пуста — сохранять нечего.");
            return;
        }
        var name = string.Concat((string.IsNullOrWhiteSpace(viewModel.Session.SystemName) ? "system" : viewModel.Session.SystemName)
            .Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var dialog = new SaveFileDialog
        {
            Title = "Сохранить схему",
            Filter = "PNG (*.png)|*.png|PDF (*.pdf)|*.pdf",
            DefaultExt = ".png",
            FileName = $"Принципиальная_схема_{name}"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            return;
        try
        {
            var pdf = dialog.FilterIndex == 2 || dialog.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
            if (pdf)
            {
                var path = Path.ChangeExtension(dialog.FileName, ".pdf");
                var hi = SchematicRenderer.Render(layout, PdfDpi / 96);
                File.WriteAllBytes(path, PdfImage.Write(hi.PixelWidth, hi.PixelHeight, SchematicRenderer.Rgb(hi), PdfDpi));
                Status($"Схема сохранена: {path}");
            }
            else
            {
                var path = Path.ChangeExtension(dialog.FileName, ".png");
                File.WriteAllBytes(path, SchematicRenderer.Png(bitmap ?? SchematicRenderer.Render(layout)));
                Status($"Схема сохранена: {path}");
            }
        }
        catch (Exception ex)
        {
            Status($"Не удалось сохранить схему: {ex.Message}");
        }
    }

    private void Status(string text)
    {
        if (viewModel is not null)
            viewModel.Status = text;
    }
}
