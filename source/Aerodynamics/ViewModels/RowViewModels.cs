using Aerodynamics.Core.Results;

namespace Aerodynamics.ViewModels;

public enum MainRowKind
{
    Header,
    Element,
    Subtotal
}

/// <summary>Строка таблицы «Главная ветвь»: шапка участка, элемент или итог участка.</summary>
public sealed class MainRowViewModel(MainRowKind kind, string section, ElementRowViewModel? element, double linear, double local, double total)
{
    public MainRowKind Kind { get; } = kind;

    public bool IsElement => Kind == MainRowKind.Element;

    public ElementRowViewModel? Element { get; } = element;

    public string OrderText => Kind switch
    {
        MainRowKind.Header => $"Уч.№{section}",
        MainRowKind.Element => Element!.SectionNumber,
        _ => ""
    };

    public string SubtotalText => Kind == MainRowKind.Subtotal ? ReportText.Loss(total) + " Па" : "";

    public string SubtotalDetails => Kind == MainRowKind.Subtotal ? $"лин. {ReportText.Pa(linear)} · мест. {ReportText.Pa(local)}" : "";
}

/// <summary>Строка таблицы «Все цепочки».</summary>
public sealed class ChainRowViewModel(PathResult path, string systemType)
{
    public PathResult Path { get; } = path;

    public string Name => Path.Name;

    public string SystemType { get; } = systemType;

    public int Count => Path.Items.Count;

    public string LengthText => ReportText.Round(Path.LengthM, 2).ToString("N2", ReportText.Culture);

    public string TotalText => ReportText.Round(Path.TotalPa, 1).ToString("N1", ReportText.Culture);

    public string FlowRange
    {
        get
        {
            var flows = Path.Items.Select(i => ReportText.FlowM3H(i.Loss.FlowM3S)).ToList();
            return flows.Count == 0 ? "" : $"{flows.Min():0} - {flows.Max():0}";
        }
    }

    public int NonPositive => Path.Items.Count(i => i.Loss.TotalPa <= 0);

    public string Route
    {
        get
        {
            var ids = Path.Items.Select(i => i.Element.DisplayElementId).ToList();
            return string.Join(" -> ", ids.Take(8)) + (ids.Count > 8 ? " -> ..." : "");
        }
    }

    public IReadOnlyList<long> Ids => Path.Items.Select(i => i.Element.DisplayElementId).Distinct().ToList();
}

/// <summary>Строка «Недостающих данных»: шапка группы или элемент с текстом проблемы.</summary>
public sealed class MissingRowViewModel(MissingDataKind kind, string groupText, int count, ElementRowViewModel? element, long id, string text)
{
    public MissingDataKind Kind { get; } = kind;

    public bool IsElement => Element is not null || Id != 0;

    public ElementRowViewModel? Element { get; } = element;

    public bool HasElement => Element is not null;

    public long Id { get; } = id;

    public string TypeText => Element is null && Id == 0 ? $"{groupText} ({count})" : Element?.TypeText ?? "";

    public string IdText => Id == 0 ? "" : Id.ToString(ReportText.Culture);

    public string Text { get; } = text;
}
