using Aerodynamics.Core.Model;

namespace ToadTools.Tests.Aerodynamics.Fixtures;

/// <summary>Готовые тестовые системы.</summary>
public static class Systems
{
    /// <summary>
    /// Приток: вентилятор 100 → воздуховод 1 (D400, 1000 м³/ч, 0…5 м) → тройник 10 →
    /// проход: воздуховод 2 (D315, 600, 5…15 м) → решётка 20 (30 Па);
    /// ответвление: воздуховод 3 (D200, 400, вбок 3 м) → решётка 30 (10 Па).
    /// </summary>
    public static NetworkFixture SupplyTee(NetworkFixture? into = null, string system = "П1", string type = "Приточная система")
    {
        var f = into ?? new NetworkFixture();
        f.SystemName = system;
        f.SystemType = type;
        f.Device(100, AirElementKind.Equipment, (-0.4, 0, 0), 0.4, 1000, fan: true, connectors: 2)
            .Duct(1, (-0.2, 0, 0), (4.9, 0, 0), 0.4, 1000)
            .Tee(10, (5, 0, 0), 0.4)
            .Duct(2, (5.1, 0, 0), (15, 0, 0), 0.315, 600)
            .Terminal(20, (15, 0, 0), 0.315, 600, pressurePa: 30)
            .Duct(3, (5, 0.1, 0), (5, 3, 0), 0.2, 400)
            .Terminal(30, (5, 3, 0), 0.2, 400, pressurePa: 10)
            .Link(100, 1, 1, 0).Link(1, 1, 10, 0).Link(10, 1, 2, 0).Link(2, 1, 20, 0).Link(10, 2, 3, 0).Link(3, 1, 30, 0);
        return f;
    }
}
