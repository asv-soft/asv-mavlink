using System.Collections.Generic;
using System.Collections.Immutable;
using Asv.Common;
using Asv.Mavlink.Common;

namespace Asv.Mavlink;

/// <summary>
/// Immutable snapshot of an executable mission item used for route construction and progress calculation.
/// </summary>
/// <param name="Index">MAVLink sequence number of the mission item.</param>
/// <param name="Command">MAVLink command of the mission item.</param>
/// <param name="Location">Geographic target location of the mission item.</param>
public readonly record struct MissionRouteItem(
    ushort Index,
    MavCmd Command,
    GeoPoint Location
)
{
    public MavFrame Frame { get; init; }
    public float Param1 { get; init; }
    public float Param2 { get; init; }
    public float Param3 { get; init; }
    public float Param4 { get; init; }
}

/// <summary>
/// Immutable precomputed route built from executable mission items.
/// Can be subclassed by custom <see cref="IMissionRouteProgressCalculator"/> implementations
/// to attach additional precomputed geometry.
/// </summary>
/// <param name="waypoints">Navigable waypoints ordered by sequence number.</param>
/// <param name="totalDistanceMeters">Total route length in meters (strictly positive and finite).</param>
public class MissionRoute(
    ImmutableArray<MissionRouteItem> waypoints,
    double totalDistanceMeters
)
{
    public ImmutableArray<MissionRouteItem> Waypoints { get; } = waypoints;
    public double TotalDistanceMeters { get; } = totalDistanceMeters;
}

/// <summary>
/// Input passed to <see cref="IMissionRouteProgressCalculator.Calculate"/>.
/// </summary>
/// <param name="Route">Precomputed route built by <see cref="IMissionRouteProgressCalculator.BuildRoute"/>.</param>
/// <param name="CurrentPosition">Current geographic position of the vehicle.</param>
/// <param name="CurrentIndex">Current mission sequence number from <c>MISSION_CURRENT</c>.</param>
/// <param name="ReachedIndices">Read-only set of mission item sequence numbers reached during the current run.</param>
/// <param name="IsCompletedByState"><c>true</c> when the autopilot explicitly reports <c>MissionStateComplete</c>.</param>
/// <param name="MissionMinIndex">Minimum sequence number present in the synced mission.</param>
/// <param name="MissionMaxIndex">Maximum sequence number present in the synced mission.</param>
public readonly record struct MissionRouteProgressInput(
    MissionRoute Route,
    GeoPoint CurrentPosition,
    ushort CurrentIndex,
    IReadOnlySet<ushort> ReachedIndices,
    bool IsCompletedByState,
    ushort MissionMinIndex,
    ushort MissionMaxIndex
);

/// <summary>
/// Calculated distances along the route returned by <see cref="IMissionRouteProgressCalculator.Calculate"/>.
/// </summary>
/// <param name="PassedDistanceMeters">Distance covered along the route in meters.</param>
/// <param name="RemainingDistanceMeters">Distance remaining to the end of the route in meters.</param>
/// <param name="ConfirmedPassedDistanceMeters">
/// Distance of completed route legs confirmed solely by mission progress (without relying on the current vehicle position),
/// such as <c>0</c> before any leg is completed or the total route distance once the route is complete.
/// </param>
public readonly record struct MissionRouteProgress(
    double PassedDistanceMeters,
    double RemainingDistanceMeters,
    double ConfirmedPassedDistanceMeters
);

/// <summary>
/// Strategy for building a geographic mission route and calculating distance progress along it.
/// </summary>
public interface IMissionRouteProgressCalculator
{
    /// <summary>
    /// Builds an immutable route from executable mission items, or returns <c>null</c>
    /// when route progress cannot be calculated for the mission.
    /// </summary>
    MissionRoute? BuildRoute(ImmutableArray<MissionRouteItem> executableItems);

    /// <summary>
    /// Calculates covered and remaining route distances for the current vehicle position and mission state,
    /// or returns <c>null</c> when route progress is unavailable for the given input.
    /// </summary>
    MissionRouteProgress? Calculate(MissionRouteProgressInput input);
}
