using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Asv.IO;
using Asv.Mavlink.Common;
using JetBrains.Annotations;
using R3;
using Xunit;

namespace Asv.Mavlink.Test;

[TestSubject(typeof(MissionClient))]
public class MissionClientTest : ClientTestBase<MissionClient>
{
    private readonly MissionClientConfig _config = new()
    {
        CommandTimeoutMs = 1000,
        AttemptToCallCount = 5
    };
    
    private readonly TaskCompletionSource<IProtocolMessage> _taskCompletionSource;
    private readonly CancellationTokenSource _cancellationTokenSource;
    private readonly MissionClient _client;

    public MissionClientTest(ITestOutputHelper log) : base(log)
    {
        _client = Client;
        _taskCompletionSource = new TaskCompletionSource<IProtocolMessage>();
        _cancellationTokenSource = new CancellationTokenSource();
        _cancellationTokenSource.Token.Register(() => _taskCompletionSource.TrySetCanceled());
    }

    [Fact]
    public void Constructor_NullArguments_Throws()
    {
        // ReSharper disable once NullableWarningSuppressionIsUsed
        Assert.Throws<ArgumentNullException>(() => new MissionClient(null!, _config, Context));
        // ReSharper disable once NullableWarningSuppressionIsUsed
        Assert.Throws<ArgumentNullException>(() => new MissionClient(Identity, null!, Context));
        // ReSharper disable once NullableWarningSuppressionIsUsed
        Assert.Throws<ArgumentNullException>(() => new MissionClient(Identity, _config, null!));
    }
    
    [Theory]
    [InlineData(MavMissionResult.MavMissionAccepted)]
    [InlineData(MavMissionResult.MavMissionInvalidParam3)]
    [InlineData(MavMissionResult.MavMissionOperationCancelled)]
    public async Task SendMissionAck_DifferentResults_Success(MavMissionResult missionResult)
    {
        // Arrange
        const int expectedCalls = 1;
        var called = 0;
        MissionAckPacket? packetFromServer = null;
        using var s1 = Link.Server.OnRxMessage.Synchronize().Subscribe(p =>
        {
            called++;
            _taskCompletionSource.TrySetResult(p);
        });
        using var s2 = Link.Client.OnTxMessage.Synchronize().Subscribe(p =>
        {
            packetFromServer = p as MissionAckPacket;
        });
        
        // Act
        await _client.SendMissionAck(missionResult, cancel: _cancellationTokenSource.Token);

        // Assert
        var result = await _taskCompletionSource.Task as MissionAckPacket;
        Assert.Equal(expectedCalls, called);
        Assert.Equal(called, (int)Link.Server.Statistic.RxMessages);
        Assert.Equal(Link.Server.Statistic.RxMessages, Link.Client.Statistic.TxMessages);
        Assert.Equal(0u, Link.Client.Statistic.RxMessages);
        Assert.Equal(Link.Client.Statistic.RxMessages, Link.Server.Statistic.TxMessages);
        Assert.NotNull(result);
        Assert.NotNull(packetFromServer);
        Assert.Equivalent(packetFromServer, result);
    }
    
    [Theory]
    [InlineData(MavMissionType.MavMissionTypeMission)]
    [InlineData(MavMissionType.MavMissionTypeAll)]
    [InlineData(MavMissionType.MavMissionTypeFence)]
    [InlineData(MavMissionType.MavMissionTypeRally)]
    [InlineData(null)]
    public async Task SendMissionAck_DifferentTypes_Success(MavMissionType? missionType)
    {
        // Arrange
        const int expectedCalls = 1;
        var called = 0;
        MissionAckPacket? packetFromServer = null;
        using var s1 = Link.Server.OnRxMessage.Synchronize().Subscribe(p =>
        {
            called++;
            _taskCompletionSource.TrySetResult(p);
        });
        using var s2 = Link.Client.OnTxMessage.Synchronize().Subscribe(p =>
        {
            packetFromServer = p as MissionAckPacket;
        });
        
        // Act
        await _client.SendMissionAck(MavMissionResult.MavMissionAccepted,
            cancel: Xunit.TestContext.Current.CancellationToken,
            type: missionType);

        // Assert
        var result = await _taskCompletionSource.Task as MissionAckPacket;
        Assert.Equal(expectedCalls, called);
        Assert.Equal(called, (int)Link.Server.Statistic.RxMessages);
        Assert.Equal(Link.Server.Statistic.RxMessages, Link.Client.Statistic.TxMessages);
        Assert.Equal(0u, Link.Client.Statistic.RxMessages);
        Assert.Equal(Link.Client.Statistic.RxMessages, Link.Server.Statistic.TxMessages);
        Assert.NotNull(result);
        Assert.NotNull(packetFromServer);
        Assert.Equivalent(packetFromServer, result);
    }
    
    [Fact]
    public async Task SendMissionAck_Cancel_Throws()
    {
        // Arrange
        var called = 0;
        await _cancellationTokenSource.CancelAsync();
        using var s1 = Link.Server.OnRxMessage.Synchronize().Subscribe(_ =>
        {
            called++;
        });

        var task = _client.SendMissionAck(
            MavMissionResult.MavMissionAccepted,
            cancel: _cancellationTokenSource.Token,
            type: MavMissionType.MavMissionTypeMission
        );
        
        // Assert
        await Assert.ThrowsAsync<OperationCanceledException>(async () => 
            await task
        );
        Assert.Equal(0, called);
        Assert.Equal(called, (int)Link.Server.Statistic.RxMessages);
        Assert.Equal(Link.Server.Statistic.RxMessages, Link.Client.Statistic.TxMessages);
        Assert.Equal(0u, Link.Client.Statistic.RxMessages);
        Assert.Equal(Link.Client.Statistic.RxMessages, Link.Server.Statistic.TxMessages);
    }
    
    [Fact]
    public async Task MissionSetCurrent_Timeout_Throws()
    {
        // Arrange
        ushort missionItemsIndex = 123;
        var called = 0;
        Link.SetServerToClientFilter(_ => false);
        using var sub = Link.Client.OnTxMessage.Synchronize().Subscribe(p =>
        {
            called++;
            Time.Advance(TimeSpan.FromMilliseconds(_config.CommandTimeoutMs + 1));
        });
        
        // Act
        var task = _client.MissionSetCurrent(missionItemsIndex, _cancellationTokenSource.Token);
        
        // Assert
        await Assert.ThrowsAsync<TimeoutException>(async () => await task);
        Assert.Equal(_config.AttemptToCallCount, called);
        Assert.Equal(0u, Link.Server.Statistic.TxMessages);
        Assert.Equal(0u, Link.Client.Statistic.RxMessages);
    }
    
    [Fact]
    public async Task MissionRequestCount_Timeout_Throws()
    {
        // Arrange
        var called = 0;
        Link.SetServerToClientFilter(_ => false);
        using var s1 = Link.Client.OnTxMessage.Synchronize().Subscribe(_ =>
        {
            called++;
            Time.Advance(TimeSpan.FromMilliseconds(_config.CommandTimeoutMs + 1));
        });
        
        // Act
        var task = _client.MissionRequestCount(_cancellationTokenSource.Token);
        
        // Assert
        await Assert.ThrowsAsync<TimeoutException>(async () => await task);
        Assert.Equal(_config.AttemptToCallCount, called);
        Assert.Equal(0, (int)Link.Server.Statistic.TxMessages);
        Assert.Equal(0, (int)Link.Client.Statistic.RxMessages);
    }
    
    [Fact]
    public async Task MissionRequestItem_Timeout_Throws()
    {
        // Arrange
        ushort index = 123;
        var called = 0;
        Link.SetServerToClientFilter(_ => false);
        using var s1 = Link.Client.OnTxMessage.Subscribe(_ =>
        {
            called++;
            Time.Advance(TimeSpan.FromMilliseconds(_config.CommandTimeoutMs + 1));
        });
        
        // Act
        var task = _client.MissionRequestItem(index, _cancellationTokenSource.Token);
        
        // Assert
        await Assert.ThrowsAsync<TimeoutException>(async () => await task);
        Assert.Equal(_config.AttemptToCallCount, called);
        Assert.Equal(0, (int)Link.Server.Statistic.TxMessages);
        Assert.Equal(0, (int)Link.Client.Statistic.RxMessages);
    }
    
    [Fact]
    public async Task WriteMissionItem_Timeout_Throws()
    {
        // Arrange
        ushort index = 12;
        var called = 0;
        Link.SetServerToClientFilter(_ => false);
        using var s1 = Link.Client.OnTxMessage.Synchronize().Subscribe(_ =>
        {
            called++;
            Time.Advance(TimeSpan.FromMilliseconds(_config.CommandTimeoutMs + 1));
        });
        
        // Act
        var task = _client.MissionRequestItem(index, _cancellationTokenSource.Token);
        
        // Assert
        await Assert.ThrowsAsync<TimeoutException>(async () => await task);
        Assert.Equal(_config.AttemptToCallCount, called);
        Assert.Equal(0, (int)Link.Server.Statistic.TxMessages);
        Assert.Equal(0, (int)Link.Client.Statistic.RxMessages);
    }
    
    [Fact]
    public async Task ClearAll_Timeout_Throws()
    {
        // Arrange
        var called = 0;
        Link.SetServerToClientFilter(_ => false);
        using var s1 = Link.Client.OnTxMessage.Subscribe(_ =>
        {
            called++;
            Time.Advance(TimeSpan.FromMilliseconds(_config.CommandTimeoutMs + 1));
        });
        
        // Act
        var task = _client.ClearAll(cancel: _cancellationTokenSource.Token);
        
        // Assert
        await Assert.ThrowsAsync<TimeoutException>(async () => await task);
        Assert.Equal(_config.AttemptToCallCount, called);
        Assert.Equal(0, (int)Link.Server.Statistic.TxMessages);
        Assert.Equal(0, (int)Link.Client.Statistic.RxMessages);
    }

    [Fact]
    public async Task RawMissionCurrent_ReceivesMissionCurrentPacket_UpdatesPayloadAndSeq()
    {
        // Arrange
        var initialPayload = _client.RawMissionCurrent.CurrentValue;
        var receivedTcs = new TaskCompletionSource<MissionCurrentPayload>();
        using var sub = _client.RawMissionCurrent.WhereNotNull().Subscribe(p => receivedTcs.TrySetResult(p));
        var packet = new MissionCurrentPacket
        {
            SystemId = Identity.Target.SystemId,
            ComponentId = Identity.Target.ComponentId,
            Payload =
            {
                Seq = 3,
                Total = 5,
                MissionState = MissionState.MissionStateActive,
                MissionMode = 1,
            },
        };

        // Act
        await Link.Server.Send(packet, _cancellationTokenSource.Token);
        var received = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), _cancellationTokenSource.Token);

        // Assert
        Assert.Null(initialPayload);
        Assert.Equal((ushort)3, received.Seq);
        Assert.Equal((ushort)5, received.Total);
        Assert.Equal(MissionState.MissionStateActive, received.MissionState);
        Assert.Equal((byte)1, received.MissionMode);
        Assert.Equal((ushort)3, _client.MissionCurrent.CurrentValue);
    }

    [Fact]
    public async Task OnMissionReached_DuplicateSeqPackets_EmitsEveryPacket()
    {
        // Arrange
        var received = new List<ushort>();
        var allReceived = new TaskCompletionSource();
        using var sub = _client.OnMissionReached.Subscribe(seq =>
        {
            received.Add(seq);
            if (received.Count == 2)
            {
                allReceived.TrySetResult();
            }
        });
        var packet1 = new MissionItemReachedPacket
        {
            SystemId = Identity.Target.SystemId,
            ComponentId = Identity.Target.ComponentId,
            Payload = { Seq = 1 },
        };
        var packet2 = new MissionItemReachedPacket
        {
            SystemId = Identity.Target.SystemId,
            ComponentId = Identity.Target.ComponentId,
            Payload = { Seq = 1 },
        };

        // Act
        await Link.Server.Send(packet1, _cancellationTokenSource.Token);
        await Link.Server.Send(packet2, _cancellationTokenSource.Token);
        await allReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), _cancellationTokenSource.Token);

        // Assert
        Assert.Equal([1, 1], received);
        Assert.Equal((ushort)1, _client.MissionReached.CurrentValue);
    }
    
    protected override MissionClient CreateClient(MavlinkClientIdentity identity, CoreServices core) 
        => new(identity, _config, core);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cancellationTokenSource.Dispose();
        }
        
        base.Dispose(disposing);
    }
}
