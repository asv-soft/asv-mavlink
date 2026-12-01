using Asv.Mavlink.Common;
using JetBrains.Annotations;
using Xunit;

namespace Asv.Mavlink.Test;

[TestSubject(typeof(Px4CopterMissionProgressClient))]
public sealed class Px4CopterMissionProgressClientTest(ITestOutputHelper log)
    : MissionProgressClientTestBase(log)
{
    public static TheoryData<ICustomMode, bool> Modes =>
        new()
        {
            { Px4Mode.TakeOff, false },
            { Px4Mode.Land, false },
            { Px4Mode.RTL, false },
            { Px4Mode.Mission, true },
        };

    protected override ICustomMode MissionMode => Px4Mode.Mission;
    protected override ICustomMode NonMissionMode => Px4Mode.Loiter;
    protected override ushort OtherAutopilotTotalForTwoExecutableWaypoints => 1;
    protected override int NonExecutableLeadingItems => 0;

    [Fact]
    public void ItemState_SingleItemAtSeqZero_IsExecutable()
    {
        // Arrange
        var sut = Client;
        AddItem(0, MavCmd.MavCmdNavTakeoff, Home);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;

        // Act
        SetMissionCurrent(0);
        var active = sut.ItemState.CurrentValue;

        EmitReached(0);
        var reachedWhileActive = sut.ItemState.CurrentValue;

        SetMissionCurrent(0, MissionState.MissionStateComplete);
        var completed = sut.ItemState.CurrentValue;

        // Assert
        Assert.Null(sut.State.CurrentValue);
        Assert.Equal(
            new MissionItemProgressState(
                0,
                1,
                MissionExecutionStatus.Active,
                new MissionCurrentItem(0, MavCmd.MavCmdNavTakeoff)
            ),
            active
        );
        Assert.Equal(
            new MissionItemProgressState(
                1,
                1,
                MissionExecutionStatus.Active,
                new MissionCurrentItem(0, MavCmd.MavCmdNavTakeoff)
            ),
            reachedWhileActive
        );
        Assert.Equal(
            new MissionItemProgressState(1, 1, MissionExecutionStatus.Complete, null),
            completed
        );
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void State_Px4AutoSubMode_MatchesExpectedAvailability(
        ICustomMode mode,
        bool expectedHasValue
    )
    {
        // Arrange
        var sut = Client;
        AddWaypoint(0, Wp1);
        AddWaypoint(1, Wp2);
        IsSynced.Value = true;
        IsArmed.Value = true;
        SetMissionCurrent(1);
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
        new Px4CopterMissionProgressClient(
            missionClient,
            missionStatusClient,
            positionClient,
            gnssClient,
            modeClient,
            routeCalculator
        );
}
