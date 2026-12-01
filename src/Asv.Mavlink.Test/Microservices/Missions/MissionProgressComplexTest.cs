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
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Server.AddItems([CreateServerWaypoint(0, Wp1), CreateServerWaypoint(1, Wp2)]);
        using var position = new ReactiveProperty<GeoPoint>(Midpoint(Wp1, Wp2));
        using var isArmed = new ReactiveProperty<bool>(true);
        using var velocity = new ReactiveProperty<double>(10.0);
        using var mode = new ReactiveProperty<ICustomMode>(TestMissionMode);
        await using var sut = CreateProgressClient(position, isArmed, velocity, mode);

        await Client.Download(cancel.Token);
        await SendMissionCurrentAsync(1, MissionState.MissionStateActive, cancel.Token);
        var initialState = sut.State.CurrentValue;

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

        // Assert
        var expectedInitialKm = HorizontalDistanceKm(Wp1, Wp2);
        var expectedUpdatedKm = HorizontalDistanceKm(Wp1, Wp2) + HorizontalDistanceKm(Wp2, Wp3);
        var initial = Assert.NotNull(initialState);
        var updated = Assert.NotNull(sut.State.CurrentValue);
        Assert.True(Client.IsSynced.CurrentValue);
        Assert.Equal(expectedInitialKm, initial.MissionDistance, 5);
        Assert.Equal(expectedUpdatedKm, updated.MissionDistance, 5);
    }

    [Fact]
    public async Task Download_RepeatedDownloadFails_ResetsIsSyncedAndStateToNull()
    {
        // Arrange
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Server.AddItems([CreateServerWaypoint(0, Wp1), CreateServerWaypoint(1, Wp2)]);
        using var position = new ReactiveProperty<GeoPoint>(Midpoint(Wp1, Wp2));
        using var isArmed = new ReactiveProperty<bool>(true);
        using var velocity = new ReactiveProperty<double>(10.0);
        using var mode = new ReactiveProperty<ICustomMode>(TestMissionMode);
        await using var sut = CreateProgressClient(position, isArmed, velocity, mode);

        await Client.Download(cancel.Token);
        await SendMissionCurrentAsync(1, MissionState.MissionStateActive, cancel.Token);
        var stateBeforeFailure = sut.State.CurrentValue;

        Link.SetServerToClientFilter(_ => false);
        using var sub = Link.Client.OnTxMessage.Subscribe(_ =>
            ClientTime.Advance(TimeSpan.FromMilliseconds(_missionConfig.CommandTimeoutMs + 1))
        );

        // Act
        var exception = await Record.ExceptionAsync(() => Client.Download(cancel.Token));

        // Assert
        Assert.NotNull(stateBeforeFailure);
        Assert.IsType<TimeoutException>(exception);
        Assert.False(Client.IsSynced.CurrentValue);
        Assert.Null(sut.State.CurrentValue);
    }

    [Fact]
    public async Task ClearRemote_Fails_ResetsIsSyncedAndStateToNull()
    {
        // Arrange
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Server.AddItems([CreateServerWaypoint(0, Wp1), CreateServerWaypoint(1, Wp2)]);
        using var position = new ReactiveProperty<GeoPoint>(Midpoint(Wp1, Wp2));
        using var isArmed = new ReactiveProperty<bool>(true);
        using var velocity = new ReactiveProperty<double>(10.0);
        using var mode = new ReactiveProperty<ICustomMode>(TestMissionMode);
        await using var sut = CreateProgressClient(position, isArmed, velocity, mode);

        await Client.Download(cancel.Token);
        await SendMissionCurrentAsync(1, MissionState.MissionStateActive, cancel.Token);
        var stateBeforeFailure = sut.State.CurrentValue;

        Link.SetServerToClientFilter(_ => false);
        using var sub = Link.Client.OnTxMessage.Subscribe(_ =>
            ClientTime.Advance(TimeSpan.FromMilliseconds(_missionConfig.CommandTimeoutMs + 1))
        );

        // Act
        var exception = await Record.ExceptionAsync(() => Client.ClearRemote(cancel.Token));

        // Assert
        Assert.NotNull(stateBeforeFailure);
        Assert.IsType<TimeoutException>(exception);
        Assert.False(Client.IsSynced.CurrentValue);
        Assert.Null(sut.State.CurrentValue);
    }

    [Fact]
    public async Task GroundVelocity_UnknownVelocityInRealGpsPacket_ProducesNaNRemainingTime()
    {
        // Arrange
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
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

        await Client.Download(cancel.Token);
        await SendMissionCurrentAsync(1, MissionState.MissionStateActive, cancel.Token);
        await SendGpsRawIntAsync(gnssClientEx, velCmPerSec: 1000, cancel.Token);
        var stateWithKnownSpeed = sut.State.CurrentValue;

        // Act
        await SendGpsRawIntAsync(gnssClientEx, velCmPerSec: ushort.MaxValue, cancel.Token);

        // Assert
        var known = Assert.NotNull(stateWithKnownSpeed);
        Assert.True(double.IsFinite(known.RemainingTime));
        Assert.True(double.IsNaN(gnssClientEx.Main.GroundVelocity.CurrentValue));
        var unknown = Assert.NotNull(sut.State.CurrentValue);
        Assert.True(double.IsNaN(unknown.RemainingTime));
    }

    [Fact]
    public async Task ArduCopterClientDevice_Initialize_ExposesArduCopterMissionProgressClient()
    {
        // Arrange
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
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
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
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
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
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
                case CommandLongPacket cmd
                    when cmd.Payload.Command == MavCmd.MavCmdRequestMessage
                        && (int)cmd.Payload.Param1 == AutopilotVersionPacket.MessageId:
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
            missionMode
        );
}
