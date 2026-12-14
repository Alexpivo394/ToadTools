using Aerodynamics;
using Autodesk.Revit.Attributes;

namespace ToadTools.Commands;

/// <summary>
///     Аэродинамический расчёт системы воздуховодов: главная ветвь, все цепочки, ручной ввод КМС и сопротивлений.
/// </summary>
[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public class AerodynamicsCommand : ToadCommand
{
    protected override void Run()
    {
        AeroLauncher.Run(Application);
    }
}
