namespace Asv.Mavlink;

public sealed class ArduCopterMissionProgressClient(
    IMissionClientEx missionClient,
    IMissionStatusClient missionStatusClient,
    IPositionClientEx positionClient,
    IGnssClientEx gnssClient,
    IModeClient modeClient,
    IMissionRouteProgressCalculator routeCalculator
)
    : ArduMissionProgressClient(
        missionClient,
        missionStatusClient,
        positionClient,
        gnssClient,
        modeClient,
        ArduCopterMode.Auto,
        routeCalculator
    );
