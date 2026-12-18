using System;
using System.Collections.Immutable;
using System.Linq;
using Asv.Common;
using Asv.Mavlink.Common;

namespace Asv.Mavlink;

/// <summary>
/// Default horizontal (2D) route progress calculator.
/// Sums great-circle distances between consecutive supported navigable waypoints in sequence order,
/// excluding altitude changes, non-navigable commands, and RTL return legs, and returns <c>null</c>
/// for missions with non-linear or branching flow (such as <c>DO_JUMP</c>, <c>DO_JUMP_TAG</c>,
/// <c>DO_RALLY_LAND</c>, multiple <c>DO_LAND_START</c> entries, or navigable commands /
/// <c>DO_LAND_START</c> after <c>NAV_RETURN_TO_LAUNCH</c> / <c>NAV_LOITER_UNLIM</c>).
/// </summary>
public sealed class HorizontalMissionRouteProgressCalculator : IMissionRouteProgressCalculator
{
    public static HorizontalMissionRouteProgressCalculator Instance { get; } = new();

    public MissionRoute? BuildRoute(ImmutableArray<MissionRouteItem> executableItems)
    {
        if (executableItems.IsDefaultOrEmpty || HasNonLinearFlow(executableItems))
        {
            return null;
        }

        var waypoints = executableItems
            .Where(IsNavigableWaypoint)
            .OrderBy(x => x.Index)
            .ToImmutableArray();
        if (waypoints.Length < 2)
        {
            return null;
        }

        var missionDistance = SumPathDistance(waypoints, 0, waypoints.Length - 1);
        return IsPositiveFinite(missionDistance)
            ? new MissionRoute(waypoints, missionDistance)
            : null;
    }

    public MissionRouteProgress? Calculate(MissionRouteProgressInput input)
    {
        var route = input.Route;
        if (
            route is null
            || route.Waypoints.IsDefaultOrEmpty
            || !IsPositiveFinite(route.TotalDistanceMeters)
            || !IsValidLocation(input.CurrentPosition)
        )
        {
            return null;
        }

        var waypoints = route.Waypoints;
        var lastNavIndex = waypoints[^1].Index;
        if (!input.IsCompletedByState && !IsValidCurrentIndex(input, lastNavIndex))
        {
            return null;
        }

        var activeIdx = FindActiveWaypointIndex(waypoints, input);
        if (activeIdx >= waypoints.Length)
        {
            return new MissionRouteProgress(
                route.TotalDistanceMeters,
                0.0,
                route.TotalDistanceMeters
            );
        }

        var toTarget = HorizontalDistance(input.CurrentPosition, waypoints[activeIdx].Location);
        if (!double.IsFinite(toTarget) || toTarget < 0.0)
        {
            return null;
        }

        var remainingDistance =
            toTarget + SumPathDistance(waypoints, activeIdx, waypoints.Length - 1);
        if (activeIdx == 0)
        {
            return new MissionRouteProgress(0.0, remainingDistance, 0.0);
        }

        var currentLeg = HorizontalDistance(
            waypoints[activeIdx - 1].Location,
            waypoints[activeIdx].Location
        );
        var legPassed = Math.Clamp(currentLeg - toTarget, 0.0, currentLeg);
        var confirmedPassedDistance = SumPathDistance(waypoints, 0, activeIdx - 1);
        var passedDistance = confirmedPassedDistance + legPassed;
        return new MissionRouteProgress(
            passedDistance,
            remainingDistance,
            confirmedPassedDistance
        );
    }

    private static int FindActiveWaypointIndex(
        ImmutableArray<MissionRouteItem> waypoints,
        MissionRouteProgressInput input
    )
    {
        if (input.IsCompletedByState || input.CurrentIndex > waypoints[^1].Index)
        {
            return waypoints.Length;
        }

        var activeIdx = 0;
        while (waypoints[activeIdx].Index < input.CurrentIndex)
        {
            activeIdx++;
        }

        while (
            activeIdx < waypoints.Length
            && input.ReachedIndices?.Contains(waypoints[activeIdx].Index) == true
        )
        {
            activeIdx++;
        }

        return activeIdx;
    }

    private static bool IsValidCurrentIndex(MissionRouteProgressInput input, ushort lastNavIndex) =>
        (input.CurrentIndex >= input.MissionMinIndex && input.CurrentIndex <= input.MissionMaxIndex)
        || (
            input.CurrentIndex == input.MissionMaxIndex + 1
            && input.ReachedIndices?.Any(seq => seq >= lastNavIndex) == true
        );

    private static bool HasNonLinearFlow(ImmutableArray<MissionRouteItem> items)
    {
        var landStartCount = 0;
        ushort? firstTerminatorIndex = null;
        ushort? lastNavigableIndex = null;

        foreach (var item in items)
        {
            switch (item.Command)
            {
                case MavCmd.MavCmdDoJump:
                case MavCmd.MavCmdDoJumpTag:
                case MavCmd.MavCmdDoRallyLand:
                    return true;
                case MavCmd.MavCmdDoLandStart:
                    if (++landStartCount > 1)
                    {
                        return true;
                    }

                    break;
                case MavCmd.MavCmdNavReturnToLaunch:
                case MavCmd.MavCmdNavLoiterUnlim:
                    if (firstTerminatorIndex is null || item.Index < firstTerminatorIndex.Value)
                    {
                        firstTerminatorIndex = item.Index;
                    }

                    break;
            }

            if (
                (IsNavigableCommand(item.Command) || item.Command == MavCmd.MavCmdDoLandStart)
                && (lastNavigableIndex is null || item.Index > lastNavigableIndex.Value)
            )
            {
                lastNavigableIndex = item.Index;
            }
        }

        return firstTerminatorIndex is { } terminator
            && lastNavigableIndex is { } lastNav
            && lastNav > terminator;
    }

    private static bool IsNavigableWaypoint(MissionRouteItem item) =>
        IsValidLocation(item.Location) && IsNavigableCommand(item.Command);

    private static bool IsNavigableCommand(MavCmd command) =>
        command
            is MavCmd.MavCmdNavWaypoint
                or MavCmd.MavCmdNavSplineWaypoint
                or MavCmd.MavCmdNavLoiterUnlim
                or MavCmd.MavCmdNavLoiterTurns
                or MavCmd.MavCmdNavLoiterTime
                or MavCmd.MavCmdNavLoiterToAlt
                or MavCmd.MavCmdNavTakeoff
                or MavCmd.MavCmdNavVtolTakeoff
                or MavCmd.MavCmdNavLand
                or MavCmd.MavCmdNavVtolLand
                or MavCmd.MavCmdNavPayloadPlace;

    private static double SumPathDistance(
        ImmutableArray<MissionRouteItem> waypoints,
        int fromIdx,
        int toIdx
    )
    {
        var distance = 0.0;
        for (var i = fromIdx + 1; i <= toIdx; i++)
        {
            var segment = HorizontalDistance(waypoints[i - 1].Location, waypoints[i].Location);
            if (IsPositiveFinite(segment))
            {
                distance += segment;
            }
        }

        return distance;
    }

    private static double HorizontalDistance(GeoPoint from, GeoPoint to) =>
        GeoMath.Distance(from.Latitude, from.Longitude, to.Latitude, to.Longitude);

    private static bool IsValidLocation(GeoPoint point) =>
        point.Latitude is >= -90.0 and <= 90.0
        && point.Longitude is >= -180.0 and <= 180.0
        && (point.Latitude != 0.0 || point.Longitude != 0.0);

    private static bool IsPositiveFinite(double value) => double.IsFinite(value) && value > 0.0;
}
