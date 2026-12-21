using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Asv.Common;
using Asv.IO;
using Asv.Mavlink.Common;
using Moq;
using R3;
using Xunit;

namespace Asv.Mavlink.Test;

public sealed class MissionProgressComplexTest(ITestOutputHelper log)
    : ComplexTestBase<MissionClientEx, MissionServerEx>(log)
{
    private static readonly GeoPoint Wp1 = new(55.0010, 37.0000, 100);
    private static readonly GeoPoint Wp2 = new(55.0020, 37.0000, 100);
    private static readonly GeoPoint Wp3 = new(55.0030, 37.0000, 100);
    private static readonly ICustomMode TestMissionMode = Mock.Of<ICustomMode>();

    private readonly MissionClientExConfig _missionConfig = new()
    {
        CommandTimeoutMs = 1000,
        AttemptToCallCount = 3,
        DeviceUploadTimeoutMs = 3000,
    };

    private readonly CommandProtocolConfig _commandConfig = new();
    private readonly StatusTextLoggerConfig _statusTextConfig = new()
    {
        MaxQueueSize = 100,
        MaxSendRateHz = 30,
    };

    [Fact]
    public async Task Download_RepeatedDownloadSuccess_RecalculatesProgressForNewMission()
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource();
        Server.AddItems([CreateServerWaypoint(0, Wp1), CreateServerWaypoint(1, Wp2)]);
        using var position = new ReactiveProperty<GeoPoint>(Midpoint(Wp1, Wp2));
        using var isArmed = new ReactiveProperty<bool>(true);
        using var velocity = new ReactiveProperty<double>(10.0);
        using var mode = new ReactiveProperty<ICustomMode>(TestMissionMode);
        await using var sut = CreateProgressClient(position, isArmed, velocity, mode);
        await sut.Init(cancel.Token);

        await Client.Download(cancel.Token);
        await SendMissionCurrentAsync(1, MissionState.MissionStateActive, cancel.Token);
        var initialState = sut.State.CurrentValue;
        var initialItemState = sut.ItemState.CurrentValue;

        Server.ClearItems();
        Server.AddItems(
            [
                CreateServerWaypoint(0, Wp1),
                CreateServerWaypoint(1, Wp2),
                CreateServerWaypoint(2, Wp3),
            ]
        );

        // Act
        await Client.Download(cancel.Token);
        var stateBeforeFreshCurrent = sut.State.CurrentValue;
        var itemStateBeforeFreshCurrent = sut.ItemState.CurrentValue;
        await SendMissionCurrentAsync(1, MissionState.MissionStateActive, cancel.Token);

        // Assert
        var expectedInitialKm = HorizontalDistanceKm(Wp1, Wp2);
        var expectedUpdatedKm = HorizontalDistanceKm(Wp1, Wp2) + HorizontalDistanceKm(Wp2, Wp3);
        var initial = initialState;
        var updated = sut.State.CurrentValue;
        var initialItems = initialItemState;
        var updatedItems = sut.ItemState.CurrentValue;
        Assert.NotNull(initial);
        Assert.NotNull(updated);
        Assert.NotNull(initialItems);
        Assert.NotNull(updatedItems);
        Assert.True(Client.IsSynced.CurrentValue);
        Assert.Null(stateBeforeFreshCurrent);
        Assert.Null(itemStateBeforeFreshCurrent);
        Assert.Equal(expectedInitialKm, initial.MissionDistance, 5);
        Assert.Equal(expectedUpdatedKm, updated.MissionDistance, 5);
        Assert.Equal(2, initialItems.TotalItems);
        Assert.Equal(3, updatedItems.TotalItems);
    }

    [Fact]
    public async Task Download_ReplacedCompletedMissionWithSameLength_IsNullUntilFreshMissionCurrent()
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource();
        Server.AddItems([CreateServerWaypoint(0, Wp1), CreateServerWaypoint(1, Wp2)]);
        using var position = new ReactiveProperty<GeoPoint>(Midpoint(Wp1, Wp2));
        using var isArmed = new ReactiveProperty<bool>(true);
        using var velocity = new ReactiveProperty<double>(10.0);
        using var mode = new ReactiveProperty<ICustomMode>(TestMissionMode);
        await using var sut = CreateProgressClient(position, isArmed, velocity, mode);
        await sut.Init(cancel.Token);

        await Client.Download(cancel.Token);
        await SendMissionCurrentAsync(1, MissionState.MissionStateComplete, cancel.Token);
        var completedState = sut.State.CurrentValue;
        var completedItemState = sut.ItemState.CurrentValue;

        Server.ClearItems();
        Server.AddItems([CreateServerWaypoint(0, Wp1), CreateServerWaypoint(1, Wp3)]);

        // Act
        await Client.Download(cancel.Token);
        var stateAfterDownload = sut.State.CurrentValue;
        var itemStateAfterDownload = sut.ItemState.CurrentValue;
        position.Value = Midpoint(Wp1, Wp3);
        await SendMissionCurrentAsync(1, MissionState.MissionStateActive, cancel.Token);

        // Assert
        Assert.NotNull(completedState);
        Assert.NotNull(completedItemState);
        Assert.Equal(1.0, completedState.Progress, 6);
        Assert.Equal(MissionExecutionStatus.Complete, completedItemState.Status);
        Assert.Null(stateAfterDownload);
        Assert.Null(itemStateAfterDownload);
        var updated = sut.State.CurrentValue;
        Assert.NotNull(updated);
        Assert.Equal(HorizontalDistanceKm(Wp1, Wp3), updated.MissionDistance, 5);
        Assert.InRange(updated.Progress, 0.45, 0.55);
        Assert.Equal(
            new MissionItemProgressState(
                1,
                2,
                MissionExecutionStatus.Active,
                new MissionCurrentItem(1, MavCmd.MavCmdNavWaypoint)
            ),
            sut.ItemState.CurrentValue
        );
    }

    [Fact]
    public async Task ConcurrentPositionUpdatesAndMissionItemEditsInForeach_DoNotDeadlock()
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource(10);
        Server.AddItems([CreateServerWaypoint(0, Wp1), CreateServerWaypoint(1, Wp2)]);
        using var position = new ReactiveProperty<GeoPoint>(Midpoint(Wp1, Wp2));
        using var isArmed = new ReactiveProperty<bool>(true);
        using var velocity = new ReactiveProperty<double>(10.0);
        using var mode = new ReactiveProperty<ICustomMode>(TestMissionMode);
        await using var sut = CreateProgressClient(position, isArmed, velocity, mode);
        await sut.Init(cancel.Token);
        using var stateReader = sut.State.Subscribe(state =>
        {
            _ = state;
            _ = Client.MissionItems.Count;
        });
        using var stopPositionUpdates = CancellationTokenSource.CreateLinkedTokenSource(
            cancel.Token
        );

        // Act
        var sawActiveState = await RunConcurrentPositionAndEditLoopAsync(
            sut,
            position,
            stopPositionUpdates,
            cancel.Token
        );

        // Assert
        Assert.True(sawActiveState);
        Assert.False(Client.IsSynced.CurrentValue);
        Assert.Null(sut.State.CurrentValue);
        Assert.Null(sut.ItemState.CurrentValue);
    }

    [Fact]
    public async Task Download_RepeatedDownloadFails_ResetsIsSyncedAndStateToNull()
    {
        // Arrange
        await using var fixture = await CreateActiveSyncedProgressFixtureAsync();
        Link.SetServerToClientFilter(_ => false);

        // Act
        await AssertMissionOperationTimeoutAsync(ct => Client.Download(ct));

        // Assert
        Assert.False(Client.IsSynced.CurrentValue);
        Assert.Null(fixture.ProgressClient.State.CurrentValue);
        Assert.Null(fixture.ProgressClient.ItemState.CurrentValue);
    }

    [Fact]
    public async Task ClearRemote_Fails_ResetsIsSyncedAndStateToNull()
    {
        // Arrange
        await using var fixture = await CreateActiveSyncedProgressFixtureAsync();
        Link.SetServerToClientFilter(_ => false);

        // Act
        await AssertMissionOperationTimeoutAsync(ct => Client.ClearRemote(ct));

        // Assert
        Assert.False(Client.IsSynced.CurrentValue);
        Assert.Null(fixture.ProgressClient.State.CurrentValue);
        Assert.Null(fixture.ProgressClient.ItemState.CurrentValue);
    }

    [Fact]
    public async Task Upload_Fails_ResetsIsSyncedAndStateToNull()
    {
        // Arrange
        await using var fixture = await CreateActiveSyncedProgressFixtureAsync();
        Link.SetServerToClientFilter(_ => false);

        // Act
        await AssertMissionOperationTimeoutAsync(ct => Client.Upload(ct));

        // Assert
        Assert.False(Client.IsSynced.CurrentValue);
        Assert.Null(fixture.ProgressClient.State.CurrentValue);
        Assert.Null(fixture.ProgressClient.ItemState.CurrentValue);
    }

    [Fact]
    public async Task GroundVelocity_UnknownVelocityInRealGpsPacket_ProducesNaNRemainingTime()
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource();
        Server.AddItems([CreateServerWaypoint(0, Wp1), CreateServerWaypoint(1, Wp2)]);
        await using var gnssClient = new GnssClient(Identity, ClientCore);
        await using var gnssClientEx = new GnssClientEx(gnssClient);
        using var position = new ReactiveProperty<GeoPoint>(Midpoint(Wp1, Wp2));
        using var isArmed = new ReactiveProperty<bool>(true);
        using var mode = new ReactiveProperty<ICustomMode>(TestMissionMode);

        var positionMock = new Mock<IPositionClientEx>();
        positionMock.SetupGet(x => x.Current).Returns(position);
        positionMock.SetupGet(x => x.IsArmed).Returns(isArmed);

        var modeMock = new Mock<IModeClient>();
        modeMock.SetupGet(x => x.CurrentMode).Returns(mode);

        await using var sut = new TestMissionProgressClient(
            Client,
            (IMissionStatusClient)Client.Base,
            positionMock.Object,
            gnssClientEx,
            modeMock.Object,
            TestMissionMode
        );
        await sut.Init(cancel.Token);

        await Client.Download(cancel.Token);
        await SendMissionCurrentAsync(1, MissionState.MissionStateActive, cancel.Token);
        await SendGpsRawIntAsync(gnssClientEx, velCmPerSec: 1000, cancel.Token);
        var speedWithKnownVelocity = gnssClientEx.Main.GroundVelocity.CurrentValue;
        var stateWithKnownSpeed = sut.State.CurrentValue;

        // Act
        await SendGpsRawIntAsync(gnssClientEx, velCmPerSec: ushort.MaxValue, cancel.Token);

        // Assert
        var known = stateWithKnownSpeed;
        Assert.NotNull(known);
        Assert.Equal(10.0, speedWithKnownVelocity, 6);
        Assert.Equal(known.RemainingDistance * 1000.0 / 10.0, known.RemainingTime, 2);
        Assert.True(double.IsNaN(gnssClientEx.Main.GroundVelocity.CurrentValue));
        var unknown = sut.State.CurrentValue;
        Assert.NotNull(unknown);
        Assert.True(double.IsNaN(unknown.RemainingTime));
    }

    [Fact]
    public async Task ArduCopterClientDevice_Initialize_ExposesArduCopterMissionProgressClient()
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource();
        using var responder = CreateVehicleInitResponder(qEnable: 0);
        await using var device = new ArduCopterClientDevice(
            new MavlinkClientDeviceId("ARDU_COPTER", Identity),
            CreateVehicleConfig(),
            [],
            ClientCore
        );

        // Act
        var deviceState = await InitializeDeviceAsync(device, cancel.Token);
        var progressClient = device.GetMicroservice<IMissionProgressClient>();

        // Assert
        Assert.Equal(ClientDeviceState.Complete, deviceState);
        Assert.IsType<ArduCopterMissionProgressClient>(progressClient);
    }

    [Theory]
    [InlineData(0, typeof(ArduPlaneModeClient))]
    [InlineData(1, typeof(ArduQuadPlaneModeClient))]
    public async Task ArduPlaneClientDevice_Initialize_ExposesArduPlaneMissionProgressClientForPlaneAndQuadPlane(
        int qEnable,
        Type expectedModeClientType
    )
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource();
        using var responder = CreateVehicleInitResponder(qEnable);
        await using var device = new ArduPlaneClientDevice(
            new MavlinkClientDeviceId("ARDU_PLANE", Identity),
            CreateVehicleConfig(),
            [],
            ClientCore
        );

        // Act
        var deviceState = await InitializeDeviceAsync(device, cancel.Token);
        var progressClient = device.GetMicroservice<IMissionProgressClient>();
        var modeClient = device.GetMicroservice<IModeClient>();

        // Assert
        Assert.Equal(ClientDeviceState.Complete, deviceState);
        Assert.IsType<ArduPlaneMissionProgressClient>(progressClient);
        Assert.IsType(expectedModeClientType, modeClient);
    }

    [Fact]
    public async Task Px4CopterClientDevice_Initialize_ExposesPx4CopterMissionProgressClient()
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource();
        using var responder = CreateVehicleInitResponder(qEnable: 0);
        await using var device = new Px4CopterClientDevice(
            new MavlinkClientDeviceId("PX4_COPTER", Identity),
            CreateVehicleConfig(),
            [],
            ClientCore
        );

        // Act
        var deviceState = await InitializeDeviceAsync(device, cancel.Token);
        var progressClient = device.GetMicroservice<IMissionProgressClient>();

        // Assert
        Assert.Equal(ClientDeviceState.Complete, deviceState);
        Assert.IsType<Px4CopterMissionProgressClient>(progressClient);
    }

    protected override MissionClientEx CreateClient(
        MavlinkClientIdentity identity,
        IMavlinkContext core
    ) =>
        new(
            new MissionClient(identity, _missionConfig, core),
            new CommandClient(identity, _commandConfig, core),
            _missionConfig
        );

    protected override MissionServerEx CreateServer(
        MavlinkIdentity identity,
        IMavlinkContext core
    ) =>
        new(
            new MissionServer(identity, core),
            new StatusTextServer(identity, _statusTextConfig, core),
            new CommandLongServerEx(new CommandServer(identity, core))
        );

    private async Task<ActiveProgressFixture> CreateActiveSyncedProgressFixtureAsync()
    {
        using var cancel = CreateTimeoutTokenSource();
        Server.AddItems([CreateServerWaypoint(0, Wp1), CreateServerWaypoint(1, Wp2)]);
        var position = new ReactiveProperty<GeoPoint>(Midpoint(Wp1, Wp2));
        var isArmed = new ReactiveProperty<bool>(true);
        var velocity = new ReactiveProperty<double>(10.0);
        var mode = new ReactiveProperty<ICustomMode>(TestMissionMode);
        var progressClient = CreateProgressClient(position, isArmed, velocity, mode);
        var fixture = new ActiveProgressFixture(progressClient, position, isArmed, velocity, mode);
        try
        {
            await progressClient.Init(cancel.Token);
            await Client.Download(cancel.Token);
            await SendMissionCurrentAsync(1, MissionState.MissionStateActive, cancel.Token);
            Assert.NotNull(progressClient.State.CurrentValue);
            Assert.NotNull(progressClient.ItemState.CurrentValue);
            return fixture;
        }
        catch
        {
            await fixture.DisposeAsync();
            throw;
        }
    }

    private Task AssertMissionOperationTimeoutAsync(Func<CancellationToken, Task> operation) =>
        RetryTimeoutTestHelper.AssertTimeoutAsync(
            operation,
            Link.Client,
            ClientTime,
            _missionConfig.AttemptToCallCount,
            TimeSpan.FromMilliseconds(_missionConfig.CommandTimeoutMs + 1)
        );

    private TestMissionProgressClient CreateProgressClient(
        ReactiveProperty<GeoPoint> position,
        ReactiveProperty<bool> isArmed,
        ReactiveProperty<double> velocity,
        ReactiveProperty<ICustomMode> mode
    )
    {
        var positionMock = new Mock<IPositionClientEx>();
        positionMock.SetupGet(x => x.Current).Returns(position);
        positionMock.SetupGet(x => x.IsArmed).Returns(isArmed);

        var gnssMainMock = new Mock<IGnssStatusClient>();
        gnssMainMock.SetupGet(x => x.GroundVelocity).Returns(velocity);

        var gnssMock = new Mock<IGnssClientEx>();
        gnssMock.SetupGet(x => x.Main).Returns(gnssMainMock.Object);

        var modeMock = new Mock<IModeClient>();
        modeMock.SetupGet(x => x.CurrentMode).Returns(mode);

        return new TestMissionProgressClient(
            Client,
            (IMissionStatusClient)Client.Base,
            positionMock.Object,
            gnssMock.Object,
            modeMock.Object,
            TestMissionMode
        );
    }

    private async Task<bool> RunConcurrentPositionAndEditLoopAsync(
        IMissionProgressClient sut,
        ReactiveProperty<GeoPoint> position,
        CancellationTokenSource stopPositionUpdates,
        CancellationToken cancel
    )
    {
        var positionStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var sawActiveState = false;
        var stopToken = stopPositionUpdates.Token;

        var positionTask = Task.Run(
            () =>
            {
                var toggle = false;
                positionStarted.TrySetResult();
                while (!stopToken.IsCancellationRequested)
                {
                    toggle = !toggle;
                    position.Value = toggle ? Midpoint(Wp1, Wp2) : Wp1;
                }
            },
            Xunit.TestContext.Current.CancellationToken
        );

        var editorTask = Task.Run(
            async () =>
            {
                await positionStarted.Task.WaitAsync(cancel);
                try
                {
                    for (var i = 0; i < 40; i++)
                    {
                        await Client.Download(cancel);
                        await SendMissionCurrentAsync(
                            1,
                            MissionState.MissionStateActive,
                            cancel
                        );
                        sawActiveState |= sut.State.CurrentValue is not null;

                        var editedLocation = new GeoPoint(
                            Wp2.Latitude + (i + 1) * 0.0001,
                            Wp2.Longitude,
                            Wp2.Altitude
                        );
                        foreach (var item in Client.MissionItems)
                        {
                            if (item.Index == 1)
                            {
                                item.Location.Value = editedLocation;
                            }
                        }
                    }
                }
                finally
                {
                    await stopPositionUpdates.CancelAsync();
                }
            },
            Xunit.TestContext.Current.CancellationToken
        );

        try
        {
            await Task.WhenAll(editorTask, positionTask).WaitAsync(cancel);
        }
        finally
        {
            await stopPositionUpdates.CancelAsync();
            try
            {
                await positionTask.WaitAsync(TimeSpan.FromSeconds(1));
            }
            catch
            {
                // Best-effort wait so positionTask stops touching position before disposal.
            }
        }

        return sawActiveState;
    }

    private static CancellationTokenSource CreateTimeoutTokenSource(int seconds = 5)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(
            Xunit.TestContext.Current.CancellationToken
        );
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));
        return cts;
    }

    private async Task SendMissionCurrentAsync(
        ushort seq,
        MissionState state,
        CancellationToken cancel
    )
    {
        var tcs = new TaskCompletionSource<MissionCurrentPayload>();
        using var sub = ((IMissionStatusClient)Client.Base).RawMissionCurrent
            .Skip(1)
            .WhereNotNull()
            .Subscribe(p => tcs.TrySetResult(p));

        var packet = new MissionCurrentPacket
        {
            SystemId = Identity.Target.SystemId,
            ComponentId = Identity.Target.ComponentId,
            Payload =
            {
                Seq = seq,
                MissionState = state,
                MissionMode = 1,
            },
        };

        await Link.Server.Send(packet, cancel);
        await tcs.Task.WaitAsync(cancel);
    }

    private async Task SendGpsRawIntAsync(
        IGnssClientEx gnssClientEx,
        ushort velCmPerSec,
        CancellationToken cancel
    )
    {
        var tcs = new TaskCompletionSource<double>();
        using var sub = gnssClientEx.Main.GroundVelocity
            .Skip(1)
            .Subscribe(v => tcs.TrySetResult(v));

        var packet = new GpsRawIntPacket
        {
            SystemId = Identity.Target.SystemId,
            ComponentId = Identity.Target.ComponentId,
            Payload =
            {
                FixType = GpsFixType.GpsFixType3dFix,
                Lat = MavlinkTypesHelper.LatLonDegDoubleToFromInt32E7To(Wp1.Latitude),
                Lon = MavlinkTypesHelper.LatLonDegDoubleToFromInt32E7To(Wp1.Longitude),
                Alt = 100_000,
                Vel = velCmPerSec,
            },
        };

        await Link.Server.Send(packet, cancel);
        await tcs.Task.WaitAsync(cancel);
    }

    private IDisposable CreateVehicleInitResponder(int qEnable)
    {
        var paramValues = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Q_ENABLE"] = qEnable,
            ["FRAME_CLASS"] = 1,
            ["FRAME_TYPE"] = 1,
            ["Q_FRAME_CLASS"] = 1,
            ["Q_FRAME_TYPE"] = 1,
        };

        return Link.Server.OnRxMessage.SubscribeAwait(async (msg, ct) =>
        {
            switch (msg)
            {
                case CommandLongPacket { Payload.Command: MavCmd.MavCmdRequestMessage } cmd
                    when (int)cmd.Payload.Param1 == AutopilotVersionPacket.MessageId:
                {
                    var version = new AutopilotVersionPacket
                    {
                        SystemId = Identity.Target.SystemId,
                        ComponentId = Identity.Target.ComponentId,
                        Payload =
                        {
                            Capabilities = MavProtocolCapability.MavProtocolCapabilityParamEncodeBytewise,
                        },
                    };
                    await Link.Server.Send(version, ct);
                    break;
                }
                case ParamRequestReadPacket req:
                {
                    var paramName = MavlinkTypesHelper.GetString(req.Payload.ParamId);
                    var value = paramValues.GetValueOrDefault(paramName, 0);
                    var response = new ParamValuePacket
                    {
                        SystemId = Identity.Target.SystemId,
                        ComponentId = Identity.Target.ComponentId,
                        Payload =
                        {
                            ParamCount = (ushort)paramValues.Count,
                            ParamIndex = 0,
                            ParamType = MavParamType.MavParamTypeInt32,
                            ParamValue = MavParamHelper.ByteWiseEncoding.ConvertToMavlinkUnion(
                                new MavParamValue(value)
                            ),
                        },
                    };
                    MavlinkTypesHelper.SetString(response.Payload.ParamId, paramName);
                    await Link.Server.Send(response, ct);
                    break;
                }
            }
        });
    }

    private static async Task<ClientDeviceState> InitializeDeviceAsync(
        MavlinkClientDevice device,
        CancellationToken cancel
    )
    {
        var tcs = new TaskCompletionSource<ClientDeviceState>();
        using var sub = device.State.Subscribe(state =>
        {
            if (state is ClientDeviceState.Complete or ClientDeviceState.Failed)
            {
                tcs.TrySetResult(state);
            }
        });

        device.Initialize();
        return await tcs.Task.WaitAsync(cancel);
    }

    private static VehicleClientDeviceConfig CreateVehicleConfig() =>
        new()
        {
            Heartbeat = new HeartbeatClientConfig
            {
                HeartbeatTimeoutMs = 2000,
                LinkQualityWarningSkipCount = 3,
                RateMovingAverageFilter = 10,
            },
        };

    private static ServerMissionItem CreateServerWaypoint(ushort seq, GeoPoint location) =>
        new()
        {
            Seq = seq,
            Command = MavCmd.MavCmdNavWaypoint,
            Frame = MavFrame.MavFrameGlobalInt,
            MissionType = MavMissionType.MavMissionTypeMission,
            Autocontinue = 1,
            X = MavlinkTypesHelper.LatLonDegDoubleToFromInt32E7To(location.Latitude),
            Y = MavlinkTypesHelper.LatLonDegDoubleToFromInt32E7To(location.Longitude),
            Z = (float)location.Altitude,
        };

    private static double HorizontalDistanceKm(GeoPoint a, GeoPoint b) =>
        GeoMath.Distance(a.Latitude, a.Longitude, b.Latitude, b.Longitude) / 1000.0;

    private static GeoPoint Midpoint(GeoPoint a, GeoPoint b) =>
        new(
            (a.Latitude + b.Latitude) / 2.0,
            (a.Longitude + b.Longitude) / 2.0,
            (a.Altitude + b.Altitude) / 2.0
        );

    private sealed class ActiveProgressFixture(
        TestMissionProgressClient progressClient,
        ReactiveProperty<GeoPoint> position,
        ReactiveProperty<bool> isArmed,
        ReactiveProperty<double> velocity,
        ReactiveProperty<ICustomMode> mode
    ) : IAsyncDisposable
    {
        public TestMissionProgressClient ProgressClient { get; } = progressClient;

        public async ValueTask DisposeAsync()
        {
            await ProgressClient.DisposeAsync();
            position.Dispose();
            isArmed.Dispose();
            velocity.Dispose();
            mode.Dispose();
        }
    }

    private sealed class TestMissionProgressClient(
        IMissionClientEx missionClient,
        IMissionStatusClient missionStatusClient,
        IPositionClientEx positionClient,
        IGnssClientEx gnssClient,
        IModeClient modeClient,
        ICustomMode missionMode
    )
        : MissionProgressClient(
            missionClient,
            missionStatusClient,
            positionClient,
            gnssClient,
            modeClient,
            missionMode,
            HorizontalMissionRouteProgressCalculator.Instance
        );
}
