using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Asv.Mavlink.Common;
using ObservableCollections;
using R3;

namespace Asv.Mavlink;

public abstract class MissionProgressClient : MavlinkMicroserviceClient, IMissionProgressClient
{
    private const byte MissionModeSuspended = 2;

    private readonly IMissionClientEx _missionClient;
    private readonly IMissionStatusClient _missionStatusClient;
    private readonly IPositionClientEx _positionClient;
    private readonly IGnssClientEx _gnssClient;
    private readonly IModeClient _modeClient;
    private readonly ICustomMode _missionMode;
    private readonly IMissionRouteProgressCalculator _routeCalculator;
    private readonly ReactiveProperty<MissionProgressState?> _state = new(null);
    private readonly ReactiveProperty<MissionItemProgressState?> _itemState = new(null);
    private readonly SerialDisposable _subscription = new();
    private readonly Lock _gate = new();
    private readonly HashSet<ushort> _reachedInCurrentRun = [];

    private MissionSnapshot? _missionSnapshot;
    private MissionCurrentPayload? _currentPacket;
    private double _maxPassedDistanceMeters;
    private bool _awaitingFreshPositionAfterTransition;
    private bool _dirty;
    private bool _isPublishing;

    protected MissionProgressClient(
        IMissionClientEx missionClient,
        IMissionStatusClient missionStatusClient,
        IPositionClientEx positionClient,
        IGnssClientEx gnssClient,
        IModeClient modeClient,
        ICustomMode missionMode,
        IMissionRouteProgressCalculator routeCalculator
    )
        : base(
            MissionHelper.ProgressMicroserviceName,
            (missionClient ?? throw new ArgumentNullException(nameof(missionClient))).Identity,
            missionClient.Core
        )
    {
        ArgumentNullException.ThrowIfNull(missionStatusClient);
        ArgumentNullException.ThrowIfNull(positionClient);
        ArgumentNullException.ThrowIfNull(gnssClient);
        ArgumentNullException.ThrowIfNull(modeClient);
        ArgumentNullException.ThrowIfNull(missionMode);
        ArgumentNullException.ThrowIfNull(routeCalculator);

        _missionClient = missionClient;
        _missionStatusClient = missionStatusClient;
        _positionClient = positionClient;
        _gnssClient = gnssClient;
        _modeClient = modeClient;
        _missionMode = missionMode;
        _routeCalculator = routeCalculator;
    }

    public ReadOnlyReactiveProperty<MissionProgressState?> State => _state;
    public ReadOnlyReactiveProperty<MissionItemProgressState?> ItemState => _itemState;

    protected override async Task InternalInit(CancellationToken cancel)
    {
        await base.InternalInit(cancel).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        var d = Disposable.CreateBuilder();
        _missionClient.MissionItems
            .ObserveChanged()
            .Subscribe(_ => OnMissionChanged(invalidateCurrentPacket: true))
            .AddTo(ref d);
        _positionClient.Current
            .Skip(1)
            .Subscribe(_ => Publish(OnPositionChangedLocked))
            .AddTo(ref d);
        _positionClient.IsArmed
            .Skip(1)
            .Subscribe(isArmed => Publish(() => OnArmedChangedLocked(isArmed)))
            .AddTo(ref d);
        _gnssClient.Main.GroundVelocity.Skip(1).Subscribe(_ => Publish()).AddTo(ref d);
        _modeClient.CurrentMode
            .Skip(1)
            .Subscribe(mode => Publish(() => OnModeChangedLocked(mode)))
            .AddTo(ref d);

        _missionClient.IsSynced
            .Subscribe(isSynced => OnMissionChanged(invalidateCurrentPacket: !isSynced))
            .AddTo(ref d);
        _missionStatusClient.RawMissionCurrent
            .Subscribe(packet => Publish(() => OnMissionCurrentLocked(packet)))
            .AddTo(ref d);
        _missionStatusClient.OnMissionReached
            .Subscribe(seq => Publish(() => RecordReachedLocked(seq)))
            .AddTo(ref d);

        _subscription.Disposable = d.Build();
    }

    protected virtual bool IsMatchingMissionTotal(ushort total, int localItemCount)
    {
        if (total == 0)
        {
            return true;
        }

        if (total == ushort.MaxValue)
        {
            return false;
        }

        return total == localItemCount;
    }

    protected virtual bool IsExecutableItem(MissionItem item) => true;

    private void OnMissionChanged(bool invalidateCurrentPacket)
    {
        bool shouldDrain;
        lock (_missionClient.MissionItems.SyncRoot)
        {
            var snapshot = CaptureSnapshotUnderSyncRoot();

            lock (_gate)
            {
                if (IsDisposed)
                {
                    return;
                }

                if (
                    snapshot is null
                    && _missionSnapshot is null
                    && _currentPacket is null
                    && _reachedInCurrentRun.Count == 0
                    && _maxPassedDistanceMeters == 0.0
                    && !_awaitingFreshPositionAfterTransition
                )
                {
                    return;
                }

                if (invalidateCurrentPacket || snapshot is null)
                {
                    _currentPacket = null;
                    ResetRunProgressLocked();
                }

                _missionSnapshot = snapshot;
                shouldDrain = MarkDirtyLocked();
            }
        }

        if (shouldDrain)
        {
            DrainPublish();
        }
    }

    private MissionSnapshot? CaptureSnapshotUnderSyncRoot()
    {
        if (!_missionClient.IsSynced.CurrentValue || _missionClient.MissionItems.Count == 0)
        {
            return null;
        }

        var items = _missionClient.MissionItems;
        var itemCount = items.Count;
        var minIndex = ushort.MaxValue;
        var maxIndex = ushort.MinValue;
        var lastExecutableIndex = ushort.MinValue;
        var builder = ImmutableArray.CreateBuilder<MissionRouteItem>(itemCount);

        for (var i = 0; i < itemCount; i++)
        {
            var item = items[i];
            var index = item.Index;
            minIndex = Math.Min(minIndex, index);
            maxIndex = Math.Max(maxIndex, index);
            if (!IsExecutableItem(item))
            {
                continue;
            }

            lastExecutableIndex = Math.Max(lastExecutableIndex, index);
            builder.Add(
                new MissionRouteItem(index, item.Command.CurrentValue, item.Location.CurrentValue)
                {
                    Frame = item.Frame.CurrentValue,
                    Param1 = item.Param1.CurrentValue,
                    Param2 = item.Param2.CurrentValue,
                    Param3 = item.Param3.CurrentValue,
                    Param4 = item.Param4.CurrentValue,
                }
            );
        }

        if (builder.Count == 0)
        {
            return null;
        }

        var executableItems = builder.ToImmutable();
        var route = _routeCalculator.BuildRoute(executableItems);
        return new MissionSnapshot(
            itemCount,
            minIndex,
            maxIndex,
            executableItems,
            lastExecutableIndex,
            route
        );
    }

    private void Publish(Func<bool>? mutate = null)
    {
        bool shouldDrain;
        lock (_gate)
        {
            if (IsDisposed || mutate?.Invoke() == false)
            {
                return;
            }

            shouldDrain = MarkDirtyLocked();
        }

        if (shouldDrain)
        {
            DrainPublish();
        }
    }

    private bool MarkDirtyLocked()
    {
        _dirty = true;
        if (_isPublishing)
        {
            return false;
        }

        _isPublishing = true;
        return true;
    }

    private void DrainPublish()
    {
        try
        {
            while (true)
            {
                (MissionProgressState? Route, MissionItemProgressState? Items) next;
                lock (_gate)
                {
                    if (IsDisposed || !_dirty)
                    {
                        _isPublishing = false;
                        return;
                    }

                    _dirty = false;
                    next = CalculateSnapshotLocked();
                }

                _state.Value = next.Route;
                if (!IsDisposed)
                {
                    _itemState.Value = next.Items;
                }
            }
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _isPublishing = false;
            }

            if (ex is not ObjectDisposedException || !IsDisposed)
            {
                throw;
            }
        }
    }

    private bool OnMissionCurrentLocked(MissionCurrentPayload? packet)
    {
        if (packet is null || !_missionClient.IsSynced.CurrentValue)
        {
            _currentPacket = null;
            ResetRunProgressLocked();
            return true;
        }

        if (
            packet.MissionState == MissionState.MissionStateNoMission
            || packet.Total == ushort.MaxValue
        )
        {
            _missionSnapshot = null;
        }

        var previous = _currentPacket;
        _currentPacket = packet;

        if (ShouldResetReached(previous, packet))
        {
            ResetRunProgressLocked();
        }
        else if (
            previous is not null
            && packet.Seq > previous.Seq
            && GetActiveMissionCurrentLocked() is not null
            && _missionSnapshot is { } snapshot
            && IsMatchingMissionTotal(packet.Total, snapshot.ItemCount)
            && IsTrackableMissionCurrent(previous)
            && IsMatchingMissionTotal(previous.Total, snapshot.ItemCount)
        )
        {
            _awaitingFreshPositionAfterTransition = true;
        }

        return true;
    }

    private bool RecordReachedLocked(ushort seq)
    {
        if (
            GetActiveMissionCurrentLocked() is not { } current
            || current.MissionState == MissionState.MissionStateComplete
            || _missionSnapshot is not { } snapshot
            || !IsMatchingMissionTotal(current.Total, snapshot.ItemCount)
            || seq < snapshot.MinIndex
            || seq > snapshot.MaxIndex
        )
        {
            return false;
        }

        if (seq > current.Seq && !_reachedInCurrentRun.Any(r => r >= current.Seq))
        {
            return false;
        }

        if (!_reachedInCurrentRun.Add(seq))
        {
            return false;
        }

        if (seq >= current.Seq)
        {
            _awaitingFreshPositionAfterTransition = true;
        }

        return true;
    }

    private bool OnPositionChangedLocked()
    {
        if (
            GetActiveMissionCurrentLocked() is { } current
            && _missionSnapshot is { } snapshot
            && IsMatchingMissionTotal(current.Total, snapshot.ItemCount)
        )
        {
            _awaitingFreshPositionAfterTransition = false;
        }

        return true;
    }

    private bool OnArmedChangedLocked(bool isArmed)
    {
        if (!isArmed && _currentPacket?.MissionState != MissionState.MissionStateComplete)
        {
            ResetRunProgressLocked();
        }

        return true;
    }

    private bool OnModeChangedLocked(ICustomMode mode)
    {
        if (!IsInMissionMode(mode))
        {
            ResetRunProgressLocked();
        }

        return true;
    }

    private void ResetRunProgressLocked()
    {
        _reachedInCurrentRun.Clear();
        _maxPassedDistanceMeters = 0.0;
        _awaitingFreshPositionAfterTransition = false;
    }

    private (MissionProgressState? Route, MissionItemProgressState? Items) CalculateSnapshotLocked()
    {
        if (
            GetActiveMissionCurrentLocked() is not { } current
            || _missionSnapshot is not { } snapshot
            || !IsMatchingMissionTotal(current.Total, snapshot.ItemCount)
        )
        {
            return (null, null);
        }

        return (
            CalculateRouteStateLocked(current, snapshot),
            CalculateItemStateLocked(current, snapshot)
        );
    }

    private MissionCurrentPayload? GetActiveMissionCurrentLocked() =>
        IsInMissionMode(_modeClient.CurrentMode.CurrentValue)
        && _missionClient.IsSynced.CurrentValue
        && _currentPacket is { } current
        && IsTrackableMissionCurrent(current)
        && (
            current.MissionState == MissionState.MissionStateComplete
            || _positionClient.IsArmed.CurrentValue
        )
            ? current
            : null;

    private MissionProgressState? CalculateRouteStateLocked(
        MissionCurrentPayload rawCurrent,
        MissionSnapshot snapshot
    )
    {
        if (snapshot.Route is not { } route)
        {
            return null;
        }

        var result = _routeCalculator.Calculate(
            new MissionRouteProgressInput(
                route,
                _positionClient.Current.CurrentValue,
                rawCurrent.Seq,
                _reachedInCurrentRun,
                rawCurrent.MissionState == MissionState.MissionStateComplete,
                snapshot.MinIndex,
                snapshot.MaxIndex
            )
        );
        if (result is not { } progress)
        {
            return null;
        }

        return BuildStateLocked(
            route.TotalDistanceMeters,
            progress.PassedDistanceMeters,
            progress.RemainingDistanceMeters,
            progress.ConfirmedPassedDistanceMeters
        );
    }

    private MissionItemProgressState? CalculateItemStateLocked(
        MissionCurrentPayload rawCurrent,
        MissionSnapshot snapshot
    )
    {
        var totalItems = snapshot.ExecutableItems.Length;
        if (rawCurrent.MissionState == MissionState.MissionStateComplete)
        {
            return new MissionItemProgressState(
                totalItems,
                totalItems,
                MissionExecutionStatus.Complete,
                null
            );
        }

        var currentIndex = rawCurrent.Seq;
        if (!IsValidItemCurrentIndex(snapshot, currentIndex, _reachedInCurrentRun))
        {
            return null;
        }

        var completedItems = 0;
        MissionCurrentItem? currentItem = null;
        foreach (var item in snapshot.ExecutableItems)
        {
            if (item.Index < currentIndex)
            {
                completedItems++;
            }
            else if (item.Index == currentIndex)
            {
                currentItem = new MissionCurrentItem(item.Index, item.Command);
            }
        }

        if (currentItem.HasValue && _reachedInCurrentRun.Contains(currentIndex))
        {
            completedItems++;
        }

        var isCompletedByLegacyReached =
            rawCurrent.MissionState == MissionState.MissionStateUnknown
            && completedItems >= totalItems;
        var status = isCompletedByLegacyReached
            ? MissionExecutionStatus.Complete
            : MapExecutionStatus(rawCurrent.MissionState);

        return new MissionItemProgressState(
            completedItems,
            totalItems,
            status,
            isCompletedByLegacyReached ? null : currentItem
        );
    }

    private MissionProgressState BuildStateLocked(
        double missionDistanceMeters,
        double passedDistanceMeters,
        double remainingDistanceMeters,
        double confirmedPassedDistanceMeters
    )
    {
        var rawPassedMeters = _awaitingFreshPositionAfterTransition
            ? confirmedPassedDistanceMeters
            : passedDistanceMeters;
        var clampedPassedMeters = Math.Clamp(rawPassedMeters, 0.0, missionDistanceMeters);
        if (clampedPassedMeters > _maxPassedDistanceMeters)
        {
            _maxPassedDistanceMeters = clampedPassedMeters;
        }

        var passedMeters = Math.Min(_maxPassedDistanceMeters, missionDistanceMeters);
        var progress = Math.Clamp(passedMeters / missionDistanceMeters, 0.0, 1.0);

        return new MissionProgressState(
            progress,
            missionDistanceMeters / 1000.0,
            passedMeters / 1000.0,
            remainingDistanceMeters / 1000.0,
            CalculateRemainingTime(remainingDistanceMeters)
        );
    }

    private double CalculateRemainingTime(double remainingDistance)
    {
        if (remainingDistance <= 0.0)
        {
            return 0.0;
        }

        var speed = _gnssClient.Main.GroundVelocity.CurrentValue;
        if (!double.IsFinite(speed) || speed <= 0.0)
        {
            return double.NaN;
        }

        var eta = remainingDistance / speed;
        return double.IsFinite(eta) ? eta : double.NaN;
    }

    private bool IsInMissionMode(ICustomMode mode) => Equals(mode, _missionMode);

    private static bool IsTrackableMissionCurrent(MissionCurrentPayload packet) =>
        packet.MissionMode != MissionModeSuspended
        && packet.MissionState
            is MissionState.MissionStateActive
                or MissionState.MissionStatePaused
                or MissionState.MissionStateUnknown
                or MissionState.MissionStateComplete;

    private static bool ShouldResetReached(
        MissionCurrentPayload? previous,
        MissionCurrentPayload current
    ) =>
        !IsTrackableMissionCurrent(current)
        || current.Total == ushort.MaxValue
        || (
            previous is not null
            && (
                current.Seq < previous.Seq
                || (
                    previous.MissionState == MissionState.MissionStateComplete
                    && current.MissionState != MissionState.MissionStateComplete
                )
            )
        );

    private static bool IsValidItemCurrentIndex(
        MissionSnapshot snapshot,
        ushort currentIndex,
        HashSet<ushort> reachedIndices
    ) =>
        (currentIndex >= snapshot.MinIndex && currentIndex <= snapshot.MaxIndex)
        || (
            currentIndex == snapshot.MaxIndex + 1
            && reachedIndices.Contains(snapshot.LastExecutableIndex)
        );

    private static MissionExecutionStatus MapExecutionStatus(MissionState state) =>
        state switch
        {
            MissionState.MissionStateActive => MissionExecutionStatus.Active,
            MissionState.MissionStatePaused => MissionExecutionStatus.Paused,
            _ => MissionExecutionStatus.Unknown,
        };

    #region Dispose

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _subscription.Dispose();
            _state.Dispose();
            _itemState.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        _subscription.Dispose();
        _state.Dispose();
        _itemState.Dispose();
        await base.DisposeAsyncCore().ConfigureAwait(false);
    }

    #endregion

    private sealed record MissionSnapshot(
        int ItemCount,
        ushort MinIndex,
        ushort MaxIndex,
        ImmutableArray<MissionRouteItem> ExecutableItems,
        ushort LastExecutableIndex,
        MissionRoute? Route
    );
}
