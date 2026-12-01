namespace Asv.Mavlink;

public sealed class Px4CopterMissionProgressClient(
    IMissionClientEx missionClient,
    IMissionStatusClient missionStatusClient,
    IPositionClientEx positionClient,
    IGnssClientEx gnssClient,
    IModeClient modeClient,
    IMissionRouteProgressCalculator routeCalculator
)
    : MissionProgressClient(
        missionClient,
        missionStatusClient,
        positionClient,
        gnssClient,
        modeClient,
        Px4Mode.Mission,
        routeCalculator
    );
