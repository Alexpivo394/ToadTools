namespace Aerodynamics.Core.Balance;

public enum DiagnosticLevel
{
    Info,
    Warning,
    Error
}

/// <summary>Сообщение балансировки и элементы, к которым оно относится.</summary>
public sealed record BalanceDiagnostic(DiagnosticLevel Level, string Message, IReadOnlyList<long> ElementIds)
{
    public string Text => Level switch
    {
        DiagnosticLevel.Error => "Ошибка: " + Message,
        DiagnosticLevel.Warning => "Предупреждение: " + Message,
        _ => Message
    };
}
