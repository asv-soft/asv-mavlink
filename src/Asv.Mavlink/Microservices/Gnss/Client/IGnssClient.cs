using Asv.Mavlink.Common;

using R3;

namespace Asv.Mavlink;

/// <summary>
/// Represents a low-level client for receiving raw GNSS payloads from the target device.
/// </summary>
public interface IGnssClient:IMavlinkMicroserviceClient
{
    /// <summary>
    /// Latest <see cref="GpsRawIntPayload"/> received from GPS_RAW_INT, or <c>null</c> before the first packet arrives.
    /// </summary>
    ReadOnlyReactiveProperty<GpsRawIntPayload?> Main { get; }

    /// <summary>
    /// Latest <see cref="Gps2RawPayload"/> received from GPS2_RAW, or <c>null</c> before the first packet arrives.
    /// </summary>
    ReadOnlyReactiveProperty<Gps2RawPayload?> Additional { get; }
}