using Aerodynamics.Core.Fittings;
using Aerodynamics.Core.Model;
using Aerodynamics.Core.Results;
using Aerodynamics.Core.Storage;

namespace Aerodynamics.ViewModels;

/// <summary>Строка элемента в таблицах отчёта; правка КМС, Па и источника уходит в модель отчёта.</summary>
public sealed class ElementRowViewModel
{
    private readonly ReportViewModel owner;

    public ElementRowViewModel(ReportViewModel owner, AirElement element, ElementLoss loss, FlowMode? mode, bool modeKnown, string sectionNumber)
    {
        this.owner = owner;
        Element = element;
        Loss = loss;
        Mode = mode;
        SectionNumber = sectionNumber;
        Input = owner.Session.Inputs.Get(InputKey.For(element, mode));
        IsEditable = modeKnown || element.Kind != AirElementKind.Fitting || element.FittingKind is not (FittingKind.Tee or FittingKind.Tap);
        SourceChoices = LossSources.Choices(element, Input?.HasPressure == true, Input?.Zeta is not null);
    }

    public AirElement Element { get; }

    public ElementLoss Loss { get; }

    public FlowMode? Mode { get; }

    public ManualInput? Input { get; }

    public InputKey Key => InputKey.For(Element, Mode);

    /// <summary>Id элемента модели (у участка — id воздуховода).</summary>
    public long Id => Element.DisplayElementId;

    public string SectionNumber { get; }

    /// <summary>Режим тройника или врезки на пути, по которому показан элемент — чей ввод правится.</summary>
    public string ModeText => Element.FittingKind is FittingKind.Tee or FittingKind.Tap
        ? Mode switch { FlowMode.Pass => "Проход", FlowMode.Branch => "Ответвление", _ => "" }
        : "";

    public string TypeText => ReportText.TypeText(Element);

    public string FlowText => ReportText.Flow(Loss.FlowM3S);

    public string VelocityText => ReportText.Velocity(Loss.VelocityMS);

    public string SizeText => Element.Section.SizeText;

    public string LengthText => ReportText.LengthText(Element);

    public string MethodText => Loss.MethodLabel ?? "";

    public string TotalText => ReportText.Loss(Loss.TotalPa);

    public string SourceText => Loss.SourceText;

    public string SystemTypeText => Element.SystemTypeName;

    public bool IsProblem => Loss.TotalPa <= 0;

    /// <summary>Тройник и врезка вне пути: режим неизвестен, ввод не к чему привязать.</summary>
    public bool IsEditable { get; }

    public bool ZetaReadOnly => !IsEditable || Input?.HasPressure == true;

    public bool PaReadOnly => !IsEditable || (Input?.Zeta is not null);

    public IReadOnlyList<string> SourceChoices { get; }

    public bool CanSelectSource => IsEditable && SourceChoices.Count > 1;

    public string ZetaText
    {
        get => ReportText.Zeta(Loss.Zeta);
        set => owner.EditZeta(this, value);
    }

    /// <summary>Ручное Па; для формулы, параметра и Revit — их потери; при ручном КМС пусто.</summary>
    public string PaText
    {
        get
        {
            if (Input?.HasPressure == true)
                return FormatPa(Input.PressureLossPa!.Value);
            if (Input?.Zeta is not null)
                return "";
            return Loss.Status is ElementStatus.DarcyWeisbach or ElementStatus.RevitParameter ? FormatPa(Loss.TotalPa) : "";
        }
        set => owner.EditPa(this, value);
    }

    public string? Source
    {
        get => Input?.HasPressure == true ? LossSources.ManualPa
            : Input?.Zeta is not null ? LossSources.ManualZeta
            : SourceChoices.FirstOrDefault(c => c == (Input?.Source ?? Loss.SourceText)) ?? Loss.SourceText;
        set => owner.EditSource(this, value);
    }

    /// <summary>«Сопр., Па»: 1 знак; если ненулевое значение округляется до 0,0 — 2 знака; ≤ 10⁻⁶ — пусто.</summary>
    public static string FormatPa(double value)
    {
        if (Math.Abs(value) <= 1e-6)
            return "";
        var r = ReportText.Round(value, 1);
        return Math.Abs(r) < 1e-6 ? ReportText.Round(value, 2).ToString("N2", ReportText.Culture) : r.ToString("N1", ReportText.Culture);
    }
}
