using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Asv.Common;
using Asv.Mavlink.Common;
using JetBrains.Annotations;
using Xunit;

namespace Asv.Mavlink.Test;

[TestSubject(typeof(HorizontalMissionRouteProgressCalculator))]
public sealed class HorizontalMissionRouteProgressCalculatorTest
{
    private static readonly GeoPoint Home = new(55.0000, 37.0000, 100);
    private static readonly GeoPoint Wp1 = new(55.0010, 37.0000, 100);
    private static readonly GeoPoint Wp2 = new(55.0020, 37.0000, 100);
    private static readonly GeoPoint Wp3 = new(55.0030, 37.0000, 100);

    private readonly HorizontalMissionRouteProgressCalculator _calculator =
        HorizontalMissionRouteProgressCalculator.Instance;

    [Fact]
    public void BuildRoute_DefaultOrEmptyItems_ReturnsNull()
    {
        // Act
        var fromDefault = _calculator.BuildRoute(default);
        var fromEmpty = _calculator.BuildRoute([]);

        // Assert
        Assert.Null(fromDefault);
        Assert.Null(fromEmpty);
    }

    [Fact]
    public void BuildRoute_FewerThanTwoValidNavigableWaypoints_ReturnsNull()
    {
        // Arrange
        ImmutableArray<MissionRouteItem> items =
        [
            Waypoint(0, Wp1),
            Item(1, MavCmd.MavCmdDoChangeSpeed, new GeoPoint(0, 0, 0)),
            Item(2, MavCmd.MavCmdNavReturnToLaunch, new GeoPoint(0, 0, 0)),
        ];

        // Act
        var route = _calculator.BuildRoute(items);

        // Assert
        Assert.Null(route);
    }

    [Theory]
    [InlineData(MavCmd.MavCmdDoJump)]
    [InlineData(MavCmd.MavCmdDoJumpTag)]
    public void BuildRoute_ContainsJumpCommand_ReturnsNull(MavCmd jumpCommand)
    {
        // Arrange
        ImmutableArray<MissionRouteItem> items =
        [
            Waypoint(0, Wp1),
            Waypoint(1, Wp2),
            Item(2, jumpCommand, new GeoPoint(0, 0, 0)),
            Waypoint(3, Wp3),
        ];

        // Act
        var route = _calculator.BuildRoute(items);

        // Assert
        Assert.Null(route);
    }

    [Fact]
    public void BuildRoute_NonLinearFlowAndLinearLandingOrTrailingLoiter_ReturnsExpectedRoutes()
    {
        // Arrange
        ImmutableArray<MissionRouteItem> autolandAfterRtl =
        [
            Waypoint(0, Wp1),
            Waypoint(1, Wp2),
            Item(2, MavCmd.MavCmdNavReturnToLaunch, new GeoPoint(0, 0, 0)),
            Item(3, MavCmd.MavCmdDoLandStart, new GeoPoint(0, 0, 0)),
            Item(4, MavCmd.MavCmdNavLand, Wp3),
        ];
        ImmutableArray<MissionRouteItem> zeroCoordLandAfterRtl =
        [
            Waypoint(0, Wp1),
            Waypoint(1, Wp2),
            Item(2, MavCmd.MavCmdNavReturnToLaunch, new GeoPoint(0, 0, 0)),
            Item(3, MavCmd.MavCmdDoLandStart, new GeoPoint(0, 0, 0)),
            Item(4, MavCmd.MavCmdNavLand, new GeoPoint(0, 0, 0)),
        ];
        ImmutableArray<MissionRouteItem> waypointAfterLoiterUnlim =
        [
            Waypoint(0, Wp1),
            Item(1, MavCmd.MavCmdNavLoiterUnlim, Wp2),
            Waypoint(2, Wp3),
        ];
        ImmutableArray<MissionRouteItem> multipleLandStarts =
        [
            Waypoint(0, Wp1),
            Item(1, MavCmd.MavCmdDoLandStart, new GeoPoint(0, 0, 0)),
            Item(2, MavCmd.MavCmdNavLand, Wp2),
            Item(3, MavCmd.MavCmdDoLandStart, new GeoPoint(0, 0, 0)),
            Item(4, MavCmd.MavCmdNavLand, Wp3),
        ];
        ImmutableArray<MissionRouteItem> rallyLand =
        [
            Waypoint(0, Wp1),
            Waypoint(1, Wp2),
            Item(2, MavCmd.MavCmdDoRallyLand, new GeoPoint(0, 0, 0)),
        ];
        ImmutableArray<MissionRouteItem> linearLandStartAndTrailingLoiter =
        [
            Waypoint(0, Wp1),
            Item(1, MavCmd.MavCmdDoLandStart, new GeoPoint(0, 0, 0)),
            Waypoint(2, Wp2),
            Item(3, MavCmd.MavCmdNavLoiterUnlim, Wp3),
        ];

        // Act
        var afterRtlRoute = _calculator.BuildRoute(autolandAfterRtl);
        var zeroCoordAfterRtlRoute = _calculator.BuildRoute(zeroCoordLandAfterRtl);
        var afterLoiterRoute = _calculator.BuildRoute(waypointAfterLoiterUnlim);
        var multiLandStartRoute = _calculator.BuildRoute(multipleLandStarts);
        var rallyLandRoute = _calculator.BuildRoute(rallyLand);
        var linearRoute = _calculator.BuildRoute(linearLandStartAndTrailingLoiter);

        // Assert
        Assert.Null(afterRtlRoute);
        Assert.Null(zeroCoordAfterRtlRoute);
        Assert.Null(afterLoiterRoute);
        Assert.Null(multiLandStartRoute);
        Assert.Null(rallyLandRoute);
        Assert.NotNull(linearRoute);
        Assert.Equal([0, 2, 3], [.. linearRoute.Waypoints.Select(x => x.Index)]);
        Assert.Equal(
            HorizontalDistance(Wp1, Wp2) + HorizontalDistance(Wp2, Wp3),
            linearRoute.TotalDistanceMeters,
            4
        );
    }

    [Fact]
    public void BuildRoute_ZeroTotalDistance_ReturnsNull()
    {
        // Arrange
        ImmutableArray<MissionRouteItem> items =
        [
            Item(0, MavCmd.MavCmdNavTakeoff, Wp1),
            Item(1, MavCmd.MavCmdNavLand, Wp1),
        ];

        // Act
        var route = _calculator.BuildRoute(items);

        // Assert
        Assert.Null(route);
    }

    [Fact]
    public void BuildRoute_UnsortedMixedAltitudeAndNonNavigableItems_FiltersSortsAndUses2DDistance()
    {
        // Arrange
        var startMsl = new GeoPoint(Wp1.Latitude, Wp1.Longitude, 191.4);
        var nextRelative = new GeoPoint(Wp2.Latitude, Wp2.Longitude, 20.0);
        ImmutableArray<MissionRouteItem> items =
        [
            Waypoint(5, nextRelative),
            Item(0, MavCmd.MavCmdNavTakeoff, new GeoPoint(0, 0, 20)),
            Item(2, MavCmd.MavCmdDoChangeSpeed, new GeoPoint(0, 0, 0)),
            Item(3, MavCmd.MavCmdNavLoiterTime, new GeoPoint(0, 0, 20)),
            Item(4, MavCmd.MavCmdNavContinueAndChangeAlt, Wp3),
            Waypoint(1, startMsl),
            Item(6, MavCmd.MavCmdNavReturnToLaunch, new GeoPoint(0, 0, 0)),
        ];

        // Act
        var route = _calculator.BuildRoute(items);

        // Assert
        Assert.NotNull(route);
        Assert.Equal([1, 5], [.. route.Waypoints.Select(x => x.Index)]);
        Assert.Equal(HorizontalDistance(startMsl, nextRelative), route.TotalDistanceMeters, 4);
    }

    [Fact]
    public void Calculate_InvalidRoute_ReturnsNull()
    {
        // Arrange
        var emptyRoute = new MissionRoute([], 100.0);
        var zeroDistanceRoute = new MissionRoute([Waypoint(0, Wp1), Waypoint(1, Wp2)], 0.0);
        var nanDistanceRoute = new MissionRoute([Waypoint(0, Wp1), Waypoint(1, Wp2)], double.NaN);

        // Act & Assert
        Assert.Null(_calculator.Calculate(CreateInput(null!, Wp1, 1)));
        Assert.Null(_calculator.Calculate(CreateInput(emptyRoute, Wp1, 1)));
        Assert.Null(_calculator.Calculate(CreateInput(zeroDistanceRoute, Wp1, 1)));
        Assert.Null(_calculator.Calculate(CreateInput(nanDistanceRoute, Wp1, 1)));
    }

    [Theory]
    [InlineData(double.NaN, 37.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(214.7483647, 37.0)]
    [InlineData(55.0, -181.0)]
    public void Calculate_InvalidVehiclePosition_ReturnsNull(double lat, double lon)
    {
        // Arrange
        var route = BuildRequiredRoute([Waypoint(0, Wp1), Waypoint(1, Wp2)]);

        // Act
        var result = _calculator.Calculate(CreateInput(route, new GeoPoint(lat, lon, 100), 1));

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public void Calculate_OutOfRangeCurrentIndex_ReturnsNull()
    {
        // Arrange
        var route = BuildRequiredRoute([Waypoint(1, Wp1), Waypoint(2, Wp2)]);

        // Act
        var belowMin = _calculator.Calculate(
            CreateInput(route, Midpoint(Wp1, Wp2), currentIndex: 0, minIndex: 1, maxIndex: 2)
        );
        var unreachedMaxPlusOne = _calculator.Calculate(
            CreateInput(route, Midpoint(Wp1, Wp2), currentIndex: 3, minIndex: 1, maxIndex: 2)
        );
        var beyondMaxPlusOne = _calculator.Calculate(
            CreateInput(
                route,
                Midpoint(Wp1, Wp2),
                currentIndex: 4,
                reached: [2],
                minIndex: 1,
                maxIndex: 2
            )
        );

        // Assert
        Assert.Null(belowMin);
        Assert.Null(unreachedMaxPlusOne);
        Assert.Null(beyondMaxPlusOne);
    }

    [Fact]
    public void Calculate_FirstWaypointActive_PassedDistanceIsZeroAndRemainingIncludesApproach()
    {
        // Arrange
        var route = BuildRequiredRoute([Waypoint(0, Wp1), Waypoint(1, Wp2)]);
        var missionDistance = HorizontalDistance(Wp1, Wp2);
        var approachDistance = HorizontalDistance(Home, Wp1);

        // Act
        var result = _calculator.Calculate(CreateInput(route, Home, currentIndex: 0));

        // Assert
        var progress = Assert.NotNull(result);
        Assert.Equal(0.0, progress.PassedDistanceMeters, 6);
        Assert.Equal(approachDistance + missionDistance, progress.RemainingDistanceMeters, 4);
    }

    [Fact]
    public void Calculate_MultiLegProgression_CalculatesPassedAndRemainingDistances()
    {
        // Arrange
        var route = BuildRequiredRoute([Waypoint(0, Wp1), Waypoint(1, Wp2), Waypoint(2, Wp3)]);
        var leg1 = HorizontalDistance(Wp1, Wp2);
        var leg2 = HorizontalDistance(Wp2, Wp3);
        var midLeg1 = Midpoint(Wp1, Wp2);
        var midLeg2 = Midpoint(Wp2, Wp3);

        // Act
        var onLeg1 = _calculator.Calculate(
            CreateInput(route, midLeg1, currentIndex: 1, minIndex: 0, maxIndex: 2)
        );
        var onLeg2 = _calculator.Calculate(
            CreateInput(route, midLeg2, currentIndex: 2, reached: [1], minIndex: 0, maxIndex: 2)
        );
        var completedAtMaxPlusOne = _calculator.Calculate(
            CreateInput(route, midLeg2, currentIndex: 3, reached: [1, 2], minIndex: 0, maxIndex: 2)
        );

        // Assert
        var toWp2 = HorizontalDistance(midLeg1, Wp2);
        var p1 = Assert.NotNull(onLeg1);
        Assert.Equal(leg1 - toWp2, p1.PassedDistanceMeters, 4);
        Assert.Equal(toWp2 + leg2, p1.RemainingDistanceMeters, 4);
        Assert.Equal(0.0, p1.ConfirmedPassedDistanceMeters, 6);

        var toWp3 = HorizontalDistance(midLeg2, Wp3);
        var p2 = Assert.NotNull(onLeg2);
        Assert.Equal(leg1 + (leg2 - toWp3), p2.PassedDistanceMeters, 4);
        Assert.Equal(toWp3, p2.RemainingDistanceMeters, 4);
        Assert.Equal(leg1, p2.ConfirmedPassedDistanceMeters, 4);

        var done = Assert.NotNull(completedAtMaxPlusOne);
        Assert.Equal(route.TotalDistanceMeters, done.PassedDistanceMeters, 4);
        Assert.Equal(0.0, done.RemainingDistanceMeters, 6);
        Assert.Equal(route.TotalDistanceMeters, done.ConfirmedPassedDistanceMeters, 4);
    }

    [Fact]
    public void Calculate_OffTrackFartherThanLegLength_ClampsLegPassedToZero()
    {
        // Arrange
        var route = BuildRequiredRoute([Waypoint(0, Wp1), Waypoint(1, Wp2)]);

        // Act
        var result = _calculator.Calculate(CreateInput(route, Home, currentIndex: 1));

        // Assert
        var progress = Assert.NotNull(result);
        Assert.Equal(0.0, progress.PassedDistanceMeters, 6);
        Assert.Equal(HorizontalDistance(Home, Wp2), progress.RemainingDistanceMeters, 4);
    }

    [Fact]
    public void Calculate_LastWaypointReachedWithUnchangedCurrent_StaysAtFullDistanceEvenWhenDriftingAway()
    {
        // Arrange
        var route = BuildRequiredRoute([Waypoint(0, Wp1), Waypoint(1, Wp2)]);

        // Act
        var onReach = _calculator.Calculate(
            CreateInput(route, new GeoPoint(55.00195, 37.0000, 100), currentIndex: 1, reached: [1])
        );
        var afterDrift = _calculator.Calculate(
            CreateInput(route, Home, currentIndex: 1, reached: [1])
        );

        // Assert
        var reached = Assert.NotNull(onReach);
        Assert.Equal(route.TotalDistanceMeters, reached.PassedDistanceMeters, 4);
        Assert.Equal(0.0, reached.RemainingDistanceMeters, 6);

        var drifted = Assert.NotNull(afterDrift);
        Assert.Equal(route.TotalDistanceMeters, drifted.PassedDistanceMeters, 4);
        Assert.Equal(0.0, drifted.RemainingDistanceMeters, 6);
    }

    [Fact]
    public void Calculate_IntermediateWaypointReachedBeforeCurrentAdvances_SwitchesToNextLegWithoutSkippingUnreached()
    {
        // Arrange
        var route = BuildRequiredRoute([Waypoint(0, Wp1), Waypoint(1, Wp2), Waypoint(2, Wp1)]);
        var leg = HorizontalDistance(Wp1, Wp2);
        var mid = Midpoint(Wp2, Wp1);

        // Act
        var onIntermediateReach = _calculator.Calculate(
            CreateInput(route, mid, currentIndex: 1, reached: [0, 1], minIndex: 0, maxIndex: 2)
        );
        var onSkippedReach = _calculator.Calculate(
            CreateInput(route, mid, currentIndex: 1, reached: [0, 2], minIndex: 0, maxIndex: 2)
        );
        var onAllReached = _calculator.Calculate(
            CreateInput(route, mid, currentIndex: 1, reached: [0, 1, 2], minIndex: 0, maxIndex: 2)
        );

        // Assert
        var toReturnStart = HorizontalDistance(mid, Wp1);
        var intermediate = Assert.NotNull(onIntermediateReach);
        Assert.Equal(leg + (leg - toReturnStart), intermediate.PassedDistanceMeters, 4);
        Assert.Equal(toReturnStart, intermediate.RemainingDistanceMeters, 4);
        Assert.Equal(leg, intermediate.ConfirmedPassedDistanceMeters, 4);

        var toTurnaround = HorizontalDistance(mid, Wp2);
        var skipped = Assert.NotNull(onSkippedReach);
        Assert.Equal(leg - toTurnaround, skipped.PassedDistanceMeters, 4);
        Assert.Equal(toTurnaround + leg, skipped.RemainingDistanceMeters, 4);
        Assert.Equal(0.0, skipped.ConfirmedPassedDistanceMeters, 6);

        var allReached = Assert.NotNull(onAllReached);
        Assert.Equal(route.TotalDistanceMeters, allReached.PassedDistanceMeters, 4);
        Assert.Equal(0.0, allReached.RemainingDistanceMeters, 6);
        Assert.Equal(route.TotalDistanceMeters, allReached.ConfirmedPassedDistanceMeters, 4);
    }

    [Fact]
    public void Calculate_TrailingRtlAndCompletedState_ExcludesReturnLegAndReportsFullDistance()
    {
        // Arrange
        ImmutableArray<MissionRouteItem> items =
        [
            Waypoint(0, Wp1),
            Waypoint(1, Wp2),
            Item(2, MavCmd.MavCmdNavReturnToLaunch, new GeoPoint(0, 0, 0)),
        ];
        var route = BuildRequiredRoute(items);

        // Act
        var duringRtl = _calculator.Calculate(
            CreateInput(
                route,
                Midpoint(Wp2, Home),
                currentIndex: 2,
                reached: [1],
                minIndex: 0,
                maxIndex: 2
            )
        );
        var atMaxPlusOne = _calculator.Calculate(
            CreateInput(
                route,
                Midpoint(Wp2, Home),
                currentIndex: 3,
                reached: [1],
                minIndex: 0,
                maxIndex: 2
            )
        );
        var completedByState = _calculator.Calculate(
            CreateInput(
                route,
                Wp1,
                currentIndex: 99,
                isCompletedByState: true,
                minIndex: 0,
                maxIndex: 2
            )
        );

        // Assert
        Assert.Equal(HorizontalDistance(Wp1, Wp2), route.TotalDistanceMeters, 4);

        var rtlProgress = Assert.NotNull(duringRtl);
        Assert.Equal(route.TotalDistanceMeters, rtlProgress.PassedDistanceMeters, 4);
        Assert.Equal(0.0, rtlProgress.RemainingDistanceMeters, 6);

        var maxPlusOneProgress = Assert.NotNull(atMaxPlusOne);
        Assert.Equal(route.TotalDistanceMeters, maxPlusOneProgress.PassedDistanceMeters, 4);
        Assert.Equal(0.0, maxPlusOneProgress.RemainingDistanceMeters, 6);

        var stateCompleted = Assert.NotNull(completedByState);
        Assert.Equal(route.TotalDistanceMeters, stateCompleted.PassedDistanceMeters, 4);
        Assert.Equal(0.0, stateCompleted.RemainingDistanceMeters, 6);
    }

    private MissionRoute BuildRequiredRoute(ImmutableArray<MissionRouteItem> items)
    {
        var route = _calculator.BuildRoute(items);
        Assert.NotNull(route);
        return route;
    }

    private static MissionRouteProgressInput CreateInput(
        MissionRoute route,
        GeoPoint position,
        ushort currentIndex,
        HashSet<ushort>? reached = null,
        bool isCompletedByState = false,
        ushort minIndex = 0,
        ushort maxIndex = 1
    ) =>
        new(
            route,
            position,
            currentIndex,
            reached ?? [],
            isCompletedByState,
            minIndex,
            maxIndex
        );

    private static MissionRouteItem Waypoint(ushort index, GeoPoint location) =>
        new(index, MavCmd.MavCmdNavWaypoint, location);

    private static MissionRouteItem Item(ushort index, MavCmd command, GeoPoint location) =>
        new(index, command, location);

    private static double HorizontalDistance(GeoPoint a, GeoPoint b) =>
        GeoMath.Distance(a.Latitude, a.Longitude, b.Latitude, b.Longitude);

    private static GeoPoint Midpoint(GeoPoint a, GeoPoint b) =>
        new(
            (a.Latitude + b.Latitude) / 2.0,
            (a.Longitude + b.Longitude) / 2.0,
            (a.Altitude + b.Altitude) / 2.0
        );
}
