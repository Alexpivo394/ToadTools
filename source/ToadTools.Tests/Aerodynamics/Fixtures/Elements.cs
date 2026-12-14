using Aerodynamics.Core.Model;

namespace ToadTools.Tests.Aerodynamics.Fixtures;

/// <summary>Короткие построители снимков элементов для тестов методик.</summary>
public static class Elements
{
    public static AirElement Elbow(Section section, double angle = 90, double radius = 0) => new()
    {
        Id = 1,
        Kind = AirElementKind.Fitting,
        FittingKind = FittingKind.Elbow,
        Section = section,
        FittingAngleDeg = angle,
        FittingRadiusM = radius,
        Connectors =
        [
            Connector(0, new Point3(0, 0, 0), new Vector3(-1, 0, 0), section),
            Connector(1, new Point3(1, 0, 0), new Vector3(0, 1, 0), section)
        ]
    };

    public static AirElement Transition(Section a, Section b, double angle = 30, double length = 0.3) => new()
    {
        Id = 2,
        Kind = AirElementKind.Fitting,
        FittingKind = FittingKind.Transition,
        Section = a,
        FittingAngleDeg = angle,
        FittingLengthM = length,
        Connectors =
        [
            Connector(0, new Point3(0, 0, 0), new Vector3(-1, 0, 0), a),
            Connector(1, new Point3(length, 0, 0), new Vector3(1, 0, 0), b)
        ]
    };

    public static AirConnector Connector(int index, Point3 origin, Vector3 direction, Section section, double flow = 0, params long[] connected) =>
        new(index, origin, direction, section, flow, connected.Length == 0, connected);
}
