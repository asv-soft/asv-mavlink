namespace Asv.Mavlink;

/// <summary>
/// Provides high-level GNSS status clients for the primary and secondary receivers.
/// </summary>
public interface IGnssClientEx:IMavlinkMicroserviceClient
{
    /// <summary>
    /// <see cref="IGnssStatusClient"/> wrapping <see cref="IGnssClient.Main"/> (GPS_RAW_INT).
    /// </summary>
    IGnssStatusClient Main { get; }

    /// <summary>
    /// <see cref="IGnssStatusClient"/> wrapping <see cref="IGnssClient.Additional"/> (GPS2_RAW).
    /// </summary>
    IGnssStatusClient Additional { get; }
}