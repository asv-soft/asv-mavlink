using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Asv.Common;
using Asv.Mavlink.Common;
using Moq;
using ObservableCollections;
using R3;
using Xunit;

namespace Asv.Mavlink.Test;

public abstract class MissionProgressClientTestBase(ITestOutputHelper log)
    : ClientTestBase<MissionProgressClient>(log)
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
    protected abstract ushort MatchingTotalForTwoItems { get; }
    protected abstract ushort OtherAutopilotTotalForTwoItems { get; }

    protected abstract MissionProgressClient CreateProgressClient(
        IMissionClientEx missionClient,
        IMissionStatusClient missionStatusClient,
        IPositionClientEx positionClient,
        IGnssClientEx gnssClient,
        IModeClient modeClient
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
            ModeMock.Object
        );
    }

    [Fact]
    public void Constructor_NullArguments_Throws()
    {
        // Arrange
        _ = Client;

        // Act
        var exceptions = new[]
        {
            Record.Exception(() =>
                CreateProgressClient(
                    null!,
                    MissionStatusMock.Object,
                    PositionMock.Object,
                    GnssMock.Object,
                    ModeMock.Object
                )
            ),
            Record.Exception(() =>
                CreateProgressClient(
                    MissionMock.Object,
                    null!,
                    PositionMock.Object,
                    GnssMock.Object,
                    ModeMock.Object
                )
            ),
            Record.Exception(() =>
                CreateProgressClient(
                    MissionMock.Object,
                    MissionStatusMock.Object,
                    null!,
                    GnssMock.Object,
                    ModeMock.Object
                )
            ),
            Record.Exception(() =>
                CreateProgressClient(
                    MissionMock.Object,
                    MissionStatusMock.Object,
                    PositionMock.Object,
                    null!,
                    ModeMock.Object
                )
            ),
            Record.Exception(() =>
                CreateProgressClient(
                    MissionMock.Object,
                    MissionStatusMock.Object,
                    PositionMock.Object,
                    GnssMock.Object,
                    null!
                )
            ),
        };

        // Assert
        Assert.All(exceptions, ex => Assert.IsType<ArgumentNullException>(ex));
    }

    [Fact]
    public void Constructor_AlreadyActiveInputs_ComputesInitialState()
    {
        // Arrange
        _ = Client;
        AddWaypoint(0, Wp1);
        AddWaypoint(1, Wp2);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;
        SetMissionCurrent(1);
        Position.Value = Midpoint(Wp1, Wp2);
        GroundVelocity.Value = 10.0;

        // Act
        using var freshClient = CreateProgressClient(
            MissionMock.Object,
            MissionStatusMock.Object,
            PositionMock.Object,
            GnssMock.Object,
            ModeMock.Object
        );

        // Assert
        var state = Assert.NotNull(freshClient.State.CurrentValue);
        Assert.InRange(state.Progress, 0.45, 0.55);
    }

    [Fact]
    public void State_NoMissionCurrentPacketReceived_IsNull()
    {
        // Arrange
        var sut = Client;
        AddWaypoint(0, Wp1);
        AddWaypoint(1, Wp2);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Position.Value = Midpoint(Wp1, Wp2);

        // Act
        Mode.Value = MissionMode;

        // Assert
        Assert.Null(sut.State.CurrentValue);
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
    }

    [Fact]
    public void State_OutOfRangeCurrentIndex_IsNull()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        SetMissionCurrent(99);

        // Assert
        Assert.Null(sut.State.CurrentValue);
    }

    [Theory]
    [InlineData(double.NaN, 37.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(214.7483647, 37.0)]
    [InlineData(55.0, -181.0)]
    public void State_InvalidVehiclePosition_IsNull(double lat, double lon)
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        Position.Value = new GeoPoint(lat, lon, 100);

        // Assert
        Assert.Null(sut.State.CurrentValue);
    }

    [Fact]
    public void State_FewerThanTwoNavigableWaypoints_IsNull()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        ClearMissionItems();
        AddWaypoint(0, Wp1);
        SetMissionCurrent(0);

        // Assert
        Assert.Null(sut.State.CurrentValue);
    }

    [Theory]
    [InlineData(MavCmd.MavCmdDoJump)]
    [InlineData(MavCmd.MavCmdDoJumpTag)]
    public void State_MissionWithJumpCommand_IsNull(MavCmd jumpCommand)
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        AddItem(2, jumpCommand, new GeoPoint(0, 0, 0));

        // Assert
        Assert.Null(sut.State.CurrentValue);
    }

    [Theory]
    [InlineData((ushort)10)]
    [InlineData(ushort.MaxValue)]
    public void State_MismatchedMissionTotal_IsNull(ushort total)
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        SetMissionCurrent(1, total: total);

        // Assert
        Assert.Null(sut.State.CurrentValue);
    }

    [Fact]
    public void State_OtherAutopilotMissionTotal_IsNull()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        SetMissionCurrent(1, total: OtherAutopilotTotalForTwoItems);

        // Assert
        Assert.Null(sut.State.CurrentValue);
    }

    [Fact]
    public void State_LegacyZeroMissionTotal_CalculatesProgress()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        SetMissionCurrent(1, total: 0);

        // Assert
        var state = Assert.NotNull(sut.State.CurrentValue);
        Assert.InRange(state.Progress, 0.45, 0.55);
    }

    [Fact]
    public void State_MatchingAutopilotMissionTotal_CalculatesProgress()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        SetMissionCurrent(1, total: MatchingTotalForTwoItems);

        // Assert
        var state = Assert.NotNull(sut.State.CurrentValue);
        Assert.InRange(state.Progress, 0.45, 0.55);
    }

    [Theory]
    [InlineData(MissionState.MissionStateNoMission)]
    [InlineData(MissionState.MissionStateNotStarted)]
    public void State_InactiveMissionState_IsNull(MissionState missionState)
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        SetMissionCurrent(1, missionState);

        // Assert
        Assert.Null(sut.State.CurrentValue);
    }

    [Fact]
    public void State_SuspendedMissionMode_IsNull()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        SetMissionCurrent(1, missionMode: 2);

        // Assert
        Assert.Null(sut.State.CurrentValue);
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
        SetMissionCurrent(1, missionState);

        // Act
        IsArmed.Value = false;

        // Assert
        Assert.Null(sut.State.CurrentValue);
    }

    [Theory]
    [InlineData(MissionState.MissionStateUnknown)]
    [InlineData(MissionState.MissionStateActive)]
    [InlineData(MissionState.MissionStatePaused)]
    public void State_ArmedWithActiveOrLegacyMissionState_CalculatesProgress(
        MissionState missionState
    )
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        SetMissionCurrent(1, missionState);

        // Assert
        var state = Assert.NotNull(sut.State.CurrentValue);
        Assert.InRange(state.Progress, 0.45, 0.55);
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
        SetMissionCurrent(1, MissionState.MissionStateComplete);

        // Assert
        var state = Assert.NotNull(sut.State.CurrentValue);
        Assert.Equal(expectedDistanceKm, state.MissionDistance, 5);
        Assert.Equal(expectedDistanceKm, state.PassedDistance, 5);
        Assert.Equal(1.0, state.Progress, 6);
        Assert.Equal(0.0, state.RemainingDistance, 6);
        Assert.Equal(0.0, state.RemainingTime, 6);
    }

    [Fact]
    public void State_FirstWaypointActive_PassedDistanceIsZeroAndRemainingIncludesApproach()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        var missionDistanceKm = HorizontalDistanceKm(Wp1, Wp2);
        var approachDistanceKm = HorizontalDistanceKm(Home, Wp1);

        // Act
        SetMissionCurrent(0);
        Position.Value = Home;

        // Assert
        var state = Assert.NotNull(sut.State.CurrentValue);
        Assert.Equal(0.0, state.PassedDistance, 6);
        Assert.Equal(0.0, state.Progress, 6);
        Assert.Equal(missionDistanceKm, state.MissionDistance, 5);
        Assert.Equal(approachDistanceKm + missionDistanceKm, state.RemainingDistance, 5);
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
        EmitReached(1);
        var stateOnReach = sut.State.CurrentValue;
        Position.Value = Home;
        var stateAfterDrift = sut.State.CurrentValue;

        // Assert
        var reached = Assert.NotNull(stateOnReach);
        Assert.Equal(1.0, reached.Progress, 6);
        Assert.Equal(expectedDistanceKm, reached.PassedDistance, 5);
        Assert.Equal(0.0, reached.RemainingDistance, 6);
        Assert.Equal(0.0, reached.RemainingTime, 6);

        var drifted = Assert.NotNull(stateAfterDrift);
        Assert.Equal(1.0, drifted.Progress, 6);
        Assert.Equal(expectedDistanceKm, drifted.PassedDistance, 5);
        Assert.Equal(0.0, drifted.RemainingDistance, 6);
        Assert.Equal(0.0, drifted.RemainingTime, 6);
    }

    [Fact]
    public void State_ShorterMissionAfterPreviousCompletion_DoesNotUseStaleReached()
    {
        // Arrange
        var sut = Client;
        AddWaypoint(0, Wp1);
        AddWaypoint(1, Wp2);
        AddWaypoint(2, Wp3);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;
        SetMissionCurrent(2);
        EmitReached(2);

        // Act
        IsSynced.Value = false;
        ClearMissionItems();
        AddWaypoint(0, Wp1);
        AddWaypoint(1, Wp2);
        IsSynced.Value = true;
        SetMissionCurrent(1);
        Position.Value = Midpoint(Wp1, Wp2);

        // Assert
        var state = Assert.NotNull(sut.State.CurrentValue);
        Assert.InRange(state.Progress, 0.45, 0.55);
        Assert.True(state.RemainingDistance > 0.0);
    }

    [Fact]
    public void State_MissionRestartAfterLeavingMode_ResetsReachedAndCompletesOnSecondReach()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        EmitReached(1);

        // Act
        Mode.Value = NonMissionMode;
        Mode.Value = MissionMode;
        SetMissionCurrent(1);
        Position.Value = Midpoint(Wp1, Wp2);
        var midSecondRun = sut.State.CurrentValue;

        EmitReached(1);
        var doneSecondRun = sut.State.CurrentValue;

        // Assert
        var mid = Assert.NotNull(midSecondRun);
        Assert.InRange(mid.Progress, 0.45, 0.55);

        var done = Assert.NotNull(doneSecondRun);
        Assert.Equal(1.0, done.Progress, 6);
        Assert.Equal(0.0, done.RemainingDistance, 6);
    }

    [Fact]
    public void State_MultiLegMissionProgression_CalculatesDistancesProgressAndEta()
    {
        // Arrange
        var sut = Client;
        AddWaypoint(0, Wp1);
        AddWaypoint(1, Wp2);
        AddWaypoint(2, Wp3);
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
        SetMissionCurrent(1);
        Position.Value = midLeg1;
        snapshots.Add(sut.State.CurrentValue);

        EmitReached(1);
        SetMissionCurrent(2);
        Position.Value = midLeg2;
        snapshots.Add(sut.State.CurrentValue);

        EmitReached(2);
        SetMissionCurrent(3);
        snapshots.Add(sut.State.CurrentValue);

        // Assert
        var toWp2 = HorizontalDistance(midLeg1, Wp2);
        var expectedRemaining1 = toWp2 + leg2;
        var expectedPassed1 = leg1 - toWp2;
        var state1 = Assert.NotNull(snapshots[0]);
        Assert.Equal(totalPath / 1000.0, state1.MissionDistance, 5);
        Assert.Equal(expectedRemaining1 / 1000.0, state1.RemainingDistance, 5);
        Assert.Equal(expectedPassed1 / 1000.0, state1.PassedDistance, 5);
        Assert.Equal(expectedPassed1 / totalPath, state1.Progress, 3);
        Assert.Equal(expectedRemaining1 / 10.0, state1.RemainingTime, 2);

        var toWp3 = HorizontalDistance(midLeg2, Wp3);
        var expectedPassed2 = leg1 + (leg2 - toWp3);
        var state2 = Assert.NotNull(snapshots[1]);
        Assert.Equal(toWp3 / 1000.0, state2.RemainingDistance, 5);
        Assert.Equal(expectedPassed2 / 1000.0, state2.PassedDistance, 5);
        Assert.Equal(expectedPassed2 / totalPath, state2.Progress, 3);
        Assert.Equal(toWp3 / 10.0, state2.RemainingTime, 2);

        var done = Assert.NotNull(snapshots[2]);
        Assert.Equal(1.0, done.Progress, 6);
        Assert.Equal(0.0, done.RemainingDistance, 6);
        Assert.Equal(0.0, done.RemainingTime, 6);
    }

    [Fact]
    public void State_MixedAltitudeFrames_UsesHorizontal2DDistance()
    {
        // Arrange
        var sut = Client;
        var homeMsl = new GeoPoint(Home.Latitude, Home.Longitude, 191.4);
        var wp1Agl = new GeoPoint(Wp1.Latitude, Wp1.Longitude, 20.0);
        AddWaypoint(0, homeMsl);
        AddWaypoint(1, wp1Agl);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;

        // Act
        SetMissionCurrent(1);
        Position.Value = new GeoPoint(Home.Latitude, Home.Longitude, 211.4);

        // Assert
        var expectedHorizontalKm = HorizontalDistanceKm(homeMsl, wp1Agl);
        var state = Assert.NotNull(sut.State.CurrentValue);
        Assert.Equal(expectedHorizontalKm, state.MissionDistance, 5);
        Assert.Equal(expectedHorizontalKm, state.RemainingDistance, 5);
        Assert.Equal(0.0, state.PassedDistance, 5);
        Assert.Equal(0.0, state.Progress, 4);
    }

    [Fact]
    public void State_NonNavAndZeroCoordCommands_AreIgnoredAndTrailingRtlCompletes()
    {
        // Arrange
        var sut = Client;
        AddItem(0, MavCmd.MavCmdNavTakeoff, new GeoPoint(0, 0, 20));
        AddWaypoint(1, Wp1);
        AddItem(2, MavCmd.MavCmdDoChangeSpeed, new GeoPoint(0, 0, 0));
        AddItem(3, MavCmd.MavCmdNavLoiterTime, new GeoPoint(0, 0, 20));
        AddWaypoint(4, Wp2);
        AddItem(5, MavCmd.MavCmdNavReturnToLaunch, new GeoPoint(0, 0, 0));
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;
        Position.Value = Midpoint(Wp1, Wp2);

        // Act
        SetMissionCurrent(2);
        var midSnapshot = sut.State.CurrentValue;

        EmitReached(4);
        SetMissionCurrent(5);
        var rtlSnapshot = sut.State.CurrentValue;

        // Assert
        var expectedDistanceKm = HorizontalDistanceKm(Wp1, Wp2);
        var midState = Assert.NotNull(midSnapshot);
        Assert.Equal(expectedDistanceKm, midState.MissionDistance, 5);
        Assert.InRange(midState.Progress, 0.45, 0.55);

        var doneState = Assert.NotNull(rtlSnapshot);
        Assert.Equal(1.0, doneState.Progress, 6);
        Assert.Equal(0.0, doneState.RemainingDistance, 6);
        Assert.Equal(0.0, doneState.RemainingTime, 6);
    }

    [Fact]
    public void State_OffTrackFartherThanLegLength_ClampsPassedDistance()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();

        // Act
        Position.Value = Home;

        // Assert
        var state = Assert.NotNull(sut.State.CurrentValue);
        Assert.Equal(0.0, state.PassedDistance, 6);
        Assert.Equal(0.0, state.Progress, 6);
        Assert.Equal(HorizontalDistanceKm(Home, Wp2), state.RemainingDistance, 5);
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
        var state = Assert.NotNull(sut.State.CurrentValue);
        Assert.True(double.IsNaN(state.RemainingTime));
    }

    [Fact]
    public void State_ModeAndMissionTransitions_UpdatesReactively()
    {
        // Arrange
        var sut = Client;
        AddWaypoint(0, Wp1);
        AddWaypoint(1, Wp2);
        IsSynced.Value = true;
        IsArmed.Value = true;
        SetMissionCurrent(1);
        Position.Value = Midpoint(Wp1, Wp2);
        var observed = new List<bool>();
        using var sub = sut.State.Subscribe(state => observed.Add(state.HasValue));

        // Act
        Mode.Value = MissionMode;
        Mode.Value = NonMissionMode;
        Mode.Value = MissionMode;
        ClearMissionItems();

        // Assert
        Assert.Equal([false, true, false, true, false], observed);
    }

    [Fact]
    public void Dispose_SubsequentUpdates_StopPublishingAndDoNotThrow()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        var emissions = 0;
        using var sub = sut.State.Skip(1).Subscribe(_ => emissions++);

        // Act
        sut.Dispose();
        var exception = Record.Exception(() =>
        {
            Position.Value = Wp2;
            SetMissionCurrent(1, MissionState.MissionStateComplete);
            EmitReached(1);
            Mode.Value = NonMissionMode;
            IsSynced.Value = false;
            IsArmed.Value = false;
            ClearMissionItems();
        });

        // Assert
        Assert.Null(exception);
        Assert.Equal(0, emissions);
    }

    [Fact]
    public async Task DisposeAsync_SubsequentUpdates_StopPublishingAndDoNotThrow()
    {
        // Arrange
        var sut = Client;
        SetupActiveTwoWaypointMission();
        var emissions = 0;
        using var sub = sut.State.Skip(1).Subscribe(_ => emissions++);

        // Act
        await sut.DisposeAsync();
        var exception = Record.Exception(() =>
        {
            Position.Value = Wp2;
            SetMissionCurrent(1, MissionState.MissionStateComplete);
            EmitReached(1);
            IsSynced.Value = false;
            IsArmed.Value = false;
        });

        // Assert
        Assert.Null(exception);
        Assert.Equal(0, emissions);
    }

    protected void SetupActiveTwoWaypointMission()
    {
        AddWaypoint(0, Wp1);
        AddWaypoint(1, Wp2);
        IsSynced.Value = true;
        IsArmed.Value = true;
        Mode.Value = MissionMode;
        SetMissionCurrent(1);
        Position.Value = Midpoint(Wp1, Wp2);
        GroundVelocity.Value = 10.0;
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

    protected void AddItem(ushort seq, MavCmd command, GeoPoint location)
    {
        MissionItems.Add(
            new MissionItem(
                new MissionItemIntPayload
                {
                    Seq = seq,
                    Command = command,
                    Frame = MavFrame.MavFrameGlobalInt,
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
}
