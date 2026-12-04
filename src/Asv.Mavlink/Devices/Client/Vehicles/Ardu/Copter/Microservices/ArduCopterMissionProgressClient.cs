namespace Asv.Mavlink;

public sealed class ArduCopterMissionProgressClient(
    IMissionClientEx missionClient,
    IPositionClientEx positionClient,
    IGnssClientEx gnssClient,
    IModeClient modeClient
) : MissionProgressClient(missionClient, positionClient, gnssClient, modeClient, ArduCopterMode.Auto);
