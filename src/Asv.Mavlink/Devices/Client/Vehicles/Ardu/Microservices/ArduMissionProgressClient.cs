namespace Asv.Mavlink;

public abstract class ArduMissionProgressClient(
    IMissionClientEx missionClient,
    IMissionStatusClient missionStatusClient,
    IPositionClientEx positionClient,
    IGnssClientEx gnssClient,
    IModeClient modeClient,
    ICustomMode missionMode,
    IMissionRouteProgressCalculator routeCalculator
)
    : MissionProgressClient(
        missionClient,
        missionStatusClient,
        positionClient,
        gnssClient,
        modeClient,
        missionMode,
        routeCalculator
    )
{
    // ArduPilot stores Home at Seq 0 and excludes it from MISSION_CURRENT.total.
    protected override bool IsMatchingMissionTotal(ushort total, int localItemCount) =>
        base.IsMatchingMissionTotal(total, localItemCount - 1);

    // ArduPilot stores Home at Seq 0, which is not executed as a mission step.
    protected override bool IsExecutableItem(MissionItem item) => item.Index > 0;
}
