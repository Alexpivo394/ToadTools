using System.Windows;
using Aerodynamics.Core;
using Aerodynamics.Core.Storage;
using Aerodynamics.Revit.Storage;
using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;

namespace Aerodynamics.Revit;

/// <summary>
/// Действия немодального окна отчёта в Revit — через внешние события Toolkit: запись ручного ввода одной транзакцией
/// и выделение элементов с показом на виде (без транзакции). Создаётся внутри команды.
/// </summary>
public sealed class ReportActions(Document document) : IReportActions
{
    private readonly AsyncRequestExternalEvent<(string System, InputSet Set), SaveResult> save = new((_, x) => InputStorage.Save(document, x.System, x.Set));
    private readonly AsyncRequestExternalEvent<IReadOnlyCollection<long>, bool> show = new((app, ids) => Show(app, document, ids));

    public Task<SaveResult> SaveInputsAsync(string systemName, InputSet set) => save.RaiseAsync((systemName, set));

    public Task ShowAsync(IReadOnlyCollection<long> ids) => show.RaiseAsync(ids);

    public Task CopyAsync(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (Exception)
        {
            // буфер обмена занят другим приложением
        }
        return Task.CompletedTask;
    }

    private static bool Show(UIApplication application, Document document, IReadOnlyCollection<long> ids)
    {
        var uiDocument = application.ActiveUIDocument;
        if (uiDocument is null || !uiDocument.Document.Equals(document))
            return false;
        var existing = ids.Select(ElementReader.ToId).Where(id => document.GetElement(id) is not null).ToList();
        if (existing.Count == 0)
            return false;
        uiDocument.Selection.SetElementIds(existing);
        try
        {
            uiDocument.ShowElements(existing);
        }
        catch (Exception)
        {
            // элементы скрыты на виде — выделения достаточно
        }
        return true;
    }
}
