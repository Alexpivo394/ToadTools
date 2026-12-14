using System.Windows;
using System.Windows.Interop;
using Aerodynamics.Core;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Network;
using Aerodynamics.Core.Results;
using Aerodynamics.Revit;
using Aerodynamics.Revit.Storage;
using Aerodynamics.ViewModels;
using Aerodynamics.Views;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using ToadDesign;
using ToadTools.UI.Models;
using ToadTools.UI.Progress;
using ToadTools.UI.Services;

namespace Aerodynamics;

/// <summary>
/// Сценарий команды: стартовое окно (модально) → чтение модели с прогрессом → расчёт → отчёт (немодально).
/// После отмены выбора, ошибки или «путь не найден» стартовое окно показывается снова (О1).
/// </summary>
public static class AeroLauncher
{
    private const string Title = "Аэродинамика";
    private const string LogArea = "Aerodynamics";
    private const string FittingMethod = "по умолчанию";

    public static void Run(UIApplication application)
    {
        var uiDocument = application.ActiveUIDocument;
        if (uiDocument is null || uiDocument.Document.IsFamilyDocument)
        {
            Warn("Откройте модель проекта.");
            return;
        }

        var document = uiDocument.Document;
        var model = new AeroRevitModel(document);
        var settings = new SettingsFile<AeroFormState>("Aerodynamics");
        string? status = null;

        while (true)
        {
            var start = new StartViewModel(model, settings.Load(), s => settings.Save(s));
            if (status is not null)
                start.Status = status;
            var form = new StartView(start);
            SetOwner(form, application);
            if (form.ShowDialog() != true || start.Request == StartRequest.None)
                return;

            try
            {
                status = start.Request == StartRequest.ManualPath
                    ? RunManual(application, uiDocument, model, start, settings)
                    : RunSystem(application, document, model, start, settings);
                if (status is null)
                    return;
            }
            catch (Exception ex)
            {
                ToadLog.Error(LogArea, ex);
                status = $"Не удалось выполнить расчёт: {ex.Message}";
            }
        }
    }

    /// <returns>Текст для стартового окна, если расчёт не состоялся; null — отчёт открыт.</returns>
    private static string? RunSystem(UIApplication application, Document document, IAeroModel model, StartViewModel start, SettingsFile<AeroFormState> settings)
    {
        var system = start.ResolvedSystem!;
        IReadOnlyList<AirElement> elements;
        using (var progress = ToadProgress.Show(Title, new ProgressOptions { Icon = Symbol.Wind, CanCancel = false }))
        {
            progress.Stage("Сбор элементов системы");
            elements = model.ReadSystem(system.Name, start.Mode, start.SelectedPressureParameter ?? "", (s, i, n) => Report(progress, s, i, n));
        }
        if (elements.Count == 0)
            return $"В системе «{system.Name}» не найдено элементов для расчёта.";
        return Open(application, document, model, start, settings, elements, system.Name, start.Mode == SystemListMode.BySystemName, null);
    }

    private static string? RunManual(UIApplication application, UIDocument uiDocument, IAeroModel model, StartViewModel start, SettingsFile<AeroFormState> settings)
    {
        long a, b;
        try
        {
            a = Pick(uiDocument, "Выберите начальную точку аэродинамического участка");
            b = Pick(uiDocument, "Выберите конечную точку аэродинамического участка");
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException)
        {
            return "Выбор ручного участка отменён.";
        }
        if (a == b)
            return "Начальная и конечная точки должны быть разными элементами.";

        IReadOnlyList<AirElement> elements;
        using (var progress = ToadProgress.Show(Title, new ProgressOptions { Icon = Symbol.Wind, CanCancel = false }))
        {
            progress.Stage("Сбор элементов участка");
            elements = model.ReadAround([a, b], start.SelectedPressureParameter ?? "", (s, i, n) => Report(progress, s, i, n));
        }
        var name = elements.FirstOrDefault(e => e.Id == a && !string.IsNullOrWhiteSpace(e.SystemName))?.SystemName ?? "Ручной участок";
        return Open(application, uiDocument.Document, model, start, settings, elements, name, true, (a, b));
    }

    private static string? Open(UIApplication application, Document document, IAeroModel model, StartViewModel start, SettingsFile<AeroFormState> settings,
        IReadOnlyList<AirElement> elements, string systemName, bool flagOtherSystems, (long, long)? manual)
    {
        var air = start.Air!;
        var diagnostics = new NetworkDiagnostics();
        var network = NetworkBuilder.Build(elements, diagnostics);
        var inputs = InputStorage.Load(document, systemName);
        var extra = DensityWarning(model, air, elements);
        var session = new AeroSession(network, inputs, air, FittingMethod, start.SelectedPressureParameter ?? LossSources.DefaultPressureParameter,
            systemName, flagOtherSystems, manual, extra);

        SystemResult result;
        using (var progress = ToadProgress.Show(Title, new ProgressOptions { Icon = Symbol.Wind, CanCancel = false }))
        {
            progress.Stage("Расчёт цепочек и сопротивлений");
            try
            {
                result = session.Calculate((s, i, n) => Report(progress, s, i, n));
            }
            catch (System.InvalidOperationException ex)
            {
                return ex.Message;
            }
        }

        if (start.VerboseLog)
        {
            ToadLog.Info(LogArea, $"Система «{systemName}»: элементов {elements.Count}, узлов сети {network.Elements.Count}, групп {result.Groups.Count}");
            foreach (var line in diagnostics.Lines)
                ToadLog.Info(LogArea, line);
            foreach (var m in result.Missing)
                ToadLog.Info(LogArea, $"{m.Kind} {m.ElementId}: {m.Text}");
        }

        if (manual is not null && result.Groups.Count == 0)
            return "Кратчайший путь между выбранными точками не найден. Проверьте, что элементы соединены.";

        var reportModel = new ReportViewModel(session, result, new ReportActions(document), start.Reserve ?? 10);
        var report = new ReportView(reportModel);
        SetOwner(report, application);
        report.Closed += (_, _) =>
        {
            // запас из отчёта запоминается в состоянии окна (О13)
            var state = settings.Load();
            state.ReserveText = ReportText.Percent(reportModel.ReservePercent);
            settings.Save(state);
        };
        report.Show();
        return null;
    }

    /// <summary>Потери из Revit посчитаны при плотности настроек воздуховодов; при расхождении с ρ больше 1 % — предупреждение.</summary>
    private static IReadOnlyList<MissingDataItem> DensityWarning(IAeroModel model, Core.Physics.AirProperties air, IReadOnlyList<AirElement> elements)
    {
        var revitDensity = model.DuctSettingsDensity();
        if (revitDensity <= 0 || Math.Abs(revitDensity - air.Density) / air.Density <= 0.01)
            return [];
        if (!elements.Any(e => e.RevitPressureDropPa is > 0))
            return [];
        return [new MissingDataItem(MissingDataKind.RevitDensityMismatch, 0,
            $"Потери из Revit посчитаны при плотности {ReportText.Density(revitDensity)} кг/м³, в расчёте {ReportText.Density(air.Density)} кг/м³ — они не пересчитываются")];
    }

    private static long Pick(UIDocument uiDocument, string prompt)
    {
        var reference = uiDocument.Selection.PickObject(ObjectType.Element, prompt);
        return ParameterValues.IdValue(reference.ElementId);
    }

    private static void Report(ToadProgress progress, string stage, int current, int total)
    {
        progress.Stage(stage.TrimEnd(':'));
        if (total > 0)
            progress.Report(current, total);
    }

    private static void Warn(string message) => ToadDialogService.Show(Title, message, DialogButtons.OK, DialogIcon.Warning);

    private static void SetOwner(Window window, UIApplication application) => new WindowInteropHelper(window).Owner = application.MainWindowHandle;
}
