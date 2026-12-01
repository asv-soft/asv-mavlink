namespace Asv.Mavlink;

public sealed class Px4CopterMissionProgressClient(
    IMissionClientEx missionClient,
    IPositionClientEx positionClient,
    IGnssClientEx gnssClient,
    IModeClient modeClient
) : MissionProgressClient(missionClient, positionClient, gnssClient, modeClient, Px4Mode.Mission);
