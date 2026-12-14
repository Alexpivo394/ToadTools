namespace Aerodynamics.Core.Network;

/// <summary>Строки диагностического журнала построения сети (уходят в журнал при подробном режиме).</summary>
public sealed class NetworkDiagnostics
{
    private readonly List<string> lines = [];

    public IReadOnlyList<string> Lines => lines;

    public void Add(string line) => lines.Add(line);
}
