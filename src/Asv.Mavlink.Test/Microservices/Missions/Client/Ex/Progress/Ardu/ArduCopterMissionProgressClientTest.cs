using Asv.Mavlink.Common;
using JetBrains.Annotations;
using Xunit;

namespace Asv.Mavlink.Test;

[TestSubject(typeof(ArduCopterMissionProgressClient))]
public sealed class ArduCopterMissionProgressClientTest(ITestOutputHelper log)
    : MissionProgressClientTestBase(log)
{
    public static TheoryData<ICustomMode, bool> Modes =>
        new()
        {
            { ArduCopterMode.Guided, false },
            { ArduCopterMode.Loiter, false },
            { ArduCopterMode.Rtl, false },
            { ArduCopterMode.Auto, true },
        };

    protected override ICustomMode MissionMode => ArduCopterMode.Auto;
    protected override ICustomMode NonMissionMode => ArduCopterMode.Stabilize;
    protected override ushort OtherAutopilotTotalForTwoExecutableWaypoints => 3;
    protected override int NonExecutableLeadingItems => 1;

    [Fact]
    public void ItemState_HomeOnlyMission_IsNull()
    {
        // Arrange
        var sut = Client;
        AddWaypoint(0, Home);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;

        // Act
        SetMissionCurrent(0);

        // Assert
        Assert.Null(sut.State.CurrentValue);
        Assert.Null(sut.ItemState.CurrentValue);
    }

    [Fact]
    public void State_HomeFarFromFirstExecutableWaypoint_ExcludesHomeFromRouteDistance()
    {
        // Arrange
        var sut = Client;
        AddWaypoint(0, Home);
        AddItem(1, MavCmd.MavCmdNavTakeoff, Wp1);
        AddWaypoint(2, Wp2);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;
        Position.Value = Wp1;

        // Act
        SetMissionCurrent(1);

        // Assert
        var expectedDistanceKm = HorizontalDistanceKm(Wp1, Wp2);
        var state = sut.State.CurrentValue;
        Assert.NotNull(state);
        Assert.Equal(expectedDistanceKm, state.MissionDistance, 5);
        Assert.Equal(0.0, state.PassedDistance, 6);
        Assert.Equal(0.0, state.Progress, 6);
        Assert.Equal(expectedDistanceKm, state.RemainingDistance, 5);
    }

    [Fact]
    public void State_SeqZeroActiveWithExecutableRoute_ReportsZeroProgressAndApproachToFirstWaypoint()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        var missionDistanceKm = HorizontalDistanceKm(Wp1, Wp2);
        var approachDistanceKm = HorizontalDistanceKm(Home, Wp1);

        // Act
        Position.Value = Home;
        SetMissionCurrent(0);

        // Assert
        var state = sut.State.CurrentValue;
        Assert.NotNull(state);
        Assert.Equal(missionDistanceKm, state.MissionDistance, 5);
        Assert.Equal(0.0, state.PassedDistance, 6);
        Assert.Equal(0.0, state.Progress, 6);
        Assert.Equal(approachDistanceKm + missionDistanceKm, state.RemainingDistance, 5);
        Assert.Equal(
            new MissionItemProgressState(0, 2, MissionExecutionStatus.Active, null),
            sut.ItemState.CurrentValue
        );
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void State_ArduCopterMode_MatchesExpectedAvailability(
        ICustomMode mode,
        bool expectedHasValue
    )
    {
        // Arrange
        var sut = Client;
        AddLeadingNonExecutableItemIfNeeded();
        AddWaypoint(FirstExecutableSeq, Wp1);
        AddWaypoint(SecondExecutableSeq, Wp2);
        IsSynced.Value = true;
        IsArmed.Value = true;
        SetMissionCurrent(SecondExecutableSeq);
        Position.Value = Midpoint(Wp1, Wp2);

        // Act
        Mode.Value = mode;

        // Assert
        Assert.Equal(expectedHasValue, sut.State.CurrentValue is not null);
        Assert.Equal(expectedHasValue, sut.ItemState.CurrentValue is not null);
    }

    protected override MissionProgressClient CreateProgressClient(
        IMissionClientEx missionClient,
        IMissionStatusClient missionStatusClient,
        IPositionClientEx positionClient,
        IGnssClientEx gnssClient,
        IModeClient modeClient,
        IMissionRouteProgressCalculator routeCalculator
    ) =>
        new ArduCopterMissionProgressClient(
            missionClient,
            missionStatusClient,
            positionClient,
            gnssClient,
            modeClient,
            routeCalculator
        );
}
