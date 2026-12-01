using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Asv.Common;
using Asv.Mavlink.Common;
using ObservableCollections;
using R3;

namespace Asv.Mavlink;

public abstract class MissionProgressClient : MavlinkMicroserviceClient, IMissionProgressClient
{
    private const byte MissionModeSuspended = 2;
    private const double MetersPerKilometer = 1000.0;

    private readonly IMissionClientEx _missionClient;
    private readonly IMissionStatusClient _missionStatusClient;
    private readonly IPositionClientEx _positionClient;
    private readonly IGnssClientEx _gnssClient;
    private readonly IModeClient _modeClient;
    private readonly ICustomMode _missionMode;

    private ushort? _reachedInCurrentRun;
    private ushort? _lastActiveSeq;

    protected MissionProgressClient(
        IMissionClientEx missionClient,
        IMissionStatusClient missionStatusClient,
        IPositionClientEx positionClient,
        IGnssClientEx gnssClient,
        IModeClient modeClient,
        ICustomMode missionMode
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

        _missionClient = missionClient;
        _missionStatusClient = missionStatusClient;
        _positionClient = positionClient;
        _gnssClient = gnssClient;
        _modeClient = modeClient;
        _missionMode = missionMode;

        var initialCurrent = _missionStatusClient.RawMissionCurrent.CurrentValue;
        if (initialCurrent is not null && Equals(_modeClient.CurrentMode.CurrentValue, _missionMode))
        {
            _lastActiveSeq = initialCurrent.Seq;
        }

        State = Observable
            .Merge(
                _missionClient.IsSynced
                    .Skip(1)
                    .Select(synced => synced ? UpdateEvent.Recalculate : UpdateEvent.ResetRun),
                _missionClient.MissionItems.ObserveChanged().Select(_ => UpdateEvent.ResetRun),
                _missionStatusClient.RawMissionCurrent
                    .Skip(1)
                    .Select(_ => UpdateEvent.MissionCurrent),
                _missionStatusClient.OnMissionReached.Select(UpdateEvent.Reached),
                _positionClient.Current.Skip(1).Select(_ => UpdateEvent.Recalculate),
                _positionClient.IsArmed.Skip(1).Select(_ => UpdateEvent.Recalculate),
                _gnssClient.Main.GroundVelocity.Skip(1).Select(_ => UpdateEvent.Recalculate),
                _modeClient.CurrentMode
                    .Skip(1)
                    .Select(mode =>
                        IsInMissionMode(mode) ? UpdateEvent.Recalculate : UpdateEvent.ResetRun
                    )
            )
            .Synchronize()
            .Select(HandleUpdate)
            .ToReadOnlyReactiveProperty(CalculateState());
    }

    public ReadOnlyReactiveProperty<MissionProgressState?> State { get; }

    protected IMissionClientEx MissionClient => _missionClient;
    protected IMissionStatusClient MissionStatusClient => _missionStatusClient;
    protected IPositionClientEx PositionClient => _positionClient;
    protected IGnssClientEx GnssClient => _gnssClient;
    protected IModeClient ModeClient => _modeClient;

    protected virtual bool IsInMissionMode(ICustomMode mode) => Equals(mode, _missionMode);

    protected virtual bool TryGetActiveMissionCurrent(
        [NotNullWhen(true)] out MissionCurrentPayload? rawCurrent
    )
    {
        rawCurrent = null;

        if (!IsInMissionMode(_modeClient.CurrentMode.CurrentValue) || !_missionClient.IsSynced.CurrentValue)
        {
            return false;
        }

        var current = _missionStatusClient.RawMissionCurrent.CurrentValue;
        if (current is null || current.MissionMode == MissionModeSuspended)
        {
            return false;
        }

        switch (current.MissionState)
        {
            case MissionState.MissionStateNoMission:
            case MissionState.MissionStateNotStarted:
                return false;
            case MissionState.MissionStateComplete:
                rawCurrent = current;
                return true;
            case MissionState.MissionStateActive:
            case MissionState.MissionStatePaused:
            case MissionState.MissionStateUnknown:
                if (!_positionClient.IsArmed.CurrentValue)
                {
                    return false;
                }

                rawCurrent = current;
                return true;
            default:
                return false;
        }
    }

    protected virtual bool TryBuildRoute(
        out MissionItem[] items,
        out List<MissionItem> waypoints,
        out double missionDistance
    )
    {
        items = _missionClient.MissionItems.ToArray();
        if (items.Length == 0 || items.Any(IsJumpCommand))
        {
            waypoints = [];
            missionDistance = 0.0;
            return false;
        }

        waypoints = items.Where(IsNavigableWaypoint).OrderBy(x => x.Index).ToList();
        if (waypoints.Count < 2)
        {
            missionDistance = 0.0;
            return false;
        }

        missionDistance = SumPathDistance(waypoints, 0, waypoints.Count - 1);
        return double.IsFinite(missionDistance) && missionDistance > 0;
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

    protected virtual bool IsValidCurrentIndex(
        MissionItem[] items,
        ushort currentIndex,
        ushort? reachedIndex,
        ushort lastNavIndex
    )
    {
        var minIndex = ushort.MaxValue;
        var maxIndex = ushort.MinValue;
        foreach (var item in items)
        {
            if (item.Index < minIndex)
            {
                minIndex = item.Index;
            }

            if (item.Index > maxIndex)
            {
                maxIndex = item.Index;
            }
        }

        if (currentIndex == maxIndex + 1 && reachedIndex >= lastNavIndex)
        {
            return true;
        }

        return currentIndex >= minIndex && currentIndex <= maxIndex;
    }

    protected virtual bool IsNavigableWaypoint(MissionItem item)
    {
        if (!IsValidLocation(item.Location.Value))
        {
            return false;
        }

        return item.Command.Value switch
        {
            MavCmd.MavCmdNavWaypoint
            or MavCmd.MavCmdNavSplineWaypoint
            or MavCmd.MavCmdNavLoiterUnlim
            or MavCmd.MavCmdNavLoiterTurns
            or MavCmd.MavCmdNavLoiterTime
            or MavCmd.MavCmdNavLoiterToAlt
            or MavCmd.MavCmdNavContinueAndChangeAlt
            or MavCmd.MavCmdNavTakeoff
            or MavCmd.MavCmdNavVtolTakeoff
            or MavCmd.MavCmdNavLand
            or MavCmd.MavCmdNavVtolLand
            or MavCmd.MavCmdNavPayloadPlace => true,

            _ => false,
        };
    }

    protected virtual bool TryCalculateDistances(
        List<MissionItem> waypoints,
        GeoPoint currentPos,
        ushort currentIndex,
        ushort? reachedIndex,
        bool isCompletedByState,
        double missionDistance,
        out double passedDistance,
        out double remainingDistance
    )
    {
        var lastNavIndex = waypoints[^1].Index;
        var activeIdx = waypoints.FindIndex(x => x.Index >= currentIndex);
        if (
            isCompletedByState
            || activeIdx < 0
            || (currentIndex >= lastNavIndex && reachedIndex >= lastNavIndex)
        )
        {
            passedDistance = missionDistance;
            remainingDistance = 0.0;
            return true;
        }

        var toTarget = HorizontalDistance(currentPos, waypoints[activeIdx].Location.Value);
        if (!double.IsFinite(toTarget) || toTarget < 0)
        {
            passedDistance = 0.0;
            remainingDistance = 0.0;
            return false;
        }

        remainingDistance = toTarget + SumPathDistance(waypoints, activeIdx, waypoints.Count - 1);
        if (activeIdx == 0)
        {
            passedDistance = 0.0;
            return true;
        }

        var currentLeg = HorizontalDistance(
            waypoints[activeIdx - 1].Location.Value,
            waypoints[activeIdx].Location.Value
        );
        var legPassed = Math.Clamp(currentLeg - toTarget, 0.0, currentLeg);
        passedDistance = SumPathDistance(waypoints, 0, activeIdx - 1) + legPassed;
        return true;
    }

    protected virtual double CalculateRemainingTime(double remainingDistance)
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

    protected static double SumPathDistance(List<MissionItem> waypoints, int fromIdx, int toIdx)
    {
        var distance = 0.0;
        for (var i = fromIdx + 1; i <= toIdx; i++)
        {
            var segment = HorizontalDistance(
                waypoints[i - 1].Location.Value,
                waypoints[i].Location.Value
            );
            if (double.IsFinite(segment) && segment > 0)
            {
                distance += segment;
            }
        }

        return distance;
    }

    protected static double HorizontalDistance(GeoPoint from, GeoPoint to) =>
        GeoMath.Distance(from.Latitude, from.Longitude, to.Latitude, to.Longitude);

    protected static bool IsJumpCommand(MissionItem item) =>
        item.Command.Value is MavCmd.MavCmdDoJump or MavCmd.MavCmdDoJumpTag;

    protected static bool IsValidLocation(GeoPoint point) =>
        double.IsFinite(point.Latitude)
        && double.IsFinite(point.Longitude)
        && point.Latitude is >= -90.0 and <= 90.0
        && point.Longitude is >= -180.0 and <= 180.0
        && (point.Latitude != 0.0 || point.Longitude != 0.0);

    private MissionProgressState? HandleUpdate(UpdateEvent update)
    {
        switch (update.Kind)
        {
            case UpdateKind.ResetRun:
                _reachedInCurrentRun = null;
                _lastActiveSeq = null;
                break;
            case UpdateKind.MissionCurrent:
                UpdateRunTrackingFromMissionCurrent();
                break;
            case UpdateKind.Reached:
                if (IsInMissionMode(_modeClient.CurrentMode.CurrentValue) && _missionClient.IsSynced.CurrentValue)
                {
                    _reachedInCurrentRun = _reachedInCurrentRun.HasValue
                        ? Math.Max(_reachedInCurrentRun.Value, update.Seq)
                        : update.Seq;
                }
                break;
        }

        return CalculateState();
    }

    private void UpdateRunTrackingFromMissionCurrent()
    {
        var rawCurrent = _missionStatusClient.RawMissionCurrent.CurrentValue;
        if (
            rawCurrent is null
            || rawCurrent.MissionMode == MissionModeSuspended
            || rawCurrent.MissionState
                is MissionState.MissionStateNoMission
                    or MissionState.MissionStateNotStarted
        )
        {
            _reachedInCurrentRun = null;
            _lastActiveSeq = null;
            return;
        }

        if (_lastActiveSeq.HasValue && rawCurrent.Seq < _lastActiveSeq.Value)
        {
            _reachedInCurrentRun = null;
        }

        _lastActiveSeq = rawCurrent.Seq;
    }

    private MissionProgressState? CalculateState()
    {
        if (!TryGetActiveMissionCurrent(out var rawCurrent))
        {
            return null;
        }

        if (!TryBuildRoute(out var items, out var waypoints, out var missionDistance))
        {
            return null;
        }

        if (!IsMatchingMissionTotal(rawCurrent.Total, items.Length))
        {
            return null;
        }

        var currentPos = _positionClient.Current.CurrentValue;
        if (!IsValidLocation(currentPos))
        {
            return null;
        }

        var currentIndex = rawCurrent.Seq;
        var reachedIndex = _reachedInCurrentRun;
        var lastNavIndex = waypoints[^1].Index;
        var isCompletedByState = rawCurrent.MissionState == MissionState.MissionStateComplete;

        if (
            !isCompletedByState
            && !IsValidCurrentIndex(items, currentIndex, reachedIndex, lastNavIndex)
        )
        {
            return null;
        }

        if (
            !TryCalculateDistances(
                waypoints,
                currentPos,
                currentIndex,
                reachedIndex,
                isCompletedByState,
                missionDistance,
                out var passedDistance,
                out var remainingDistance
            )
        )
        {
            return null;
        }

        return BuildState(missionDistance, passedDistance, remainingDistance);
    }

    private MissionProgressState BuildState(
        double missionDistanceMeters,
        double passedDistanceMeters,
        double remainingDistanceMeters
    )
    {
        var clampedPassedMeters = Math.Clamp(passedDistanceMeters, 0.0, missionDistanceMeters);
        var progress = Math.Clamp(clampedPassedMeters / missionDistanceMeters, 0.0, 1.0);

        return new MissionProgressState(
            progress,
            missionDistanceMeters / MetersPerKilometer,
            clampedPassedMeters / MetersPerKilometer,
            remainingDistanceMeters / MetersPerKilometer,
            CalculateRemainingTime(remainingDistanceMeters)
        );
    }

    #region Dispose

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            State.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        State.Dispose();
        await base.DisposeAsyncCore().ConfigureAwait(false);
    }

    #endregion

    private enum UpdateKind
    {
        Recalculate,
        ResetRun,
        MissionCurrent,
        Reached,
    }

    private readonly record struct UpdateEvent(UpdateKind Kind, ushort Seq = 0)
    {
        public static readonly UpdateEvent Recalculate = new(UpdateKind.Recalculate);
        public static readonly UpdateEvent ResetRun = new(UpdateKind.ResetRun);
        public static readonly UpdateEvent MissionCurrent = new(UpdateKind.MissionCurrent);
        public static UpdateEvent Reached(ushort seq) => new(UpdateKind.Reached, seq);
    }
}
