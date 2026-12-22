using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Asv.Common;
using Asv.Mavlink.Common;
using DeepEqual.Syntax;
using ObservableCollections;
using R3;
using Xunit;
using CancellationTokenSource = System.Threading.CancellationTokenSource;

namespace Asv.Mavlink.Test;

public class MissionExComplexTest : ComplexTestBase<MissionClientEx, MissionServerEx>
{
    private const int MaxCommandTimeoutMs = 1000;
    private const int MaxAttemptsToCallCount = 5;
    private const int MaxDeviceUploadTimeoutMs = 10_000;
    private const int MaxQueueSizeValue = 100;
    private const int MaxSendRateHzValue = 30;
    
    private readonly MissionClientConfig _clientConfig = new()
    {
        CommandTimeoutMs = MaxCommandTimeoutMs,
        AttemptToCallCount = MaxAttemptsToCallCount,
    };
    
    private readonly MissionClientExConfig _clientExConfig = new()
    {
        DeviceUploadTimeoutMs  = MaxDeviceUploadTimeoutMs,
    };
    
    private readonly StatusTextLoggerConfig _statusTextServerConfig = new()
    {
        MaxQueueSize = MaxQueueSizeValue,
        MaxSendRateHz = MaxSendRateHzValue,
    };

    private readonly CommandProtocolConfig _clientCommandConfig = new();
    
    
    private readonly MissionClientEx _client;
    private readonly MissionServerEx _server;
    

    public MissionExComplexTest(ITestOutputHelper log) : base(log)
    {
        _server = Server;
        _client = Client;
    }
    
    [Theory]
    [InlineData(ushort.MinValue)]
    [InlineData(1)]
    [InlineData(ushort.MaxValue)]
    public async Task SetCurrent_DifferentMissionItemsIds_Success(ushort missionItemsIndex)
    {
        // Arrange
        const int expectedCalls = 1;
        var tcs = new TaskCompletionSource<ushort>();
        using var cancel = new CancellationTokenSource();
        cancel.Token.Register(() => tcs.TrySetCanceled());
        
        var called = 0;
        ServerMissionItem? itemFromSerer = null;
        var items = new ServerMissionItem[missionItemsIndex+1];
        for (var i = 0; i <= missionItemsIndex; i++)
        {
            items[i] = new ServerMissionItem()
            {
                Seq = (ushort) i,
                Command = MavCmd.MavCmdConditionGate,
                Autocontinue = 1,
            };

            if (items[i].Seq == missionItemsIndex)
            {
                itemFromSerer = items[i];
            }
        }

        _server.AddItems(items);
        using var s1 = _server.Current.Skip(1).Synchronize().Subscribe(p =>
        {
            called++;
            tcs.TrySetResult(p);
        });
        
        // Act
        await _client.SetCurrent(missionItemsIndex, cancel.Token);
        
        // Assert
        var currentId = await tcs.Task;
        Assert.Equal(expectedCalls, called);
        Assert.NotNull(itemFromSerer);
        Assert.Equal(called, (int)Link.Client.Statistic.TxMessages);
        Assert.Equal(expectedCalls, (int) Link.Client.Statistic.TxMessages);
        Assert.Equal(Link.Client.Statistic.TxMessages, Link.Server.Statistic.RxMessages);
        Assert.Equal(missionItemsIndex, currentId);
        Assert.False(_client.IsSynced.CurrentValue);
    }
    
    [Fact]
    public async Task SetCurrent_SeveralCallsWithTheSameId_Success()
    {
        // Arrange
        var tcs = new TaskCompletionSource();
        using var cancel = new CancellationTokenSource();
        cancel.Token.Register(() => tcs.TrySetCanceled());

        const int callsCount = 3;
        const ushort missionItemsIndex = 3;
        var called = 0;
        var items = new ServerMissionItem[missionItemsIndex+1];
        for (var i = 0; i <= missionItemsIndex; i++)
        {
            items[i] = new ServerMissionItem();
        }
        var results = new List<ushort>();
        
        _server.AddItems(items);
        using var s1 = _server.Current.Skip(1).Synchronize().Subscribe(p =>
        {
            called++;
            results.Add(p);
            if (called >= callsCount)
            {
                tcs.SetResult();
            }
        });
        
        // Act
        for (var i = 0; i < callsCount; i++)
        {
            await _client.SetCurrent(missionItemsIndex, cancel.Token);
        }
        
        // Assert
        await tcs.Task;
        Assert.Equal(callsCount, called);
        Assert.Equal(called, (int)Link.Client.Statistic.TxMessages);
        Assert.Equal((int)Link.Client.Statistic.TxMessages, (int)Link.Server.Statistic.RxMessages);
        Assert.True(results.All(id => id == missionItemsIndex));
    }
    
    [Fact]
    public async Task SetCurrent_Canceled_Throws()
    {
        // Arrange
        var tcs = new TaskCompletionSource<ushort>();
        using var cancel = new CancellationTokenSource();
        cancel.Token.Register(() => tcs.TrySetCanceled());
        await cancel.CancelAsync();
        
        var called = 0;
        
        using var s1 = _server.Current.Skip(1).Subscribe(p =>
        {
            called++;
            tcs.SetResult(p);
        });
        
        // Act
        
        // Assert
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await _client.SetCurrent(1234, cancel.Token));
        Assert.Equal(0, called);
    }
    
    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    [InlineData(10_000)]
    public async Task Download_DifferentItemsCount_Success(ushort itemsCount)
    {
        // Arrange
        var tcs = new TaskCompletionSource<MissionAckPayload>();
        using var cancel = new CancellationTokenSource();
        cancel.Token.Register(() => tcs.TrySetCanceled());

        var calledAckPacket = 0;
        var calledMissionRequestList = 0;
        var called = 0;
        var progress = 0d;
        var itemsFromServer = new ServerMissionItem[itemsCount];
        for (int i = 0; i < itemsCount; i++)
        {
            itemsFromServer[i] = new ServerMissionItem
            {
                Seq = (ushort) i,
                Command = MavCmd.MavCmdConditionGate,
                Autocontinue = 1,
                Param1 = 3,
                Param2 = 4, 
                Param3 = 5,
                Param4 = 6,
                Frame = MavFrame.MavFrameGlobal,
                MissionType = MavMissionType.MavMissionTypeMission,
                X = 1,
                Y = 2,
                Z = float.MaxValue,
            };
        }
        
        _server.AddItems(itemsFromServer);
        using var s1 = _server.Base.OnMissionRequestList.Synchronize().Subscribe(_ =>
        {
            calledMissionRequestList++;
        });
        using var s2 = _server.Base.OnMissionRequestInt.Synchronize().Subscribe(_ =>
        {
            called++;
        });
        using var s3 = _server.Base.OnMissionAck.Synchronize().Subscribe(p =>
        {
            calledAckPacket++;

            if (p.Type == MavMissionResult.MavMissionAccepted)
            {
                tcs.TrySetResult(p);
            }
        });
        
        // Act
        var items = await _client.Download(cancel.Token, pr => progress = pr);
        
        // Assert
        await tcs.Task;
        Assert.Equal(1, calledMissionRequestList);
        Assert.Equal(1, progress);
        Assert.Equal(1, calledAckPacket);
        Assert.Equal(itemsCount, called);
        Assert.Equal(called + calledMissionRequestList + calledAckPacket, (int)Link.Client.Statistic.TxMessages);
        Assert.Equal(Link.Client.Statistic.TxMessages, Link.Server.Statistic.RxMessages);
        Assert.Equal(Link.Server.Statistic.TxMessages, Link.Client.Statistic.RxMessages);
        Assert.Equal(itemsCount, items.Length);
        Assert.Equal(items.Length, itemsFromServer.Length);
        for (var i = 0; i < items.Length; i++)
        {
            Assert.True(IsEqual(itemsFromServer[i], items[i]));
        }
        Assert.NotNull(items.Single(it => it.Current.CurrentValue));
        Assert.True(_client.IsSynced.CurrentValue);
    }
    
    [Fact]
    public async Task Download_WithItemsOnClient_Success()
    {
        // Arrange
        var tcs = new TaskCompletionSource<MissionAckPayload>();
        using var cancel = new CancellationTokenSource();
        cancel.Token.Register(() => tcs.TrySetCanceled());

        const int itemsCount = 10;
        var calledAckPacket = 0;
        var calledMissionRequestList = 0;
        var called = 0;
        var progress = 0d;
        var itemsFromServer = new ServerMissionItem[itemsCount];
        for (int i = 0; i < itemsCount; i++)
        {
            itemsFromServer[i] = new ServerMissionItem
            {
                Seq = (ushort) i,
            };
        }

        _client.Create();
        _client.Create();
        _server.AddItems(itemsFromServer);
        using var s1 = _server.Base.OnMissionRequestList.Synchronize().Subscribe(_ =>
        {
            calledMissionRequestList++;
        });
        using var s2 = _server.Base.OnMissionRequestInt.Synchronize().Subscribe(_ =>
        {
            called++;
        });
        using var s3 = _server.Base.OnMissionAck.Synchronize().Subscribe(p =>
        {
            calledAckPacket++;

            if (p.Type == MavMissionResult.MavMissionAccepted)
            {
                tcs.TrySetResult(p);
            }
        });
        
        // Act
        var items = await _client.Download(cancel.Token, pr => progress = pr);
        
        // Assert
        await tcs.Task;
        Assert.Equal(1, calledMissionRequestList);
        Assert.Equal(1, progress);
        Assert.Equal(1, calledAckPacket);
        Assert.Equal(itemsCount, called);
        Assert.Equal(called + calledMissionRequestList + calledAckPacket, (int)Link.Client.Statistic.TxMessages);
        Assert.Equal(Link.Client.Statistic.TxMessages, Link.Server.Statistic.RxMessages);
        Assert.Equal(itemsCount, items.Length);
        Assert.Equal(items.Length, itemsFromServer.Length);
        for (var i = 0; i < items.Length; i++)
        {
            Assert.True(IsEqual(itemsFromServer[i], items[i]));
        }
        Assert.NotNull(items.Single(it => it.Current.CurrentValue));
        Assert.True(_client.IsSynced.CurrentValue);
    }
    
    [Fact]
    public async Task Download_ZeroItems_Success()
    {
        // Arrange
        using var cancel = new CancellationTokenSource();

        var calledMissionRequestList = 0;
        var called = 0;
        var progress = 0d;
        
        using var s1 = _server.Base.OnMissionRequestList.Synchronize().Subscribe(_ =>
        {
            calledMissionRequestList++;
        });
        using var s2 = _server.Base.OnMissionRequestInt.Synchronize().Subscribe(_ =>
        {
            called++;
        });
        
        // Act
        var items = await _client.Download(cancel.Token, pr => progress = pr);
        
        // Assert
        Assert.Equal(1, calledMissionRequestList);
        Assert.Equal(0, progress);
        Assert.Equal(0, called);
        Assert.Empty(items);
        Assert.True(_client.IsSynced.CurrentValue);
    }
    
    [Fact]
    public async Task Download_Cancel_Throws()
    {
        // Arrange
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        
        var calledMissionRequestList = 0;
        var called = 0;
        var progress = 0d;
        
        using var s1 = _server.Base.OnMissionRequestList.Synchronize().Subscribe(_ =>
        {
            calledMissionRequestList++;
        });
        using var s2 = _server.Base.OnMissionRequestInt.Synchronize().Subscribe(_ =>
        {
            called++;
        });
        
        // Act
        var task = _client.Download(cancel.Token, pr => progress = pr);
        
        // Assert
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await task);
        Assert.Equal(0, calledMissionRequestList);
        Assert.Equal(0, progress);
        Assert.Equal(0, called);
        Assert.False(_client.IsSynced.CurrentValue);
    }

    [Theory]
    [InlineData(ushort.MinValue)]
    [InlineData(ushort.MaxValue)]
    public async Task ClearRemote_DifferentItemsCount_Success(ushort itemsCount)
    {
        // Arrange
        var tcs = new TaskCompletionSource<MissionAckPacket>();
        using var cancel = new CancellationTokenSource();
        cancel.Token.Register(() => tcs.TrySetCanceled());

        const int expectedCalls = 1;
        var called = 0;
        var itemsFromServer = new ServerMissionItem[itemsCount];
        for (int i = 0; i < itemsCount; i++)
        {
            itemsFromServer[i] = new ServerMissionItem
            {
                Seq = (ushort) i
            };
        }
        
        _server.AddItems(itemsFromServer);
        using var s = _server.Base.OnMissionClearAll.Synchronize().Subscribe(_ =>
        {
            called++;
        });
        using var s1 = Link.Client.OnRxMessage.Synchronize().Subscribe(p =>
        {
            if (p is not MissionAckPacket ackP)
            {
                throw new Exception($"Packet should be {nameof(MissionAckPacket)}");
            }
            
            tcs.TrySetResult(ackP);
        });
        
        // Act
        await _client.ClearRemote(cancel.Token);
        
        // Assert
        var ackPacket = await tcs.Task;
        var items = _server.Items.ToList();
        Assert.Equal(expectedCalls, called);
        Assert.NotNull(ackPacket);
        Assert.Equal(MavMissionResult.MavMissionAccepted, ackPacket.Payload.Type);
        Assert.Equal(called, (int)Link.Client.Statistic.TxMessages);
        Assert.Equal(Link.Client.Statistic.TxMessages, Link.Server.Statistic.RxMessages);
        Assert.Empty(items);
        Assert.True(_client.IsSynced.CurrentValue);
    }
    
    
    [Fact]
    public async Task ClearRemote_ClearNull_Success()
    {
        // Arrange
        var tcs = new TaskCompletionSource<MissionAckPacket>();
        using var cancel = new CancellationTokenSource();
        cancel.Token.Register(() => tcs.TrySetCanceled());

        const int expectedCalls = 1;
        var called = 0;
        using var s = _server.Base.OnMissionClearAll.Synchronize().Subscribe(_ =>
        {
            called++;
        });
        using var s1 = Link.Client.OnRxMessage.Synchronize().Subscribe(p =>
        {
            if (p is not MissionAckPacket ackP)
            {
                throw new Exception($"Packet should be {nameof(MissionAckPacket)}");
            }
            
            tcs.TrySetResult(ackP);
        });
        
        // Act
        await _client.ClearRemote(cancel.Token);
        
        // Assert
        var ackPacket = await tcs.Task;
        var items = _server.Items.ToList();
        Assert.Equal(expectedCalls, called);
        Assert.Equal(MavMissionResult.MavMissionAccepted, ackPacket.Payload.Type);
        Assert.Equal(called, (int)Link.Client.Statistic.TxMessages);
        Assert.Equal((int)Link.Client.Statistic.TxMessages, (int)Link.Server.Statistic.RxMessages);
        Assert.Empty(items);
        Assert.True(_client.IsSynced.CurrentValue);
    }
    
    [Fact]
    public async Task ClearRemote_Cancel_Throws()
    {
        // Arrange
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        
        var called = 0;
        using var s = _server.Base.OnMissionClearAll.Synchronize().Subscribe(_ =>
        {
            called++;
        });
        
        // Act
        var task = _client.ClearRemote(cancel.Token);
        
        // Assert
        await Assert.ThrowsAsync<OperationCanceledException>(async ()=>
        {
            await task;
        });
        Assert.Equal(0, called);
        Assert.False(_client.IsSynced.CurrentValue);
    }

    // TODO: bug: Reached is always 0 even when skipped
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(8)]
    public async Task StartMission_StrictSequenceExecuting_Success(ushort skip)
    {
        // Arrange
        var missionTcs = new TaskCompletionSource();
        var uploadTcs = new TaskCompletionSource();
        using var cancel = new CancellationTokenSource();
        cancel.Token.Register(() =>
        {
            missionTcs.TrySetCanceled();
            uploadTcs.TrySetCanceled();
        });

        const int expectedAcks = 2;
        var acksCount = 0;
        var reachedCount = 0;
        var originMission = new List<MavCmd>
        {
            MavCmd.MavCmdUser1, // 0
            MavCmd.MavCmdUser1, // 1
            MavCmd.MavCmdUser2, // 2
            MavCmd.MavCmdUser2, // 3
            MavCmd.MavCmdUser2, // 4
            MavCmd.MavCmdUser3, // 5
            MavCmd.MavCmdUser3, // 6
            MavCmd.MavCmdUser3, // 7
            MavCmd.MavCmdUser3, // 8
        };
        var executed = new List<MavCmd>();
        _server[MavCmd.MavCmdUser1] = (item, _) =>
        {
            executed.Add(item.Command);
            return Task.CompletedTask;
        };
        _server[MavCmd.MavCmdUser2] = (item, _) =>
        {
            executed.Add(item.Command);
            return Task.CompletedTask;
        };
        _server[MavCmd.MavCmdUser3] = (item, _) =>
        {
            executed.Add(item.Command);
            return Task.CompletedTask;
        };
        
        foreach (var cmd in originMission)
        {
            _client.Create().Command.Value = cmd;
        }
        
        using var sub1 = _client.Base.OnMissionAck.Synchronize().Subscribe(p =>
        {
            if (p.Type == MavMissionResult.MavMissionAccepted)
            {
                acksCount++;

                if (acksCount != expectedAcks)
                {
                    return;
                }
                
                uploadTcs.TrySetResult();
            }
        });
        
        using var sub = _client.Reached.Synchronize().Subscribe(x =>
        {
            reachedCount++;
            if (x == originMission.Count - 1)
            {
                missionTcs.TrySetResult();
            }
        });
        
        await _client.Upload(cancel.Token);
        await uploadTcs.Task;
        
        // Act
        _server.StartMission(skip);
        
        // Assert
        await missionTcs.Task;
        if (skip == 0)
        {
            Assert.Equal(originMission.Count, reachedCount);
        }
        else
        {
            Assert.Equal(originMission.Count + 1 - skip, reachedCount); // 0 command is always counted even if it is skipped
        }
        
        Assert.Equivalent(originMission.Skip(skip), executed, true);
    }

    [Fact]
    public async Task Upload_AcceptedAckAllowsImmediateMissionStart()
    {
        var cancel = Xunit.TestContext.Current.CancellationToken;
        var startAttempt = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var missionEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseMission = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var missionCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.Create().Command.Value = MavCmd.MavCmdUser1;
        _server[MavCmd.MavCmdUser1] = async (_, token) =>
        {
            missionEntered.TrySetResult();
            await releaseMission.Task.WaitAsync(token);
        };

        var acknowledgements = 0;
        using var ackSubscription = _client.Base.OnMissionAck.Subscribe(ack =>
        {
            // Upload first clears the remote mission, then sends the replacement.
            if (ack.Type == MavMissionResult.MavMissionAccepted
                && Interlocked.Increment(ref acknowledgements) == 2)
            {
                startAttempt.TrySetResult(Record.Exception(() => _server.StartMission()));
            }
        });
        using var stateSubscription = _server.State.Subscribe(state =>
        {
            if (state == MissionServerState.CompleteSuccess)
            {
                missionCompleted.TrySetResult();
            }
        });

        try
        {
            await _client.Upload(cancel).WaitAsync(TimeSpan.FromSeconds(10), cancel);

            Assert.Null(await startAttempt.Task.WaitAsync(TimeSpan.FromSeconds(10), cancel));
            await missionEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), cancel);
            Assert.Single(_server.Items);
            Assert.Equal(MissionServerState.Running, _server.State.CurrentValue);
            // Upload cleanup must not reset the state acquired by the new mission.
            Assert.Throws<InvalidOperationException>(_server.ClearItems);
        }
        finally
        {
            releaseMission.TrySetResult();
            if (missionEntered.Task.IsCompletedSuccessfully)
            {
                await missionCompleted.Task.WaitAsync(TimeSpan.FromSeconds(10), cancel);
            }
        }
    }

    [Fact]
    public async Task Upload_SinglePacket_Success()
    {
        // Arrange
        var tcs = new TaskCompletionSource();
        using var cancel = new CancellationTokenSource();
        cancel.Token.Register(() => tcs.TrySetCanceled());

        const int expectedCalledAck = 2;
        const int expectedProgress = 1;
        const int expectedPacketsFromServer = expectedCalledAck + 1;

        var calledAck = 0;
        using var sub1 = _client.Base.OnMissionAck.Synchronize().Subscribe(p =>
        {
            if (p.Type != MavMissionResult.MavMissionAccepted)
            {
                throw new Exception($"{p.Type} is not acceptable");
            }
            
            calledAck++;

            if (calledAck >= expectedCalledAck)
            {
                tcs.TrySetResult();
            }
        });
        
        var progress = 0d;
        var item1 = _client.Create();
        item1.Command.OnNext(MavCmd.MavCmdUser1);
        item1.Current.OnNext(true);
        item1.AutoContinue.OnNext(true);
        item1.Param1.OnNext(1);
        item1.Param2.OnNext(2);
        item1.Param3.OnNext(3);
        item1.Param4.OnNext(4);
        item1.Frame.OnNext(MavFrame.MavFrameGlobal);
        item1.MissionType.OnNext(MavMissionType.MavMissionTypeMission);
        item1.Location.OnNext(new GeoPoint(1, 2, 3));
        
        // Act
        await _client.Upload(cancel.Token, p => progress = p);
        
        // Assert
        await tcs.Task;
        var items = _server.Items.ToList();
        Assert.Equal(expectedCalledAck, calledAck);
        Assert.Equal(expectedProgress, progress);
        Assert.Equal(expectedPacketsFromServer, (int)Link.Client.Statistic.TxMessages);
        Assert.Equal(Link.Client.Statistic.TxMessages, Link.Server.Statistic.RxMessages);
        Assert.Single(items);
        Assert.True(IsEqual(items[0], item1));
        Assert.True(_client.IsSynced.CurrentValue);
    }
    
    [Theory]
    [InlineData(2)]
    [InlineData(100)]
    public async Task Upload_ManyPackets_Success(int itemsCount)
    {
        // Arrange
        var tcs = new TaskCompletionSource();
        using var cancel = new CancellationTokenSource();
        cancel.Token.Register(() => tcs.TrySetCanceled());
        
        const int expectedCalledAck = 2;
        const int expectedProgress = 1;
        var calledAck = 0;
        using var sub1 = _client.Base.OnMissionAck.Synchronize().Subscribe(p =>
        {
            if (p.Type != MavMissionResult.MavMissionAccepted)
            {
                throw new Exception($"{p.Type} is not acceptable");
            }
            
            calledAck++;

            if (calledAck >= expectedCalledAck)
            {
                tcs.TrySetResult();
            }
        });
        
        var progress = 0d;
        for (var i = 0; i < itemsCount; i++)
        {
            _client.Create();
        }
        
        // Act
        await _client.Upload(cancel.Token, p => progress = p);
        
        // Assert
        await tcs.Task;
        var clientItems = _client.MissionItems.ToList();
        var serverItems = _server.Items.ToList();
        Assert.NotEmpty(clientItems);
        Assert.NotEmpty(serverItems);
        Assert.Equal(expectedCalledAck, calledAck);
        Assert.Equal(expectedProgress, progress);
        Assert.Equal(itemsCount + expectedCalledAck, (int)Link.Client.Statistic.TxMessages);
        Assert.Equal(Link.Client.Statistic.TxMessages, Link.Server.Statistic.RxMessages);
        Assert.Equal(clientItems.Count, serverItems.Count);
        for (var i = 0; i < clientItems.Count; i++)
        {
            Assert.True(IsEqual(serverItems[i], clientItems[i]));
        }
        Assert.True(_client.IsSynced.CurrentValue);
    }
    
    [Fact]
    public async Task Upload_ManyPacketsWithPacketsOnServer_Success()
    {
        // Arrange
        var tcs = new TaskCompletionSource();
        using var cancel = new CancellationTokenSource();
        cancel.Token.Register(() => tcs.TrySetCanceled());
        
        const int expectedCalledAck = 2;
        const int expectedProgress = 1;
        const int itemsCount = 30;
        const int initialServerItemsCount = 10;
        var calledAck = 0;
        using var sub1 = _client.Base.OnMissionAck.Synchronize().Subscribe(p =>
        {
            if (p.Type != MavMissionResult.MavMissionAccepted)
            {
                throw new Exception($"{p.Type} is not acceptable");
            }
            
            calledAck++;

            if (calledAck >= expectedCalledAck)
            {
                tcs.TrySetResult();
            }
        });

        var items = new ServerMissionItem[initialServerItemsCount];
        for (var i = 0; i < initialServerItemsCount; i++)
        {
            items[i] = new ServerMissionItem
            {
                Seq = (ushort) i, 
                MissionType = MavMissionType.MavMissionTypeFence,
            };
        }
        
        _server.AddItems(items);
        
        var progress = 0d;
        for (var i = 0; i < itemsCount; i++)
        {
            var item = _client.Create();
            item.MissionType.Value = MavMissionType.MavMissionTypeMission;
        }
        
        // Act
        await _client.Upload(cancel.Token, p => progress = p);
        
        // Assert
        await tcs.Task;
        var clientItems = _client.MissionItems.ToList();
        var serverItems = _server.Items.ToList();
        Assert.NotEmpty(clientItems);
        Assert.NotEmpty(serverItems);
        Assert.Equal(expectedCalledAck, calledAck);
        Assert.Equal(expectedProgress, progress);
        Assert.Equal(itemsCount + expectedCalledAck, (int)Link.Client.Statistic.TxMessages);
        Assert.Equal(Link.Client.Statistic.TxMessages, Link.Server.Statistic.RxMessages);
        Assert.Equal(clientItems.Count, serverItems.Count);
        Assert.All(clientItems, x => Assert.Equal(MavMissionType.MavMissionTypeMission, x.MissionType.Value));
        for (var i = 0; i < clientItems.Count; i++)
        {
            Assert.True(IsEqual(serverItems[i], clientItems[i]));
        }
        Assert.True(_client.IsSynced.CurrentValue);
    }
    
    [Fact]
    public async Task Upload_ManyPacketsWithDownload_Success()
    {
        // Arrange
        var uploadTcs = new TaskCompletionSource();
        using var cancel = new CancellationTokenSource();
        cancel.Token.Register(() =>
        {
            uploadTcs.TrySetCanceled();
        });

        const int expectedAcks = 2;
        const int itemsCount = 30;
        const int expectedProgress = 1;
        var acksCount = 0;
        var progress = 0d;
        for (var i = 0; i < itemsCount; i++)
        {
            _client.Create();
        }
        
        using var sub1 = _client.Base.OnMissionAck.Synchronize().Subscribe(p =>
        {
            if (p.Type != MavMissionResult.MavMissionAccepted)
            {
                return;
            }
            
            acksCount++;

            if (acksCount != expectedAcks)
            {
                return;
            }
                
            uploadTcs.TrySetResult();
        });
        
        // Act
        await _client.Upload(cancel.Token, p => progress = p);
        await uploadTcs.Task;
        
        var clientItemsBeforeDownload = _client.MissionItems.ToArray();
        var serverItemsBeforeDownload = _server.Items.ToArray();
        _server.AddItems(
        [
            new ServerMissionItem
            { 
                Seq = 20, 
            }
        ]);
        
        var downloadItems = await _client.Download(cancel.Token);
        
        // Assert
        Assert.NotEmpty(clientItemsBeforeDownload);
        Assert.NotEmpty(serverItemsBeforeDownload);
        Assert.Equal(clientItemsBeforeDownload.Length, serverItemsBeforeDownload.Length);
        for (var i = 0; i < clientItemsBeforeDownload.Length; i++)
        {
            Assert.True(IsEqual(serverItemsBeforeDownload[i], clientItemsBeforeDownload[i]));
        }
        Assert.Equal(expectedProgress, progress);
        Assert.True(_client.IsSynced.CurrentValue);
        var clientItemsAfterDownload = _client.MissionItems.ToArray();
        Assert.Equal(itemsCount+1, downloadItems.Length);
        Assert.Equal(clientItemsAfterDownload.Length, downloadItems.Length);
        Assert.True(clientItemsAfterDownload.IsDeepEqual(downloadItems));
        Assert.True(_client.IsSynced.CurrentValue);
    }
    
    [Fact]
    public async Task Upload_Cancel_Throws()
    {
        // Arrange
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        var progress = 0d;
        _client.Create();
        
        // Act
        var task = _client.Upload(cancel.Token, p => progress = p);
        
        // Assert
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await task);
        var items = _server.Items.ToList();
        Assert.Equal(0, progress);
        Assert.Equal(0, (int)Link.Client.Statistic.TxMessages);
        Assert.Equal(Link.Client.Statistic.TxMessages, Link.Server.Statistic.RxMessages);
        Assert.Empty(items);
        Assert.False(_client.IsSynced.CurrentValue);
    }

    [Fact]
    public async Task Create_SyncedMission_ResetsIsSyncedBeforeCollectionChanges()
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource();
        _server.AddItems([new ServerMissionItem { Seq = 0 }, new ServerMissionItem { Seq = 1 }]);
        await _client.Download(cancel.Token);
        var syncedBefore = _client.IsSynced.CurrentValue;
        var syncedAtChange = new List<bool>();
        using var sub = _client.MissionItems.ObserveChanged(cancel.Token)
            .Subscribe(_ => syncedAtChange.Add(_client.IsSynced.CurrentValue));

        // Act
        _client.Create();

        // Assert
        Assert.True(syncedBefore);
        Assert.Equal([false], syncedAtChange);
        Assert.False(_client.IsSynced.CurrentValue);
    }

    [Fact]
    public async Task Download_RepeatedDownload_ResetsIsSyncedBeforeCollectionChangesAndRestoresAfterCompletion()
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource();
        _server.AddItems([new ServerMissionItem { Seq = 0 }, new ServerMissionItem { Seq = 1 }]);
        await _client.Download(cancel.Token);
        _server.ClearItems();
        _server.AddItems(
        [
            new ServerMissionItem { Seq = 0 },
            new ServerMissionItem { Seq = 1 },
            new ServerMissionItem { Seq = 2 },
        ]);

        var syncedTransitions = new List<bool>();
        var changesObserved = new List<(bool IsSynced, int Count)>();
        var syncedAtProgress = new List<bool>();
        using var syncedSub = _client.IsSynced.Subscribe(v => syncedTransitions.Add(v));
        using var itemsSub = _client.MissionItems.ObserveChanged(cancel.Token)
            .Subscribe(_ => changesObserved.Add((_client.IsSynced.CurrentValue, _client.MissionItems.Count)));

        // Act
        var downloaded = await _client.Download(
            cancel.Token,
            _ => syncedAtProgress.Add(_client.IsSynced.CurrentValue)
        );

        // Assert
        Assert.Equal(3, downloaded.Length);
        Assert.Equal([true, false, true], syncedTransitions);
        Assert.Equal([(false, 0), (false, 1), (false, 2), (false, 3)], changesObserved);
        Assert.Equal([false, false, false, false], syncedAtProgress);
        Assert.True(_client.IsSynced.CurrentValue);
    }

    [Fact]
    public async Task Download_RepeatedDownloadCanceledMidway_KeepsIsSyncedFalseWithPartialItems()
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource();
        _server.AddItems(
        [
            new ServerMissionItem { Seq = 0 },
            new ServerMissionItem { Seq = 1 },
            new ServerMissionItem { Seq = 2 },
        ]);
        await _client.Download(cancel.Token);

        using var partialCancel = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
        var syncedTransitions = new List<bool>();
        using var syncedSub = _client.IsSynced.Subscribe(v => syncedTransitions.Add(v));

        // Act
        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await _client.Download(
                partialCancel.Token,
                progress =>
                {
                    if (progress > 0)
                    {
                        partialCancel.Cancel();
                    }
                }
            )
        );

        // Assert
        Assert.Equal([true, false], syncedTransitions);
        Assert.False(_client.IsSynced.CurrentValue);
        Assert.Single(_client.MissionItems);
    }

    [Fact]
    public async Task Upload_SyncedMission_ResetsIsSyncedDuringTransferAndRestoresAfterCompletion()
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource();
        _server.AddItems([new ServerMissionItem { Seq = 0 }, new ServerMissionItem { Seq = 1 }]);
        await _client.Download(cancel.Token);

        var syncedTransitions = new List<bool>();
        var syncedAtRequests = new List<bool>();
        var syncedAtProgress = new List<bool>();
        using var syncedSub = _client.IsSynced.Subscribe(v => syncedTransitions.Add(v));
        using var requestSub = _client.Base.OnMissionRequest.Synchronize()
            .Subscribe(_ => syncedAtRequests.Add(_client.IsSynced.CurrentValue));

        // Act
        await _client.Upload(
            cancel.Token,
            _ => syncedAtProgress.Add(_client.IsSynced.CurrentValue)
        );

        // Assert
        Assert.Equal([true, false, true], syncedTransitions);
        Assert.Equal([false, false], syncedAtRequests);
        Assert.NotEmpty(syncedAtProgress);
        Assert.All(syncedAtProgress, synced => Assert.False(synced));
        Assert.True(_client.IsSynced.CurrentValue);
    }

    [Fact]
    public async Task ClearRemote_SyncedMission_ResetsIsSyncedBeforeCollectionChangesAndRestoresAfterCompletion()
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource();
        _server.AddItems([new ServerMissionItem { Seq = 0 }, new ServerMissionItem { Seq = 1 }]);
        await _client.Download(cancel.Token);

        var syncedTransitions = new List<bool>();
        var syncedAtChange = new List<bool>();
        using var syncedSub = _client.IsSynced.Subscribe(v => syncedTransitions.Add(v));
        using var itemsSub = _client.MissionItems.ObserveChanged(cancel.Token)
            .Subscribe(_ => syncedAtChange.Add(_client.IsSynced.CurrentValue));

        // Act
        await _client.ClearRemote(cancel.Token);

        // Assert
        Assert.Equal([true, false, true], syncedTransitions);
        Assert.Equal([false], syncedAtChange);
        Assert.Empty(_client.MissionItems);
        Assert.True(_client.IsSynced.CurrentValue);
    }

    [Fact]
    public async Task Remove_SyncedMission_ResetsIsSyncedBeforeCollectionChanges()
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource();
        _server.AddItems([new ServerMissionItem { Seq = 0 }, new ServerMissionItem { Seq = 1 }]);
        await _client.Download(cancel.Token);
        var syncedBefore = _client.IsSynced.CurrentValue;
        var syncedAtChange = new List<bool>();
        using var sub = _client.MissionItems.ObserveChanged(cancel.Token)
            .Subscribe(_ => syncedAtChange.Add(_client.IsSynced.CurrentValue));

        // Act
        _client.Remove(0);

        // Assert
        Assert.True(syncedBefore);
        Assert.Equal([false], syncedAtChange);
        Assert.False(_client.IsSynced.CurrentValue);
    }

    [Fact]
    public async Task ClearLocal_SyncedMission_ResetsIsSyncedBeforeCollectionChanges()
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource();
        _server.AddItems([new ServerMissionItem { Seq = 0 }, new ServerMissionItem { Seq = 1 }]);
        await _client.Download(cancel.Token);
        var syncedBefore = _client.IsSynced.CurrentValue;
        var syncedAtChange = new List<bool>();
        using var sub = _client.MissionItems.ObserveChanged(cancel.Token)
            .Subscribe(_ => syncedAtChange.Add(_client.IsSynced.CurrentValue));

        // Act
        _client.ClearLocal();

        // Assert
        Assert.True(syncedBefore);
        Assert.Equal([false], syncedAtChange);
        Assert.False(_client.IsSynced.CurrentValue);
    }

    [Fact]
    public async Task EditMissionItem_SyncedMission_ResetsIsSynced()
    {
        // Arrange
        using var cancel = CreateTimeoutTokenSource();
        _server.AddItems([new ServerMissionItem { Seq = 0 }, new ServerMissionItem { Seq = 1 }]);
        await _client.Download(cancel.Token);
        var syncedTransitions = new List<bool>();
        using var syncedSub = _client.IsSynced.Subscribe(v => syncedTransitions.Add(v));

        // Act
        _client.MissionItems[0].Param1.Value = 42f;

        // Assert
        Assert.Equal([true, false], syncedTransitions);
        Assert.False(_client.IsSynced.CurrentValue);
    }

    private static CancellationTokenSource CreateTimeoutTokenSource(int seconds = 5)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(
            Xunit.TestContext.Current.CancellationToken
        );
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));
        return cts;
    }
    
    protected override MissionServerEx CreateServer(MavlinkIdentity identity, IMavlinkContext core)
    {
        var statusTextServer = new StatusTextServer(identity, _statusTextServerConfig, core);
        var server = new MissionServer(identity, core);
        var cmd = new CommandServer(identity, core);
        var cmdEx = new CommandLongServerEx(cmd);
        return new MissionServerEx(server, statusTextServer, cmdEx);
    }

    protected override MissionClientEx CreateClient(MavlinkClientIdentity identity, IMavlinkContext core)
    {
        var client = new MissionClient(identity, _clientConfig, core);
        var cmd = new CommandClient(identity, _clientCommandConfig, core);
        return new MissionClientEx(client, cmd, _clientExConfig);
    }

    #region Utils

    private static bool IsEqual(ServerMissionItem? serverItem, MissionItem? clientItem)
    {
        if (serverItem is null && clientItem is null)
        {
            return true;
        }

        return (serverItem?.Autocontinue != 0).Equals(clientItem?.AutoContinue.Value)
               && serverItem?.Command == clientItem.Command.Value
               && serverItem.Seq == clientItem.Index
               && serverItem.Frame == clientItem.Frame.Value
               && serverItem.Param1.ApproximatelyEquals(clientItem.Param1.Value)
               && serverItem.Param2.ApproximatelyEquals(clientItem.Param2.Value)
               && serverItem.Param3.ApproximatelyEquals(clientItem.Param3.Value)
               && serverItem.Param4.ApproximatelyEquals(clientItem.Param4.Value)
               && MavlinkTypesHelper.LatLonFromInt32E7ToDegDouble(serverItem.X)
                   .ApproximatelyEquals(clientItem.Location.Value.Latitude)
               && MavlinkTypesHelper.LatLonFromInt32E7ToDegDouble(serverItem.Y)
                   .ApproximatelyEquals(clientItem.Location.Value.Longitude)
               && ((double)serverItem.Z).ApproximatelyEquals(clientItem.Location.Value.Altitude)
               && serverItem.MissionType == clientItem.MissionType.Value;
    }

    #endregion
}
