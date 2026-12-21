using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Asv.IO;
using Microsoft.Extensions.Logging;
using ZLogger;

namespace Asv.Mavlink;

public class Px4CopterClientDevice : Px4VehicleClientDevice
{
    private readonly ILogger _logger;

    public Px4CopterClientDevice(MavlinkClientDeviceId identity,
        VehicleClientDeviceConfig config,
        ImmutableArray<IClientDeviceExtender> extenders,
        IMavlinkContext core) : base(identity, config, extenders, core)
    {
        _logger = core.LoggerFactory.CreateLogger<Px4CopterClientDevice>();
    }

    protected override async IAsyncEnumerable<IMicroserviceClient> InternalCreateMicroservices(
        [EnumeratorCancellation] CancellationToken cancel)
    {
        ICommandClient? cmd = null;
        HeartbeatClient? hb = null;
        IMissionClientEx? missionClientEx = null;
        IMissionStatusClient? missionStatusClient = null;
        IPositionClientEx? positionClientEx = null;
        IGnssClientEx? gnssClientEx = null;
        await foreach (var microservice in base.InternalCreateMicroservices(cancel).ConfigureAwait(false))
        {
            switch (microservice)
            {
                case HeartbeatClient heartbeat:
                    hb = heartbeat;
                    break;
                case ICommandClient command:
                    cmd = command;
                    break;
                case IMissionClientEx mission:
                    missionClientEx = mission;
                    break;
                case IMissionStatusClient missionStatus:
                    missionStatusClient = missionStatus;
                    break;
                case IPositionClientEx position:
                    positionClientEx = position;
                    break;
                case IGnssClientEx gnss:
                    gnssClientEx = gnss;
                    break;
            }
            yield return microservice;
        }
       
        if (cmd == null) yield break;
        
        if (hb == null)
        {
            _logger.ZLogWarning($"{Id} {nameof(HeartbeatClient)} microservice not found");
            yield break;
        }
        var mode = new Px4CopterModeClient(hb, cmd);
        yield return mode;
        if (missionClientEx == null)
        {
            _logger.ZLogWarning($"{Id}: missionEx microservice not found");
        }
        else if (missionStatusClient == null)
        {
            _logger.ZLogWarning($"{Id}: missionStatus microservice not found");
        }
        else if (positionClientEx == null)
        {
            _logger.ZLogWarning($"{Id}: positionEx microservice not found");
        }
        else if (gnssClientEx == null)
        {
            _logger.ZLogWarning($"{Id}: gnssEx microservice not found");
        }
        else
        {
            yield return new Px4CopterMissionProgressClient(
                missionClientEx,
                missionStatusClient,
                positionClientEx,
                gnssClientEx,
                mode,
                HorizontalMissionRouteProgressCalculator.Instance
            );
        }
        
    }
}