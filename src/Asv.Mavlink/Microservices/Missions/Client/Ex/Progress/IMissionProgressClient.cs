using Asv.Mavlink.Common;
using R3;

namespace Asv.Mavlink;

/// <summary>
/// High-level mission execution status reported by <see cref="MissionItemProgressState"/>.
/// </summary>
public enum MissionExecutionStatus
{
    Unknown,
    Active,
    Paused,
    Complete,
}

/// <summary>
/// Identifies the currently executing mission item.
/// </summary>
/// <param name="Seq">MAVLink sequence number of the mission item.</param>
/// <param name="Command">MAVLink command of the mission item.</param>
public readonly record struct MissionCurrentItem(
    ushort Seq,
    MavCmd Command
);

/// <summary>
/// Immutable snapshot of progress along the planned route, calculated by the configured
/// <see cref="IMissionRouteProgressCalculator"/> (by default <see cref="HorizontalMissionRouteProgressCalculator"/>).
/// </summary>
/// <param name="Progress">Fraction of the route distance covered, in [0, 1].</param>
/// <param name="MissionDistance">Total route length in kilometers.</param>
/// <param name="PassedDistance">Distance already covered along the mission path in kilometers.</param>
/// <param name="RemainingDistance">Distance remaining along the route in kilometers.</param>
/// <param name="RemainingTime">Estimated seconds to cover the remaining route at the current ground speed.
/// Zero when no distance remains, or <see cref="double.NaN"/> if the estimate is unavailable.</param>
public sealed record MissionProgressState(
    double Progress,
    double MissionDistance,
    double PassedDistance,
    double RemainingDistance,
    double RemainingTime
);

/// <summary>
/// Immutable snapshot of mission progress by executable mission items.
/// Unlike <see cref="MissionProgressState"/>, does not require geographic route geometry, GPS position, or ground speed,
/// and remains available for missions containing <c>DO_JUMP</c> or <c>DO_JUMP_TAG</c>.
/// </summary>
/// <param name="CompletedItems">Number of executable mission items progressed past by sequence order, in [0, <paramref name="TotalItems"/>].</param>
/// <param name="TotalItems">Total number of executable mission items (always greater than zero).</param>
/// <param name="Status">Current mission execution status.</param>
/// <param name="CurrentItem">Currently executing mission item, or <c>null</c> when the mission is complete or <c>MISSION_CURRENT.seq</c> does not match an executable item.</param>
public sealed record MissionItemProgressState(
    int CompletedItems,
    int TotalItems,
    MissionExecutionStatus Status,
    MissionCurrentItem? CurrentItem
);

/// <summary>
/// Tracks a vehicle's mission progress both along the planned route and by executable mission items.
/// </summary>
public interface IMissionProgressClient : IMavlinkMicroserviceClient
{
    /// <summary>
    /// Gets the current route progress, or <c>null</c> before initialization or when unavailable
    /// (for example, when the configured <see cref="IMissionRouteProgressCalculator"/> cannot calculate a route).
    /// </summary>
    ReadOnlyReactiveProperty<MissionProgressState?> State { get; }

    /// <summary>
    /// Gets the current item-based mission progress, or <c>null</c> before initialization or when unavailable.
    /// </summary>
    ReadOnlyReactiveProperty<MissionItemProgressState?> ItemState { get; }
}
