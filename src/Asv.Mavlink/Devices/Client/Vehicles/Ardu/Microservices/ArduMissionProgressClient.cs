namespace Asv.Mavlink;

public abstract class ArduMissionProgressClient(
    IMissionClientEx missionClient,
    IMissionStatusClient missionStatusClient,
    IPositionClientEx positionClient,
    IGnssClientEx gnssClient,
    IModeClient modeClient,
    ICustomMode missionMode
)
    : MissionProgressClient(
        missionClient,
        missionStatusClient,
        positionClient,
        gnssClient,
        modeClient,
        missionMode
    )
{
    protected override bool IsMatchingMissionTotal(ushort total, int localItemCount)
    {
        if (total == 0)
        {
            return true;
        }

        if (total == ushort.MaxValue)
        {
            return false;
        }

        // ArduPilot stores Home at Seq 0 and excludes it from MISSION_CURRENT.total.
        return localItemCount > 0 && total == localItemCount - 1;
    }
}
