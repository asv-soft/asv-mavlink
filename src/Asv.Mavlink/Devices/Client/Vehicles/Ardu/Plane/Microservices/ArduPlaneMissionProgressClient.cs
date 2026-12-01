namespace Asv.Mavlink;

public sealed class ArduPlaneMissionProgressClient(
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
        ArduPlaneMode.Auto,
        routeCalculator
    );
