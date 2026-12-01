using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Asv.Common;
using Asv.Mavlink.Common;
using Moq;
using ObservableCollections;
using R3;
using Xunit;

namespace Asv.Mavlink.Test;

public abstract class MissionProgressClientTestBase(ITestOutputHelper log)
    : ClientTestBase<MissionProgressClient>(log), IAsyncLifetime
{
    protected static readonly GeoPoint Home = new(55.0000, 37.0000, 100);
    protected static readonly GeoPoint Wp1 = new(55.0010, 37.0000, 100);
    protected static readonly GeoPoint Wp2 = new(55.0020, 37.0000, 100);
    protected static readonly GeoPoint Wp3 = new(55.0030, 37.0000, 100);

    protected ObservableList<MissionItem> MissionItems { get; } = [];
    protected ReactiveProperty<bool> IsSynced { get; } = new(false);
    protected ReactiveProperty<MissionCurrentPayload?> RawMissionCurrent { get; } = new(null);
    protected Subject<ushort> MissionReachedStream { get; } = new();
    protected ReactiveProperty<GeoPoint> Position { get; } = new(Wp1);
    protected ReactiveProperty<bool> IsArmed { get; } = new(true);
    protected ReactiveProperty<double> GroundVelocity { get; } = new(10.0);
    protected ReactiveProperty<ICustomMode> Mode { get; } = new(null!);

    protected Mock<IMissionStatusClient> MissionStatusMock { get; } = new();
    protected Mock<IMissionClientEx> MissionMock { get; } = new();
    protected Mock<IPositionClientEx> PositionMock { get; } = new();
    protected Mock<IGnssClientEx> GnssMock { get; } = new();
    protected Mock<IGnssStatusClient> GnssMainMock { get; } = new();
    protected Mock<IModeClient> ModeMock { get; } = new();

    protected abstract ICustomMode MissionMode { get; }
    protected abstract ICustomMode NonMissionMode { get; }
    protected abstract ushort OtherAutopilotTotalForTwoExecutableWaypoints { get; }
    protected abstract int NonExecutableLeadingItems { get; }

    protected ushort FirstExecutableSeq => (ushort)NonExecutableLeadingItems;
    protected ushort SecondExecutableSeq => (ushort)(FirstExecutableSeq + 1);
    protected ushort ThirdExecutableSeq => (ushort)(FirstExecutableSeq + 2);

    public ValueTask InitializeAsync() => new(Client.Init(Xunit.TestContext.Current.CancellationToken));

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public void Constructor_NullArguments_Throws()
    {
        var mission = MissionMock.Object;
        var status = MissionStatusMock.Object;
        var position = PositionMock.Object;
        var gnss = GnssMock.Object;
        var mode = ModeMock.Object;
        var calculator = HorizontalMissionRouteProgressCalculator.Instance;

        Assert.Throws<ArgumentNullException>(() => CreateProgressClient(null!, status, position, gnss, mode, calculator));
        Assert.Throws<ArgumentNullException>(() => CreateProgressClient(mission, null!, position, gnss, mode, calculator));
        Assert.Throws<ArgumentNullException>(() => CreateProgressClient(mission, status, null!, gnss, mode, calculator));
        Assert.Throws<ArgumentNullException>(() => CreateProgressClient(mission, status, position, null!, mode, calculator));
        Assert.Throws<ArgumentNullException>(() => CreateProgressClient(mission, status, position, gnss, null!, calculator));
        Assert.Throws<ArgumentNullException>(() => CreateProgressClient(mission, status, position, gnss, mode, null!));
    }

    [Fact]
    public async Task Init_AlreadyActiveInputs_PublishesInitialStateToExistingSubscribers()
    {
        // Arrange
        SetupActiveTwoWaypointMission();
        await using var freshClient = CreateProgressClient(
            MissionMock.Object,
            MissionStatusMock.Object,
            PositionMock.Object,
            GnssMock.Object,
            ModeMock.Object,
            HorizontalMissionRouteProgressCalculator.Instance
        );
        var observed = new List<MissionProgressState?>();
        var observedItems = new List<MissionItemProgressState?>();
        using var sub = freshClient.State.Subscribe(observed.Add);
        using var itemSub = freshClient.ItemState.Subscribe(observedItems.Add);

        // Act
        await freshClient.Init(Xunit.TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, observed.Count);
        Assert.Null(observed[0]);
        var state = observed[1];
        Assert.NotNull(state);
        Assert.InRange(state.Progress, 0.45, 0.55);

        Assert.Equal(2, observedItems.Count);
        Assert.Null(observedItems[0]);
        var itemState = observedItems[1];
        Assert.NotNull(itemState);
        Assert.Equal(2, itemState.TotalItems);
        Assert.Equal(1, itemState.CompletedItems);
        Assert.Equal(MissionExecutionStatus.Active, itemState.Status);
        Assert.Equal(
            new MissionCurrentItem(SecondExecutableSeq, MavCmd.MavCmdNavWaypoint),
            itemState.CurrentItem
        );
    }

    [Fact]
    public void State_NoMissionCurrentPacketReceived_IsNull()
    {
        // Arrange
        var sut = Client;
        AddLeadingNonExecutableItemIfNeeded();
        AddWaypoint(FirstExecutableSeq, Wp1);
        AddWaypoint(SecondExecutableSeq, Wp2);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Position.Value = Midpoint(Wp1, Wp2);

        // Act
        Mode.Value = MissionMode;

        // Assert
        Assert.Null(sut.State.CurrentValue);
        Assert.Null(sut.ItemState.CurrentValue);
    }

    [Fact]
    public void State_NotSynced_IsNull()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        IsSynced.Value = false;

        // Assert
        Assert.Null(sut.State.CurrentValue);
        Assert.Null(sut.ItemState.CurrentValue);
    }

    [Theory]
    [InlineData((ushort)1)]
    [InlineData((ushort)97)]
    public void State_OutOfRangeCurrentIndex_IsNull(ushort offsetBeyondLast)
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        SetMissionCurrent((ushort)(SecondExecutableSeq + offsetBeyondLast));

        // Assert
        Assert.Null(sut.State.CurrentValue);
        Assert.Null(sut.ItemState.CurrentValue);
    }

    [Fact]
    public void State_OtherAutopilotMissionTotal_IsNull()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        SetMissionCurrent(
            SecondExecutableSeq,
            total: OtherAutopilotTotalForTwoExecutableWaypoints
        );

        // Assert
        Assert.Null(sut.State.CurrentValue);
        Assert.Null(sut.ItemState.CurrentValue);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void State_ValidMissionTotal_CalculatesProgress(bool useAutopilotTotal)
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        SetMissionCurrent(SecondExecutableSeq, total: 10);
        var stateWithMismatchedTotal = sut.State.CurrentValue;
        var itemStateWithMismatchedTotal = sut.ItemState.CurrentValue;
        var validTotal = useAutopilotTotal ? (ushort)2 : (ushort)0;

        // Act
        SetMissionCurrent(SecondExecutableSeq, total: validTotal);

        // Assert
        Assert.Null(stateWithMismatchedTotal);
        Assert.Null(itemStateWithMismatchedTotal);
        var state = sut.State.CurrentValue;
        Assert.NotNull(state);
        Assert.InRange(state.Progress, 0.45, 0.55);
    }

    [Theory]
    [InlineData(MissionState.MissionStateNotStarted, (byte)1)]
    [InlineData(MissionState.MissionStateActive, (byte)2)]
    public void State_NotStartedOrSuspendedMission_IsNull(
        MissionState missionState,
        byte missionMode
    )
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        SetMissionCurrent(SecondExecutableSeq, missionState, missionMode: missionMode);

        // Assert
        Assert.Null(sut.State.CurrentValue);
        Assert.Null(sut.ItemState.CurrentValue);
    }

    [Theory]
    [InlineData(MissionState.MissionStateNoMission, (ushort)0)]
    [InlineData(MissionState.MissionStateUnknown, ushort.MaxValue)]
    public void StateAndItemState_NoMissionInvalidatesSnapshotUntilResync(
        MissionState noMissionState,
        ushort noMissionTotal
    )
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        SetMissionCurrent(SecondExecutableSeq, noMissionState, total: noMissionTotal);
        var stateOnNoMission = sut.State.CurrentValue;
        var itemStateOnNoMission = sut.ItemState.CurrentValue;

        SetMissionCurrent(SecondExecutableSeq);
        var stateWithoutResync = sut.State.CurrentValue;
        var itemStateWithoutResync = sut.ItemState.CurrentValue;

        IsSynced.Value = false;
        IsSynced.Value = true;
        SetMissionCurrent(SecondExecutableSeq);

        // Assert
        Assert.Null(stateOnNoMission);
        Assert.Null(itemStateOnNoMission);
        Assert.Null(stateWithoutResync);
        Assert.Null(itemStateWithoutResync);
        var state = sut.State.CurrentValue;
        Assert.NotNull(state);
        Assert.InRange(state.Progress, 0.45, 0.55);
        var itemState = sut.ItemState.CurrentValue;
        Assert.NotNull(itemState);
        Assert.Equal(1, itemState.CompletedItems);
        Assert.Equal(2, itemState.TotalItems);
    }

    [Theory]
    [InlineData(MissionState.MissionStateUnknown)]
    [InlineData(MissionState.MissionStateActive)]
    [InlineData(MissionState.MissionStatePaused)]
    public void State_DisarmedBeforeCompletion_IsNull(MissionState missionState)
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        SetMissionCurrent(SecondExecutableSeq, missionState);

        // Act
        IsArmed.Value = false;

        // Assert
        Assert.Null(sut.State.CurrentValue);
        Assert.Null(sut.ItemState.CurrentValue);
    }

    [Theory]
    [InlineData(MissionState.MissionStateUnknown, MissionExecutionStatus.Unknown)]
    [InlineData(MissionState.MissionStateActive, MissionExecutionStatus.Active)]
    [InlineData(MissionState.MissionStatePaused, MissionExecutionStatus.Paused)]
    public void State_ArmedWithActiveOrLegacyMissionState_CalculatesProgress(
        MissionState missionState,
        MissionExecutionStatus expectedItemStatus
    )
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        SetMissionCurrent(SecondExecutableSeq, missionState);

        // Assert
        var state = sut.State.CurrentValue;
        Assert.NotNull(state);
        Assert.InRange(state.Progress, 0.45, 0.55);
        Assert.Equal(
            new MissionItemProgressState(
                1,
                2,
                expectedItemStatus,
                new MissionCurrentItem(SecondExecutableSeq, MavCmd.MavCmdNavWaypoint)
            ),
            sut.ItemState.CurrentValue
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void State_MissionStateComplete_Reports100PercentEvenWhenDisarmed(bool isArmed)
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        var expectedDistanceKm = HorizontalDistanceKm(Wp1, Wp2);

        // Act
        IsArmed.Value = isArmed;
        Position.Value = Wp1;
        SetMissionCurrent(SecondExecutableSeq, MissionState.MissionStateComplete);

        // Assert
        var state = sut.State.CurrentValue;
        Assert.NotNull(state);
        Assert.Equal(expectedDistanceKm, state.MissionDistance, 5);
        Assert.Equal(expectedDistanceKm, state.PassedDistance, 5);
        Assert.Equal(1.0, state.Progress, 6);
        Assert.Equal(0.0, state.RemainingDistance, 6);
        Assert.Equal(0.0, state.RemainingTime, 6);
        Assert.Equal(
            new MissionItemProgressState(2, 2, MissionExecutionStatus.Complete, null),
            sut.ItemState.CurrentValue
        );
    }

    [Fact]
    public void State_LastWaypointReachedWithUnchangedCurrent_StaysAt100PercentEvenWhenDriftingAway()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        var expectedDistanceKm = HorizontalDistanceKm(Wp1, Wp2);
        Position.Value = new GeoPoint(55.00195, 37.0000, 100);

        // Act
        EmitReached(SecondExecutableSeq);
        var stateOnReach = sut.State.CurrentValue;
        Position.Value = Home;
        var stateAfterDrift = sut.State.CurrentValue;

        // Assert
        var reached = stateOnReach;
        Assert.NotNull(reached);
        Assert.Equal(1.0, reached.Progress, 6);
        Assert.Equal(expectedDistanceKm, reached.PassedDistance, 5);
        Assert.Equal(0.0, reached.RemainingDistance, 6);
        Assert.Equal(0.0, reached.RemainingTime, 6);

        var drifted = stateAfterDrift;
        Assert.NotNull(drifted);
        Assert.Equal(1.0, drifted.Progress, 6);
        Assert.Equal(expectedDistanceKm, drifted.PassedDistance, 5);
        Assert.Equal(0.0, drifted.RemainingDistance, 6);
        Assert.Equal(0.0, drifted.RemainingTime, 6);
    }

    [Fact]
    public void State_MissionRestartAfterLeavingMode_ResetsReachedAndCompletesOnSecondReach()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        EmitReached(SecondExecutableSeq);

        // Act
        Mode.Value = NonMissionMode;
        Mode.Value = MissionMode;
        SetMissionCurrent(SecondExecutableSeq);
        Position.Value = Midpoint(Wp1, Wp2);
        var midSecondRun = sut.State.CurrentValue;

        EmitReached(SecondExecutableSeq);
        var doneSecondRun = sut.State.CurrentValue;

        // Assert
        var mid = midSecondRun;
        Assert.NotNull(mid);
        Assert.InRange(mid.Progress, 0.45, 0.55);

        var done = doneSecondRun;
        Assert.NotNull(done);
        Assert.Equal(1.0, done.Progress, 6);
        Assert.Equal(0.0, done.RemainingDistance, 6);
    }

    [Theory]
    [InlineData(true, MissionState.MissionStateActive, MissionState.MissionStateActive, 0.5)]
    [InlineData(false, MissionState.MissionStateComplete, MissionState.MissionStateActive, 0.5)]
    [InlineData(false, MissionState.MissionStateComplete, MissionState.MissionStatePaused, 0.5)]
    [InlineData(false, MissionState.MissionStatePaused, MissionState.MissionStateActive, 1.0)]
    public void State_SameMode_ClearsReachedOnRestartButPreservesItOnResume(
        bool jumpToFirstWaypoint,
        MissionState intermediateState,
        MissionState nextState,
        double expectedProgress
    )
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        EmitReached(SecondExecutableSeq);
        Assert.NotNull(sut.State.CurrentValue);
        Assert.Equal(1.0, sut.State.CurrentValue.Progress);

        // Act
        SetMissionCurrent(
            jumpToFirstWaypoint ? FirstExecutableSeq : SecondExecutableSeq,
            intermediateState
        );
        SetMissionCurrent(SecondExecutableSeq, nextState);
        Position.OnNext(Position.Value);

        // Assert
        var current = sut.State.CurrentValue;
        Assert.NotNull(current);
        Assert.Equal(expectedProgress, current.Progress, 5);
        Assert.Equal(current.MissionDistance * (1 - expectedProgress), current.RemainingDistance, 5);
    }

    [Fact]
    public void State_MultiLegMissionProgression_CalculatesDistancesProgressAndEta()
    {
        // Arrange
        var sut = Client;
        AddLeadingNonExecutableItemIfNeeded();
        AddWaypoint(FirstExecutableSeq, Wp1);
        AddWaypoint(SecondExecutableSeq, Wp2);
        AddWaypoint(ThirdExecutableSeq, Wp3);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;
        GroundVelocity.Value = 10.0;

        var leg1 = HorizontalDistance(Wp1, Wp2);
        var leg2 = HorizontalDistance(Wp2, Wp3);
        var totalPath = leg1 + leg2;
        var midLeg1 = Midpoint(Wp1, Wp2);
        var midLeg2 = Midpoint(Wp2, Wp3);
        var snapshots = new List<MissionProgressState?>();

        // Act
        SetMissionCurrent(SecondExecutableSeq);
        Position.Value = midLeg1;
        snapshots.Add(sut.State.CurrentValue);

        EmitReached(SecondExecutableSeq);
        SetMissionCurrent(ThirdExecutableSeq);
        Position.Value = midLeg2;
        snapshots.Add(sut.State.CurrentValue);

        EmitReached(ThirdExecutableSeq);
        SetMissionCurrent((ushort)(ThirdExecutableSeq + 1));
        snapshots.Add(sut.State.CurrentValue);

        // Assert
        var toWp2 = HorizontalDistance(midLeg1, Wp2);
        var expectedRemaining1 = toWp2 + leg2;
        var expectedPassed1 = leg1 - toWp2;
        var state1 = snapshots[0];
        Assert.NotNull(state1);
        Assert.Equal(totalPath / 1000.0, state1.MissionDistance, 5);
        Assert.Equal(expectedRemaining1 / 1000.0, state1.RemainingDistance, 5);
        Assert.Equal(expectedPassed1 / 1000.0, state1.PassedDistance, 5);
        Assert.Equal(expectedPassed1 / totalPath, state1.Progress, 3);
        Assert.Equal(expectedRemaining1 / 10.0, state1.RemainingTime, 2);

        var toWp3 = HorizontalDistance(midLeg2, Wp3);
        var expectedPassed2 = leg1 + (leg2 - toWp3);
        var state2 = snapshots[1];
        Assert.NotNull(state2);
        Assert.Equal(toWp3 / 1000.0, state2.RemainingDistance, 5);
        Assert.Equal(expectedPassed2 / 1000.0, state2.PassedDistance, 5);
        Assert.Equal(expectedPassed2 / totalPath, state2.Progress, 3);
        Assert.Equal(toWp3 / 10.0, state2.RemainingTime, 2);

        var done = snapshots[2];
        Assert.NotNull(done);
        Assert.Equal(1.0, done.Progress, 6);
        Assert.Equal(0.0, done.RemainingDistance, 6);
        Assert.Equal(0.0, done.RemainingTime, 6);
    }

    [Fact]
    public void State_OutAndBackMissionWithLaggingCurrent_DoesNotRollBackAndResetsOnRewind()
    {
        // Arrange
        var sut = Client;
        AddLeadingNonExecutableItemIfNeeded();
        AddWaypoint(FirstExecutableSeq, Wp1);
        AddWaypoint(SecondExecutableSeq, Wp2);
        AddWaypoint(ThirdExecutableSeq, Wp1);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;
        var leg = HorizontalDistance(Wp1, Wp2);
        var mid = Midpoint(Wp2, Wp1);

        // Act
        SetMissionCurrent(SecondExecutableSeq);
        Position.Value = Wp2;
        var atTurnaround = sut.State.CurrentValue;

        Position.Value = mid;
        var laggingCurrentOnReturn = sut.State.CurrentValue;

        EmitReached(SecondExecutableSeq);
        var onIntermediateReachBeforeFreshGps = sut.State.CurrentValue;

        Position.OnNext(mid);
        var afterIntermediateReach = sut.State.CurrentValue;

        SetMissionCurrent(FirstExecutableSeq);
        SetMissionCurrent(SecondExecutableSeq);
        Position.OnNext(mid);
        var afterRewind = sut.State.CurrentValue;

        // Assert
        Assert.NotNull(atTurnaround);
        Assert.Equal(0.5, atTurnaround.Progress, 5);

        Assert.NotNull(laggingCurrentOnReturn);
        Assert.Equal(0.5, laggingCurrentOnReturn.Progress, 5);
        Assert.Equal(leg / 1000.0, laggingCurrentOnReturn.PassedDistance, 5);

        var toStart = HorizontalDistance(mid, Wp1);
        Assert.NotNull(onIntermediateReachBeforeFreshGps);
        Assert.Equal(0.5, onIntermediateReachBeforeFreshGps.Progress, 5);
        Assert.Equal(toStart / 1000.0, onIntermediateReachBeforeFreshGps.RemainingDistance, 5);

        Assert.NotNull(afterIntermediateReach);
        Assert.Equal((leg + (leg - toStart)) / (2.0 * leg), afterIntermediateReach.Progress, 5);
        Assert.Equal(toStart / 1000.0, afterIntermediateReach.RemainingDistance, 5);

        Assert.NotNull(afterRewind);
        Assert.InRange(afterRewind.Progress, 0.20, 0.30);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void State_OutAndBackMissionWithStaleGpsOnTurnaround_DoesNotSpikeBeforeFreshPositionArrives(
        bool advanceViaReached
    )
    {
        // Arrange
        var sut = Client;
        AddLeadingNonExecutableItemIfNeeded();
        AddWaypoint(FirstExecutableSeq, Wp1);
        AddWaypoint(SecondExecutableSeq, Wp2);
        AddWaypoint(ThirdExecutableSeq, Wp1);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;
        var leg = HorizontalDistance(Wp1, Wp2);
        var mid = Midpoint(Wp2, Wp1);
        var earlyOutbound = Midpoint(Wp1, mid);

        // Act
        SetMissionCurrent(SecondExecutableSeq);
        Position.Value = earlyOutbound;
        var outboundProgress = sut.State.CurrentValue;

        if (advanceViaReached)
        {
            EmitReached(SecondExecutableSeq);
        }
        else
        {
            SetMissionCurrent(ThirdExecutableSeq);
        }

        var onTransitionWithStaleGps = sut.State.CurrentValue;

        Position.Value = Wp2;
        var atTurnaround = sut.State.CurrentValue;

        Position.Value = mid;
        var onReturnMidpoint = sut.State.CurrentValue;

        // Assert
        Assert.NotNull(outboundProgress);
        Assert.InRange(outboundProgress.Progress, 0.10, 0.15);

        Assert.NotNull(onTransitionWithStaleGps);
        Assert.Equal(0.5, onTransitionWithStaleGps.Progress, 5);
        Assert.Equal(leg / 1000.0, onTransitionWithStaleGps.PassedDistance, 5);

        Assert.NotNull(atTurnaround);
        Assert.Equal(0.5, atTurnaround.Progress, 5);
        Assert.Equal(leg / 1000.0, atTurnaround.RemainingDistance, 5);

        var toStart = HorizontalDistance(mid, Wp1);
        Assert.NotNull(onReturnMidpoint);
        Assert.Equal((leg + (leg - toStart)) / (2.0 * leg), onReturnMidpoint.Progress, 5);
        Assert.Equal(toStart / 1000.0, onReturnMidpoint.RemainingDistance, 5);
    }

    [Fact]
    public void StateAndItemState_DisarmBeforeCompletion_ResetsLatchedProgressAndReached()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        Position.Value = Midpoint(Midpoint(Wp1, Wp2), Wp2);
        var beforeDisarm = sut.State.CurrentValue;

        // Act
        IsArmed.Value = false;
        Position.Value = Wp1;
        IsArmed.Value = true;
        var afterRearmActive = sut.State.CurrentValue;

        SetMissionCurrent(SecondExecutableSeq, MissionState.MissionStateUnknown);
        EmitReached(SecondExecutableSeq);
        var completedLegacy = sut.ItemState.CurrentValue;

        IsArmed.Value = false;
        IsArmed.Value = true;
        var afterRearmLegacy = sut.ItemState.CurrentValue;

        // Assert
        Assert.NotNull(beforeDisarm);
        Assert.InRange(beforeDisarm.Progress, 0.70, 0.80);

        Assert.NotNull(afterRearmActive);
        Assert.Equal(0.0, afterRearmActive.Progress, 6);

        Assert.Equal(
            new MissionItemProgressState(2, 2, MissionExecutionStatus.Complete, null),
            completedLegacy
        );
        Assert.Equal(
            new MissionItemProgressState(
                1,
                2,
                MissionExecutionStatus.Unknown,
                new MissionCurrentItem(SecondExecutableSeq, MavCmd.MavCmdNavWaypoint)
            ),
            afterRearmLegacy
        );
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    [InlineData(double.Epsilon)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void State_InvalidGroundVelocity_ProducesNaNRemainingTime(double velocity)
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        GroundVelocity.Value = velocity;

        // Assert
        var state = sut.State.CurrentValue;
        Assert.NotNull(state);
        Assert.True(double.IsNaN(state.RemainingTime));
    }

    [Fact]
    public void State_ModeAndMissionTransitions_UpdatesReactively()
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
        var observed = new List<bool>();
        using var sub = sut.State.Subscribe(state => observed.Add(state is not null));

        // Act
        Mode.Value = MissionMode;
        Mode.Value = NonMissionMode;
        Mode.Value = MissionMode;
        ClearMissionItems();

        // Assert
        Assert.Equal([false, true, false, true, false], observed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_SubsequentUpdates_StopPublishingAndDoNotThrow(bool useAsync)
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        var emissions = 0;
        var itemEmissions = 0;
        using var sub = sut.State.Skip(1).Subscribe(_ => emissions++);
        using var itemSub = sut.ItemState.Skip(1).Subscribe(_ => itemEmissions++);

        // Act
        if (useAsync)
        {
            await sut.DisposeAsync();
        }
        else
        {
            sut.Dispose();
        }

        var exception = Record.Exception(() =>
        {
            Position.Value = Wp2;
            SetMissionCurrent(SecondExecutableSeq, MissionState.MissionStateComplete);
            EmitReached(SecondExecutableSeq);
            Mode.Value = NonMissionMode;
            IsSynced.Value = false;
            IsArmed.Value = false;
            ClearMissionItems();
        });

        // Assert
        Assert.Null(exception);
        Assert.Equal(0, emissions);
        Assert.Equal(0, itemEmissions);
    }

    [Fact]
    public async Task Init_AfterDispose_ThrowsObjectDisposedException()
    {
        // Arrange
        SetupActiveTwoWaypointMission();
        var freshClient = CreateProgressClient(
            MissionMock.Object,
            MissionStatusMock.Object,
            PositionMock.Object,
            GnssMock.Object,
            ModeMock.Object,
            HorizontalMissionRouteProgressCalculator.Instance
        );
        freshClient.Dispose();

        // Act
        var task = freshClient.Init(Xunit.TestContext.Current.CancellationToken);

        // Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => task);
    }

    [Fact]
    public void ItemState_ActiveMissionThroughTrailingRtlAndComplete_TracksAllExecutableItems()
    {
        // Arrange
        var sut = Client;
        var start = FirstExecutableSeq;
        AddLeadingNonExecutableItemIfNeeded();
        AddItem(start, MavCmd.MavCmdNavTakeoff, Home);
        AddItem((ushort)(start + 1), MavCmd.MavCmdDoChangeSpeed, new GeoPoint(0, 0, 0));
        AddItem((ushort)(start + 2), MavCmd.MavCmdConditionDelay, new GeoPoint(0, 0, 0));
        AddWaypoint((ushort)(start + 3), Wp1);
        AddItem((ushort)(start + 4), MavCmd.MavCmdNavReturnToLaunch, new GeoPoint(0, 0, 0));
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;
        Position.Value = Home;
        var snapshots = new List<MissionItemProgressState?>();

        // Act
        SetMissionCurrent(start);
        snapshots.Add(sut.ItemState.CurrentValue);
        EmitReached(start);
        snapshots.Add(sut.ItemState.CurrentValue);
        SetMissionCurrent((ushort)(start + 1));
        snapshots.Add(sut.ItemState.CurrentValue);
        SetMissionCurrent((ushort)(start + 2));
        snapshots.Add(sut.ItemState.CurrentValue);
        SetMissionCurrent((ushort)(start + 4));
        snapshots.Add(sut.ItemState.CurrentValue);
        SetMissionCurrent((ushort)(start + 4), MissionState.MissionStateComplete);
        IsArmed.Value = false;
        snapshots.Add(sut.ItemState.CurrentValue);

        // Assert
        MissionItemProgressState?[] expected =
        [
            new(0, 5, MissionExecutionStatus.Active, new(start, MavCmd.MavCmdNavTakeoff)),
            new(1, 5, MissionExecutionStatus.Active, new(start, MavCmd.MavCmdNavTakeoff)),
            new(1, 5, MissionExecutionStatus.Active, new((ushort)(start + 1), MavCmd.MavCmdDoChangeSpeed)),
            new(2, 5, MissionExecutionStatus.Active, new((ushort)(start + 2), MavCmd.MavCmdConditionDelay)),
            new(4, 5, MissionExecutionStatus.Active, new((ushort)(start + 4), MavCmd.MavCmdNavReturnToLaunch)),
            new(5, 5, MissionExecutionStatus.Complete, null),
        ];
        Assert.Equal(expected, snapshots);
    }

    [Fact]
    public void ItemState_ZeroDistanceMission_RemainsAvailableWhileRouteStateIsNull()
    {
        // Arrange
        var sut = Client;
        AddLeadingNonExecutableItemIfNeeded();
        AddItem(FirstExecutableSeq, MavCmd.MavCmdNavTakeoff, Wp1);
        AddItem(SecondExecutableSeq, MavCmd.MavCmdNavLand, Wp1);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;
        Position.Value = Wp1;

        // Act
        SetMissionCurrent(FirstExecutableSeq);

        // Assert
        Assert.Null(sut.State.CurrentValue);
        Assert.Equal(
            new MissionItemProgressState(
                0,
                2,
                MissionExecutionStatus.Active,
                new MissionCurrentItem(FirstExecutableSeq, MavCmd.MavCmdNavTakeoff)
            ),
            sut.ItemState.CurrentValue
        );
    }

    [Theory]
    [InlineData(MavCmd.MavCmdDoJump)]
    [InlineData(MavCmd.MavCmdDoJumpTag)]
    public void ItemState_MissionWithJumpCommand_RemainsAvailableAndRewindsOnBackwardJump(
        MavCmd jumpCommand
    )
    {
        // Arrange
        var sut = Client;
        var start = FirstExecutableSeq;
        AddLeadingNonExecutableItemIfNeeded();
        AddWaypoint(start, Wp1);
        AddWaypoint((ushort)(start + 1), Wp2);
        AddItem((ushort)(start + 2), jumpCommand, new GeoPoint(0, 0, 0));
        AddWaypoint((ushort)(start + 3), Wp3);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;
        Position.Value = Wp1;
        var snapshots = new List<MissionItemProgressState?>();

        // Act
        SetMissionCurrent((ushort)(start + 1));
        EmitReached((ushort)(start + 1));
        SetMissionCurrent((ushort)(start + 2));
        snapshots.Add(sut.ItemState.CurrentValue);

        SetMissionCurrent(start);
        EmitReached((ushort)(start + 1));
        snapshots.Add(sut.ItemState.CurrentValue);

        SetMissionCurrent((ushort)(start + 1));
        snapshots.Add(sut.ItemState.CurrentValue);

        // Assert
        Assert.Null(sut.State.CurrentValue);
        MissionItemProgressState?[] expected =
        [
            new(2, 4, MissionExecutionStatus.Active, new((ushort)(start + 2), jumpCommand)),
            new(0, 4, MissionExecutionStatus.Active, new(start, MavCmd.MavCmdNavWaypoint)),
            new(1, 4, MissionExecutionStatus.Active, new((ushort)(start + 1), MavCmd.MavCmdNavWaypoint)),
        ];
        Assert.Equal(expected, snapshots);
    }

    [Theory]
    [InlineData(MissionState.MissionStateActive, MissionExecutionStatus.Active)]
    [InlineData(MissionState.MissionStatePaused, MissionExecutionStatus.Paused)]
    public void ItemState_LastItemReachedWithExplicitAutopilotState_PreservesAutopilotStatus(
        MissionState mavlinkState,
        MissionExecutionStatus expectedStatus
    )
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        SetMissionCurrent(SecondExecutableSeq, mavlinkState);

        // Act
        EmitReached(SecondExecutableSeq);

        // Assert
        Assert.Equal(
            new MissionItemProgressState(
                2,
                2,
                expectedStatus,
                new MissionCurrentItem(SecondExecutableSeq, MavCmd.MavCmdNavWaypoint)
            ),
            sut.ItemState.CurrentValue
        );
    }

    [Theory]
    [InlineData((ushort)0)]
    [InlineData((ushort)1)]
    public void ItemState_LastItemReachedWithoutCompleteState_ReportsCompleteWithNullCurrentItem(
        ushort seqOffsetFromLast
    )
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        SetMissionCurrent(SecondExecutableSeq, MissionState.MissionStateUnknown);

        // Act
        EmitReached(SecondExecutableSeq);
        SetMissionCurrent(
            (ushort)(SecondExecutableSeq + seqOffsetFromLast),
            MissionState.MissionStateUnknown
        );

        // Assert
        Assert.Equal(
            new MissionItemProgressState(2, 2, MissionExecutionStatus.Complete, null),
            sut.ItemState.CurrentValue
        );
    }

    [Fact]
    public void ItemState_PositionAndVelocityChanges_DoNotEmitDuplicateNotifications()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        var itemEmissions = 0;
        var routeEmissions = 0;
        using var itemSub = sut.ItemState.Skip(1).Subscribe(_ => itemEmissions++);
        using var routeSub = sut.State.Skip(1).Subscribe(_ => routeEmissions++);

        // Act
        Position.Value = Wp1;
        Position.Value = Wp2;
        GroundVelocity.Value = 15.0;
        GroundVelocity.Value = double.NaN;

        // Assert
        Assert.Equal(0, itemEmissions);
        Assert.True(routeEmissions > 0);
    }

    [Theory]
    [InlineData(true, MissionState.MissionStateNotStarted, (ushort)0)]
    [InlineData(false, MissionState.MissionStateActive, (ushort)0)]
    [InlineData(true, MissionState.MissionStateActive, (ushort)10)]
    public void ItemState_ReachedWhileUnavailable_IsIgnoredOnSubsequentStart(
        bool isArmedBeforeStart,
        MissionState stateBeforeStart,
        ushort totalBeforeStart
    )
    {
        // Arrange
        var sut = Client;
        AddLeadingNonExecutableItemIfNeeded();
        AddWaypoint(FirstExecutableSeq, Wp1);
        IsSynced.Value = true;
        IsArmed.Value = isArmedBeforeStart;
        Mode.Value = MissionMode;
        SetMissionCurrent(FirstExecutableSeq, stateBeforeStart, total: totalBeforeStart);

        // Act
        EmitReached(FirstExecutableSeq);
        IsArmed.Value = true;
        SetMissionCurrent(FirstExecutableSeq);

        // Assert
        Assert.Equal(
            new MissionItemProgressState(
                0,
                1,
                MissionExecutionStatus.Active,
                new MissionCurrentItem(FirstExecutableSeq, MavCmd.MavCmdNavWaypoint)
            ),
            sut.ItemState.CurrentValue
        );
    }

    [Fact]
    public void StateAndItemState_NextReachedArrivesBeforeNextCurrent_RetainsCompletion()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        Position.Value = Wp1;
        SetMissionCurrent(FirstExecutableSeq);
        var snapshots = new List<MissionItemProgressState?>();

        // Act
        EmitReached(FirstExecutableSeq);
        snapshots.Add(sut.ItemState.CurrentValue);
        EmitReached(SecondExecutableSeq);
        snapshots.Add(sut.ItemState.CurrentValue);
        SetMissionCurrent(SecondExecutableSeq);
        Position.Value = Home;
        var routeAtSecond = sut.State.CurrentValue;
        snapshots.Add(sut.ItemState.CurrentValue);

        // Assert
        MissionItemProgressState?[] expected =
        [
            new(1, 2, MissionExecutionStatus.Active, new(FirstExecutableSeq, MavCmd.MavCmdNavWaypoint)),
            new(1, 2, MissionExecutionStatus.Active, new(FirstExecutableSeq, MavCmd.MavCmdNavWaypoint)),
            new(2, 2, MissionExecutionStatus.Active, new(SecondExecutableSeq, MavCmd.MavCmdNavWaypoint)),
        ];
        Assert.NotNull(routeAtSecond);
        Assert.Equal(1.0, routeAtSecond.Progress, 6);
        Assert.Equal(expected, snapshots);
    }

    [Fact]
    public void StateAndItemState_ReplacedCompletedMissionWithSameLength_IsNullUntilFreshMissionCurrent()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        SetMissionCurrent(SecondExecutableSeq, MissionState.MissionStateComplete);

        // Act
        IsSynced.Value = false;
        ClearMissionItems();
        AddLeadingNonExecutableItemIfNeeded();
        AddWaypoint(FirstExecutableSeq, Wp1);
        AddWaypoint(SecondExecutableSeq, Wp3);
        SetMissionCurrent(SecondExecutableSeq, MissionState.MissionStateComplete);
        IsSynced.Value = true;
        Position.Value = Midpoint(Wp1, Wp3);
        var routeBeforeFreshCurrent = sut.State.CurrentValue;
        var itemsBeforeFreshCurrent = sut.ItemState.CurrentValue;
        SetMissionCurrent(SecondExecutableSeq);

        // Assert
        Assert.Null(routeBeforeFreshCurrent);
        Assert.Null(itemsBeforeFreshCurrent);
        var state = sut.State.CurrentValue;
        Assert.NotNull(state);
        Assert.Equal(HorizontalDistanceKm(Wp1, Wp3), state.MissionDistance, 5);
        Assert.InRange(state.Progress, 0.45, 0.55);
        Assert.Equal(
            new MissionItemProgressState(
                1,
                2,
                MissionExecutionStatus.Active,
                new MissionCurrentItem(SecondExecutableSeq, MavCmd.MavCmdNavWaypoint)
            ),
            sut.ItemState.CurrentValue
        );
    }

    [Fact]
    public void StateAndItemState_SkippedReachedAfterFirstItem_DoesNotCountUnreachedMiddleItem()
    {
        // Arrange
        var sut = Client;
        AddLeadingNonExecutableItemIfNeeded();
        AddWaypoint(FirstExecutableSeq, Wp1);
        AddWaypoint(SecondExecutableSeq, Wp2);
        AddItem(ThirdExecutableSeq, MavCmd.MavCmdNavReturnToLaunch, new GeoPoint(0, 0, 0));
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;
        Position.Value = Midpoint(Wp1, Wp2);

        // Act
        SetMissionCurrent(FirstExecutableSeq);
        EmitReached(FirstExecutableSeq);
        EmitReached(ThirdExecutableSeq);
        SetMissionCurrent(SecondExecutableSeq);
        Position.OnNext(Midpoint(Wp1, Wp2));

        // Assert
        var state = sut.State.CurrentValue;
        Assert.NotNull(state);
        Assert.InRange(state.Progress, 0.45, 0.55);
        Assert.Equal(
            new MissionItemProgressState(
                1,
                3,
                MissionExecutionStatus.Active,
                new MissionCurrentItem(SecondExecutableSeq, MavCmd.MavCmdNavWaypoint)
            ),
            sut.ItemState.CurrentValue
        );
    }

    [Fact]
    public void StateAndItemState_EditedMissionItemAfterResync_UsesUpdatedSnapshot()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        EmitReached(SecondExecutableSeq);

        // Act
        IsSynced.Value = false;
        MissionItems[^1].Location.Value = Wp3;
        MissionItems[^1].Command.Value = MavCmd.MavCmdNavSplineWaypoint;
        IsSynced.Value = true;
        Position.Value = Midpoint(Wp1, Wp3);
        SetMissionCurrent(SecondExecutableSeq);

        // Assert
        var state = sut.State.CurrentValue;
        Assert.NotNull(state);
        Assert.Equal(HorizontalDistanceKm(Wp1, Wp3), state.MissionDistance, 5);
        Assert.InRange(state.Progress, 0.45, 0.55);
        Assert.Equal(
            new MissionItemProgressState(
                1,
                2,
                MissionExecutionStatus.Active,
                new MissionCurrentItem(SecondExecutableSeq, MavCmd.MavCmdNavSplineWaypoint)
            ),
            sut.ItemState.CurrentValue
        );
    }

    [Fact]
    public void ItemState_ReentrantStateSubscriberLeavesMissionMode_RemainsNullWithState()
    {
        // Arrange
        var sut = Client;
        AddLeadingNonExecutableItemIfNeeded();
        AddWaypoint(FirstExecutableSeq, Wp1);
        AddWaypoint(SecondExecutableSeq, Wp2);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Position.Value = Midpoint(Wp1, Wp2);
        SetMissionCurrent(SecondExecutableSeq);
        using var sub = sut.State.Skip(1).Subscribe(state =>
        {
            if (state is not null)
            {
                Mode.Value = NonMissionMode;
            }
        });

        // Act
        Mode.Value = MissionMode;

        // Assert
        Assert.Null(sut.State.CurrentValue);
        Assert.Null(sut.ItemState.CurrentValue);
    }

    [Fact]
    public async Task CustomRouteCalculator_BuildsOncePerSyncAndControlsRouteState()
    {
        // Arrange
        SetupActiveTwoWaypointMission();
        var secondItem = MissionItems[^1];
        secondItem.Frame.Value = MavFrame.MavFrameGlobalRelativeAltInt;
        secondItem.Param1.Value = 1.5f;
        secondItem.Param2.Value = 2.5f;
        secondItem.Param3.Value = 3.5f;
        secondItem.Param4.Value = 4.5f;
        var calculator = new StubRouteCalculator(
            items => new MissionRoute(items, 2000.0),
            _ => new MissionRouteProgress(500.0, 1500.0, 0.0)
        );
        await using var sut = CreateProgressClient(
            MissionMock.Object,
            MissionStatusMock.Object,
            PositionMock.Object,
            GnssMock.Object,
            ModeMock.Object,
            calculator
        );

        // Act
        await sut.Init(Xunit.TestContext.Current.CancellationToken);
        var initialState = sut.State.CurrentValue;

        Position.Value = Wp2;
        GroundVelocity.Value = 20.0;
        var updatedVelocityState = sut.State.CurrentValue;

        calculator.Result = new MissionRouteProgress(2500.0, 0.0, 2000.0);
        Position.Value = Wp1;
        var clampedState = sut.State.CurrentValue;

        // Assert
        Assert.Equal(1, calculator.BuildCalls);
        Assert.Equal(
            [FirstExecutableSeq, SecondExecutableSeq],
            [.. calculator.LastBuiltItems.Select(x => x.Index)]
        );
        var builtSecond = calculator.LastBuiltItems[^1];
        Assert.Equal(MavFrame.MavFrameGlobalRelativeAltInt, builtSecond.Frame);
        Assert.Equal(1.5f, builtSecond.Param1);
        Assert.Equal(2.5f, builtSecond.Param2);
        Assert.Equal(3.5f, builtSecond.Param3);
        Assert.Equal(4.5f, builtSecond.Param4);

        var initial = initialState;
        Assert.NotNull(initial);
        Assert.Equal(2.0, initial.MissionDistance, 6);
        Assert.Equal(0.5, initial.PassedDistance, 6);
        Assert.Equal(1.5, initial.RemainingDistance, 6);
        Assert.Equal(0.25, initial.Progress, 6);
        Assert.Equal(150.0, initial.RemainingTime, 6);

        var faster = updatedVelocityState;
        Assert.NotNull(faster);
        Assert.Equal(75.0, faster.RemainingTime, 6);

        var clamped = clampedState;
        Assert.NotNull(clamped);
        Assert.Equal(2.0, clamped.PassedDistance, 6);
        Assert.Equal(1.0, clamped.Progress, 6);
        Assert.Equal(0.0, clamped.RemainingDistance, 6);
        Assert.Equal(0.0, clamped.RemainingTime, 6);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CustomRouteCalculator_ReturnsNull_StateIsNullWhileItemStateRemainsAvailable(
        bool buildReturnsNull
    )
    {
        // Arrange
        SetupActiveTwoWaypointMission();
        var calculator = new StubRouteCalculator(
            items => buildReturnsNull ? null : new MissionRoute(items, 1000.0),
            _ => null
        );
        await using var sut = CreateProgressClient(
            MissionMock.Object,
            MissionStatusMock.Object,
            PositionMock.Object,
            GnssMock.Object,
            ModeMock.Object,
            calculator
        );

        // Act
        await sut.Init(Xunit.TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(sut.State.CurrentValue);
        Assert.Equal(
            new MissionItemProgressState(
                1,
                2,
                MissionExecutionStatus.Active,
                new MissionCurrentItem(SecondExecutableSeq, MavCmd.MavCmdNavWaypoint)
            ),
            sut.ItemState.CurrentValue
        );
    }

    protected abstract MissionProgressClient CreateProgressClient(
        IMissionClientEx missionClient,
        IMissionStatusClient missionStatusClient,
        IPositionClientEx positionClient,
        IGnssClientEx gnssClient,
        IModeClient modeClient,
        IMissionRouteProgressCalculator routeCalculator
    );

    protected override MissionProgressClient CreateClient(
        MavlinkClientIdentity identity,
        CoreServices core
    )
    {
        Mode.Value = NonMissionMode;

        MissionStatusMock.SetupGet(x => x.RawMissionCurrent).Returns(RawMissionCurrent);
        MissionStatusMock.SetupGet(x => x.OnMissionReached).Returns(MissionReachedStream);

        MissionMock.SetupGet(x => x.Identity).Returns(identity);
        MissionMock.SetupGet(x => x.Core).Returns(core);
        MissionMock.SetupGet(x => x.MissionItems).Returns(MissionItems);
        MissionMock.SetupGet(x => x.IsSynced).Returns(IsSynced);

        PositionMock.SetupGet(x => x.Current).Returns(Position);
        PositionMock.SetupGet(x => x.IsArmed).Returns(IsArmed);

        GnssMainMock.SetupGet(x => x.GroundVelocity).Returns(GroundVelocity);
        GnssMock.SetupGet(x => x.Main).Returns(GnssMainMock.Object);

        ModeMock.SetupGet(x => x.CurrentMode).Returns(Mode);

        return CreateProgressClient(
            MissionMock.Object,
            MissionStatusMock.Object,
            PositionMock.Object,
            GnssMock.Object,
            ModeMock.Object,
            HorizontalMissionRouteProgressCalculator.Instance
        );
    }

    protected void SetupActiveTwoWaypointMission()
    {
        AddLeadingNonExecutableItemIfNeeded();
        AddWaypoint(FirstExecutableSeq, Wp1);
        AddWaypoint(SecondExecutableSeq, Wp2);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;
        SetMissionCurrent(SecondExecutableSeq);
        Position.Value = Midpoint(Wp1, Wp2);
        GroundVelocity.Value = 10.0;
    }

    protected void AddLeadingNonExecutableItemIfNeeded()
    {
        if (NonExecutableLeadingItems > 0)
        {
            AddWaypoint(0, Home);
        }
    }

    protected void SetMissionCurrent(
        ushort seq,
        MissionState state = MissionState.MissionStateActive,
        byte missionMode = 1,
        ushort total = 0
    )
    {
        RawMissionCurrent.Value = new MissionCurrentPayload
        {
            Seq = seq,
            Total = total,
            MissionState = state,
            MissionMode = missionMode,
        };
    }

    protected void EmitReached(ushort seq) => MissionReachedStream.OnNext(seq);

    protected void AddWaypoint(ushort seq, GeoPoint location) =>
        AddItem(seq, MavCmd.MavCmdNavWaypoint, location);

    protected void AddItem(
        ushort seq,
        MavCmd command,
        GeoPoint location,
        MavFrame frame = MavFrame.MavFrameGlobalInt
    )
    {
        MissionItems.Add(
            new MissionItem(
                new MissionItemIntPayload
                {
                    Seq = seq,
                    Command = command,
                    Frame = frame,
                    MissionType = MavMissionType.MavMissionTypeMission,
                    X = MavlinkTypesHelper.LatLonDegDoubleToFromInt32E7To(location.Latitude),
                    Y = MavlinkTypesHelper.LatLonDegDoubleToFromInt32E7To(location.Longitude),
                    Z = (float)location.Altitude,
                }
            )
        );
    }

    protected void ClearMissionItems()
    {
        foreach (var item in MissionItems)
        {
            item.Dispose();
        }

        MissionItems.Clear();
    }

    protected static double HorizontalDistance(GeoPoint a, GeoPoint b) =>
        GeoMath.Distance(a.Latitude, a.Longitude, b.Latitude, b.Longitude);

    protected static double HorizontalDistanceKm(GeoPoint a, GeoPoint b) =>
        HorizontalDistance(a, b) / 1000.0;

    protected static GeoPoint Midpoint(GeoPoint a, GeoPoint b) =>
        new(
            (a.Latitude + b.Latitude) / 2.0,
            (a.Longitude + b.Longitude) / 2.0,
            (a.Altitude + b.Altitude) / 2.0
        );

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            base.Dispose(true);
            ClearMissionItems();
            IsSynced.Dispose();
            RawMissionCurrent.Dispose();
            MissionReachedStream.Dispose();
            Position.Dispose();
            IsArmed.Dispose();
            GroundVelocity.Dispose();
            Mode.Dispose();
            return;
        }

        base.Dispose(false);
    }

    private sealed class StubRouteCalculator(
        Func<ImmutableArray<MissionRouteItem>, MissionRoute?> buildRoute,
        Func<MissionRouteProgressInput, MissionRouteProgress?> calculate
    ) : IMissionRouteProgressCalculator
    {
        public int BuildCalls { get; private set; }
        public ImmutableArray<MissionRouteItem> LastBuiltItems { get; private set; }
        public MissionRouteProgress? Result { get; set; }

        public MissionRoute? BuildRoute(ImmutableArray<MissionRouteItem> executableItems)
        {
            BuildCalls++;
            LastBuiltItems = executableItems;
            return buildRoute(executableItems);
        }

        public MissionRouteProgress? Calculate(MissionRouteProgressInput input) =>
            Result ?? calculate(input);
    }
}
