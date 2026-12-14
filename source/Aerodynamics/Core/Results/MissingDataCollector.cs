using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;

namespace Aerodynamics.Core.Results;

/// <summary>Список «Недостающие данные»: элементы без потерь и требующие ввода, предупреждения о допущениях расчёта.</summary>
public static class MissingDataCollector
{
    public const string AngleDefaultedText = "Угол не задан, принят 90°";
    public const string TeeByFlowText = "Роли тройника определены по расходу";
    public const string TeeReversedText = "Тройник подключён ответвлением как стволом — проверьте КМС";
    public const string OpenConnectorText = "Не все коннекторы подключены";
    public const string NoFlowText = "Нет расхода";
    public const string RequiresInputText = "Нет КМС и потерь давления — введите КМС или Па";
    public const string NoLossText = "Падение давления меньше или равно нулю";

    /// <param name="elements">Элементы, попавшие в результат (по id).</param>
    /// <param name="losses">Потери этих элементов.</param>
    /// <param name="pathItems">Элементы всех путей (для ролей тройников).</param>
    /// <param name="systemName">Выбранная система (для предупреждения о чужих элементах).</param>
    /// <param name="extra">Готовые строки (сброшенный ввод, фильтр типа и т. п.).</param>
    public static IReadOnlyList<MissingDataItem> Collect(
        IReadOnlyDictionary<long, AirElement> elements,
        IEnumerable<ElementLoss> losses,
        IEnumerable<PathItem> pathItems,
        string systemName,
        IEnumerable<MissingDataItem>? extra = null)
    {
        var items = new List<MissingDataItem>();
        var seen = new HashSet<(MissingDataKind, long)>();
        void Add(MissingDataKind kind, long id, string text)
        {
            if (seen.Add((kind, id)))
                items.Add(new MissingDataItem(kind, id, text));
        }

        foreach (var loss in losses)
        {
            if (!elements.TryGetValue(loss.ElementId, out var e))
                continue;
            var id = e.DisplayElementId;
            if (loss.TotalPa <= 0 || loss.RequiresInput)
            {
                var text = e.IsDuct && e.FlowM3S <= 0 ? NoFlowText : loss.RequiresInput ? RequiresInputText : NoLossText;
                Add(GroupOf(e), id, text);
            }
            if (e.Kind == AirElementKind.Fitting && e.FittingKind is FittingKind.Tee or FittingKind.Tap or FittingKind.Cross && e.Connectors.Any(c => c.IsOpen))
                Add(MissingDataKind.Fitting, id, OpenConnectorText);
            if (e.AngleDefaulted)
                Add(MissingDataKind.AngleDefaulted, id, AngleDefaultedText);
            if (e.Kind != AirElementKind.Equipment && !string.IsNullOrWhiteSpace(e.SystemName) && !string.IsNullOrWhiteSpace(systemName)
                && !string.Equals(e.SystemName, systemName, StringComparison.OrdinalIgnoreCase))
                Add(MissingDataKind.OtherSystem, id, $"Элемент из системы «{e.SystemName}»");
        }

        foreach (var item in pathItems)
        {
            if (item.Roles is null)
                continue;
            if (item.Roles.Source == TeeRoleSource.FlowFallback)
                Add(MissingDataKind.TeeRolesByFlow, item.Element.DisplayElementId, TeeByFlowText);
            else if (item.Roles.Reversed)
                Add(MissingDataKind.TeeReversed, item.Element.DisplayElementId, TeeReversedText);
        }

        foreach (var x in extra ?? [])
            Add(x.Kind, x.ElementId, x.Text);

        return items.OrderBy(i => i.Kind).ThenBy(i => i.ElementId).ToList();
    }

    /// <summary>Группа элемента: ВРУ → арматура → оборудование → фасонные → воздуховоды → прочее.</summary>
    public static MissingDataKind GroupOf(AirElement e) => e.Kind switch
    {
        AirElementKind.Terminal => MissingDataKind.Terminal,
        AirElementKind.Accessory => MissingDataKind.Accessory,
        AirElementKind.Equipment => MissingDataKind.Equipment,
        AirElementKind.Fitting => MissingDataKind.Fitting,
        AirElementKind.Duct or AirElementKind.FlexDuct => MissingDataKind.Duct,
        _ => MissingDataKind.Other
    };

    public static string GroupText(MissingDataKind kind) => kind switch
    {
        MissingDataKind.Terminal => "ВРУ",
        MissingDataKind.Accessory => "Арматура",
        MissingDataKind.Equipment => "Оборудование",
        MissingDataKind.Fitting => "Фасонные",
        MissingDataKind.Duct => "Воздуховоды",
        MissingDataKind.Other => "Прочее",
        _ => "Предупреждения"
    };
}
