using R3;

namespace Asv.Mavlink;

/// <summary>
/// Immutable snapshot of active mission progress metrics.
/// All distances are horizontal (2D) and expressed in kilometers (same unit as <see cref="IMissionClientEx.AllMissionsDistance"/>),
/// time is in seconds (or <see cref="double.NaN"/> when ground speed is zero/invalid and remaining distance is positive),
/// and progress is normalized to [0, 1].
/// </summary>
/// <param name="Progress">Normalized mission completion fraction in the range [0, 1].</param>
/// <param name="MissionDistance">Total horizontal (2D) mission path length in kilometers.</param>
/// <param name="PassedDistance">Horizontal (2D) distance already covered along the mission path in kilometers.</param>
/// <param name="RemainingDistance">Horizontal (2D) distance remaining to the end of the mission in kilometers.</param>
/// <param name="RemainingTime">Estimated remaining time in seconds, or <see cref="double.NaN"/> when ground speed is zero or invalid.</param>
public readonly record struct MissionProgressState(
    double Progress,
    double MissionDistance,
    double PassedDistance,
    double RemainingDistance,
    double RemainingTime
);

/// <summary>
/// Microservice client that computes reactive mission execution progress for a vehicle.
/// </summary>
public interface IMissionProgressClient : IMavlinkMicroserviceClient
{
    /// <summary>
    /// Gets the current mission progress snapshot, or <c>null</c> when the vehicle is not executing a valid synchronized mission.
    /// </summary>
    ReadOnlyReactiveProperty<MissionProgressState?> State { get; }
}
