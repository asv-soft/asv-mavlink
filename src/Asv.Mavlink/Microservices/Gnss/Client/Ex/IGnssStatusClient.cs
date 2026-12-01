
using Asv.Common;
using R3;

namespace Asv.Mavlink;

/// <summary>
/// Interface for a GNSS status client.
/// </summary>
public interface IGnssStatusClient
{
    /// <summary>
    /// Gets ground speed in meters per second, or <see cref="double.NaN"/> before the
    /// first reading or when the receiver reports an unknown speed.
    /// </summary>
    ReadOnlyReactiveProperty<double> GroundVelocity { get; }

    /// <summary>
    /// Gets the property that represents the GPS information.
    /// </summary>
    /// <remarks>
    /// The GPS information is obtained from an ReadOnlyReactiveProperty object. The GPS information represents
    /// latitude, longitude, altitude, and other related details.
    /// </remarks>
    /// <returns>
    /// An ReadOnlyReactiveProperty object of type GpsInfo that contains the GPS information.
    /// </returns>
    ReadOnlyReactiveProperty<GpsInfo> Info { get; }

    /// <summary>
    /// Gets the position.
    /// </summary>
    /// <returns>The position.</returns>
    ReadOnlyReactiveProperty<GeoPoint> Position { get; }
}