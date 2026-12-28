using Asv.Common;
using R3;

namespace Asv.Mavlink;

/// <summary>
/// Exposes converted reactive properties for a single GNSS receiver.
/// </summary>
public interface IGnssStatusClient
{
    /// <summary>
    /// Ground speed in meters per second (<c>Vel / 100</c>), or <see cref="double.NaN"/> before the
    /// first reading or when the receiver reports <see cref="ushort.MaxValue"/>.
    /// </summary>
    ReadOnlyReactiveProperty<double> GroundVelocity { get; }

    /// <summary>
    /// Parsed <see cref="GpsInfo"/> snapshot containing fix type, visible satellite count, altitudes,
    /// course over ground, DOP metrics, and timestamp. Starts at <see cref="GpsInfo.NoGps"/>.
    /// </summary>
    ReadOnlyReactiveProperty<GpsInfo> Info { get; }

    /// <summary>
    /// Receiver position converted to latitude and longitude in degrees and MSL altitude in meters.
    /// Starts at <see cref="GeoPoint.Zero"/> before the first reading.
    /// </summary>
    ReadOnlyReactiveProperty<GeoPoint> Position { get; }
}