namespace Asv.Mavlink;

public sealed class ArduPlaneMissionProgressClient(
    IMissionClientEx missionClient,
    IPositionClientEx positionClient,
    IGnssClientEx gnssClient,
    IModeClient modeClient
) : MissionProgressClient(missionClient, positionClient, gnssClient, modeClient, ArduPlaneMode.Auto);
