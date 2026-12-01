# Mission progress client

To track a vehicle's mission progress, request [IMissionProgressClient](#imissionprogressclient) from the device
instance. [Implementations](#implementations) aggregate [MissionsClientEx](MissionsClientEx.md),
[IMissionStatusClient](MissionsClient.md#imissionstatusclient), [Position](Position.md), [Gnss](Gnss.md), and
[Mode](Mode.md) microservices and publish two reactive snapshots: route-distance progress via `State` and
item-based progress via `ItemState`.

The Mission Progress microservice is only registered for supported vehicle devices (payload devices such as SDR do not expose it).

The device initializes the client automatically. If you construct it directly, call `await missionProgress.Init(cancel)` before use.

```C#
var missionProgress = device.GetMicroservice<IMissionProgressClient>()
    ?? throw new Exception("MissionProgressClient not found");
var mission = device.GetMicroservice<IMissionClientEx>()
    ?? throw new Exception("MissionClientEx not found");
// Initial download when no local mission edits are pending
if (!mission.IsSynced.CurrentValue)
{
    await mission.Download(cancel);
}

using var routeSub = missionProgress.State.Subscribe(state =>
{
    if (state is null)
    {
        Console.WriteLine("Route progress unavailable");
        return;
    }

    Console.WriteLine(
        $"Progress: {state.Progress:P1}, Remaining: {state.RemainingDistance:F3} km, ETA: {state.RemainingTime:F0} s"
    );
});

using var itemSub = missionProgress.ItemState.Subscribe(itemState =>
{
    if (itemState is null)
    {
        Console.WriteLine("Item progress unavailable");
        return;
    }

    Console.WriteLine(
        $"Items: {itemState.CompletedItems}/{itemState.TotalItems}, Status: {itemState.Status}, Current: {itemState.CurrentItem?.Command}"
    );
});
```

## Execution preconditions

`MissionProgressClient` enforces a shared set of execution preconditions before publishing either `State` or
`ItemState`. Both properties publish `null` whenever any of the following conditions is not met:

- The vehicle is in the platform mission mode (`Auto` on ArduPilot, `Mission` on PX4).
- The mission is synchronized (`IMissionClientEx.IsSynced == true`) and contains at least one executable item.
- A fresh `MISSION_CURRENT` packet has arrived after the latest mission synchronization.
- The vehicle is armed (`IPositionClientEx.IsArmed == true`), unless `MISSION_CURRENT.mission_state` explicitly reports
  `MissionStateComplete`.
- `MISSION_CURRENT` does not report `MissionStateNoMission`, `MissionStateNotStarted`, suspended mode
  (`mission_mode == 2`), `total == ushort.MaxValue`, or a `Total` count that mismatches the synced mission.

Receiving `MissionStateNoMission` or `total == ushort.MaxValue` invalidates the cached mission snapshot, so both `State`
and `ItemState` continue returning `null` on subsequent `MISSION_CURRENT` packets until the mission is resynchronized.

## How route progress is calculated

On each mission synchronization, `MissionProgressClient` captures an immutable snapshot of executable items
(`MissionRouteItem`) and calls `IMissionRouteProgressCalculator.BuildRoute` once to precompute the route. When
telemetry updates arrive and the [execution preconditions](#execution-preconditions) hold, `MissionProgressClient`
delegates distance calculation to `IMissionRouteProgressCalculator.Calculate`, clamps `PassedDistance` to
`[0, MissionDistance]` and latches its highest value within the current run (after advancing to a new waypoint, using
`ConfirmedPassedDistanceMeters` until the next fresh position update arrives so stale GPS cannot cause a spike; reset
on mission change, mode exit, disarm before completion, rewind/restart, or `MissionStateNoMission` /
`ushort.MaxValue`), computes `Progress` in `[0, 1]`, converts distances from meters to kilometers, and computes
`RemainingTime` from `IGnssClientEx.Main.GroundVelocity`.

### Default calculator (HorizontalMissionRouteProgressCalculator)

Built-in vehicle devices configure `MissionProgressClient` with
[HorizontalMissionRouteProgressCalculator.Instance](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Missions/Client/Ex/Progress/HorizontalMissionRouteProgressCalculator.cs),
which selects supported navigation items with valid geographic coordinates (finite latitude in `[-90, 90]` and longitude
in `[-180, 180]`, excluding `(0, 0)`) in mission sequence order and sums the horizontal (2D) distances between
consecutive points. Coordinates are assumed to be in global geographic frames (local coordinate frames are not
supported). The actual flight path may differ because the vehicle can round corners or circle a point.

Supported navigation commands: `MavCmdNavWaypoint`, `MavCmdNavSplineWaypoint`, `MavCmdNavLoiterUnlim`,
`MavCmdNavLoiterTurns`, `MavCmdNavLoiterTime`, `MavCmdNavLoiterToAlt`, `MavCmdNavTakeoff`, `MavCmdNavVtolTakeoff`,
`MavCmdNavLand`, `MavCmdNavVtolLand`, and `MavCmdNavPayloadPlace`.

The route starts at the first included executable point (on ArduPilot, `Seq 0` / Home is excluded from executable items).
The approach from the vehicle's current position to that first point contributes to `RemainingDistance` but falls outside
`MissionDistance`. Progress stays at zero during that approach. If `MISSION_ITEM_REACHED` has already been observed for
the active navigable waypoint before `MISSION_CURRENT` advances, the calculator immediately advances to the next
unreached navigable waypoint (or reports 100% if no unreached navigable waypoints remain).

> Return to Launch (RTL) adds no distance, even when Home is known. For example, after three 200 m legs, `State`
> reports 600 m covered and 100% progress while the vehicle is still returning home. Meanwhile, `ItemState` continues
> to report the trailing RTL command as `Active` until the mission completes (`Complete`).
> {style="note"}

`HorizontalMissionRouteProgressCalculator` returns `null` (causing `State` to be `null`, without affecting `ItemState`)
when:

- The mission has non-linear or branching control flow: contains `DO_JUMP`, `DO_JUMP_TAG`, or `DO_RALLY_LAND`,
  defines multiple `DO_LAND_START` landing sequences, or places navigable waypoints after `NAV_RETURN_TO_LAUNCH` or
  `NAV_LOITER_UNLIM`.
- Fewer than two supported navigable waypoints have valid coordinates, or the total route distance is not positive.
- The vehicle's current geographic position is invalid.
- `MISSION_CURRENT.seq` is outside `[MissionMinIndex, MissionMaxIndex]`, except when `MissionStateComplete` is reported
  explicitly or `Seq == MissionMaxIndex + 1` after a `MISSION_ITEM_REACHED` at or beyond the last navigable waypoint has
  been observed.

## How item progress is calculated

`ItemState` is computed directly by `MissionProgressClient` across all executable mission items (navigation, `DO_*`, and
`CONDITION_*` commands) in sequence order, independently of `IMissionRouteProgressCalculator`, GPS position, or ground
speed.

- On ArduPilot (`ArduMissionProgressClient`), `Seq 0` (Home) is excluded from executable items. On PX4 and the base
  implementation, all mission items starting at `Seq 0` are executable.
- `CompletedItems` counts executable items progressed past by sequence order (`Index < MISSION_CURRENT.seq`), plus
  the current item once `MISSION_ITEM_REACHED` has been observed for it in the current run. Autopilots such as
  ArduPilot may skip intermediate `DO_*` or `CONDITION_*` commands when the surrounding navigation command completes
  early. When `MISSION_CURRENT.mission_state` reports `MissionStateComplete` (or all executable items are completed
  while the autopilot reports `MissionStateUnknown`), `CompletedItems == TotalItems`, `Status` is `Complete`, and
  `CurrentItem` is `null`. Explicit `Active` and `Paused` states from the autopilot are preserved until
  `MissionStateComplete` arrives.
- Unlike `State`, `ItemState` stays available for missions with `DO_JUMP` or `DO_JUMP_TAG`, zero horizontal distance,
  invalid GPS position, or a custom calculator returning `null`. When a jump or manual `MISSION_SET_CURRENT` moves
  `MISSION_CURRENT.seq` backward, `CompletedItems` rewinds accordingly and prior reach tracking is reset.
- Beyond the shared [execution preconditions](#execution-preconditions), `ItemState` returns `null` when
  `MISSION_CURRENT.seq` is outside `[MissionMinIndex, MissionMaxIndex]` unless `MissionStateComplete` is reported
  explicitly or `Seq == MissionMaxIndex + 1` after the last executable item has been reached. Because of that, after a
  trailing unreached non-navigable command such as RTL, `State` may still report `1.0` while `ItemState` is `null`.

## [IMissionProgressClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Missions/Client/Ex/Progress/IMissionProgressClient.cs)

Publishes route progress and item-based mission progress as the vehicle moves and mission telemetry changes.

| Property | Type | Description |
|----------|------|-------------|
| `State` | `ReadOnlyReactiveProperty<MissionProgressState?>` | Snapshot of route-distance progress, or `null` when unavailable. |
| `ItemState` | `ReadOnlyReactiveProperty<MissionItemProgressState?>` | Snapshot of executable-item progress, or `null` when unavailable. |

## [MissionProgressState](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Missions/Client/Ex/Progress/IMissionProgressClient.cs)

Immutable `sealed record` returned by `IMissionProgressClient.State`.

| Property | Type | Unit / Range | Description |
|----------|------|--------------|-------------|
| `Progress` | `double` | `0.0 .. 1.0` | Fraction of the route distance covered (`PassedDistance / MissionDistance`). |
| `MissionDistance` | `double` | kilometers | Total route length. |
| `PassedDistance` | `double` | kilometers | Distance covered along the route. |
| `RemainingDistance` | `double` | kilometers | Distance from the current position through the remaining waypoints to the end of the route. |
| `RemainingTime` | `double` | seconds | Estimated time remaining (`RemainingDistance * 1000 / IGnssClientEx.Main.GroundVelocity`), `0.0` when remaining distance is `0`, or `double.NaN` when ground velocity is zero/invalid or result overflows. |

## [MissionItemProgressState](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Missions/Client/Ex/Progress/IMissionProgressClient.cs)

Immutable `sealed record` returned by `IMissionProgressClient.ItemState`.

| Property | Type | Range / Values | Description |
|----------|------|----------------|-------------|
| `CompletedItems` | `int` | `0 .. TotalItems` | Number of executable mission items progressed past by sequence order (or reached at the current index). |
| `TotalItems` | `int` | `> 0` | Total number of executable mission items. |
| `Status` | `MissionExecutionStatus` | `Unknown`, `Active`, `Paused`, `Complete` | High-level mission execution status. |
| `CurrentItem` | `MissionCurrentItem?` | `Seq`, `Command` or `null` | Currently executing mission item, or `null` when `Status` is `Complete` or `MISSION_CURRENT.seq` does not match an executable item. |

### `MissionCurrentItem`

| Property | Type | Description |
|----------|------|-------------|
| `Seq` | `ushort` | MAVLink sequence number of the mission item. |
| `Command` | `MavCmd` | MAVLink command of the mission item. |

## [IMissionRouteProgressCalculator](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Missions/Client/Ex/Progress/IMissionRouteProgressCalculator.cs)

Strategy interface passed to `MissionProgressClient` through its constructor to build a route from synced executable
items and compute route progress. Supplying a custom calculator allows replacing the route distance algorithm without
overriding `MissionProgressClient` or affecting `ItemState`.

| Method | Return Type | Description |
|--------|-------------|-------------|
| `BuildRoute(ImmutableArray<MissionRouteItem> executableItems)` | `MissionRoute?` | Precomputes an immutable route once per mission synchronization from the snapshot's executable items, or returns `null` when unavailable. |
| `Calculate(MissionRouteProgressInput input)` | `MissionRouteProgress?` | Computes covered and remaining distances in meters from the precomputed route, current vehicle position, `MISSION_CURRENT.seq`, reached indices, completion flag, and mission index bounds. |

### `IMissionRouteProgressCalculator.BuildRoute`

| Parameter | Type | Description |
|-----------|------|-------------|
| `executableItems` | `ImmutableArray<MissionRouteItem>` | Immutable snapshot of executable mission items captured during synchronization. |

### `IMissionRouteProgressCalculator.Calculate`

| Parameter | Type | Description |
|-----------|------|-------------|
| `input` | `MissionRouteProgressInput` | Precomputed route, current vehicle position, mission sequence state, reached indices, and mission index bounds. |

### `MissionRouteItem`

Immutable `readonly record struct` representing a snapshot of an executable mission item.

| Property | Type | Description |
|----------|------|-------------|
| `Index` | `ushort` | MAVLink sequence number of the mission item. |
| `Command` | `MavCmd` | MAVLink command of the mission item. |
| `Location` | `GeoPoint` | Geographic target location of the mission item. |
| `Frame` | `MavFrame` | MAVLink coordinate frame of the mission item. |
| `Param1` | `float` | MAVLink `param1` value of the mission item. |
| `Param2` | `float` | MAVLink `param2` value of the mission item. |
| `Param3` | `float` | MAVLink `param3` value of the mission item. |
| `Param4` | `float` | MAVLink `param4` value of the mission item. |

### `MissionRoute`

Immutable precomputed route returned by `BuildRoute`. May be subclassed by custom calculators to attach additional
precomputed geometry.

| Property | Type | Description |
|----------|------|-------------|
| `Waypoints` | `ImmutableArray<MissionRouteItem>` | Navigable waypoints ordered by sequence number. |
| `TotalDistanceMeters` | `double` | Total route length in meters (strictly positive and finite). |

### `MissionRouteProgressInput`

Immutable `readonly record struct` passed to `Calculate`.

| Property | Type | Description |
|----------|------|-------------|
| `Route` | `MissionRoute` | Precomputed route returned by `BuildRoute`. |
| `CurrentPosition` | `GeoPoint` | Current geographic position of the vehicle. |
| `CurrentIndex` | `ushort` | Current mission sequence number from `MISSION_CURRENT`. |
| `ReachedIndices` | `IReadOnlySet<ushort>` | Read-only set of sequence numbers reached during the current run. |
| `IsCompletedByState` | `bool` | `true` when the autopilot explicitly reports `MissionStateComplete`. |
| `MissionMinIndex` | `ushort` | Minimum sequence number present in the synced mission. |
| `MissionMaxIndex` | `ushort` | Maximum sequence number present in the synced mission. |

### `MissionRouteProgress`

Immutable `readonly record struct` returned by `Calculate`.

| Property | Type | Description |
|----------|------|-------------|
| `PassedDistanceMeters` | `double` | Distance covered along the route in meters. |
| `RemainingDistanceMeters` | `double` | Distance remaining to the end of the route in meters. |
| `ConfirmedPassedDistanceMeters` | `double` | Distance of completed route legs confirmed solely by mission progress (for example, `0` before any leg is completed or the total route distance once complete). |

Implementations of `IMissionRouteProgressCalculator` must be pure and non-blocking: `BuildRoute` and `Calculate` may
execute while synchronization locks are held, so they must operate solely on their inputs without accessing
`IMissionClientEx.MissionItems` or re-entering `MissionProgressClient`.

## Implementations

Different vehicle types provide their own implementations derived from
[MissionProgressClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Missions/Client/Ex/Progress/MissionProgressClient.cs):

- [ArduMissionProgressClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Devices/Client/Vehicles/Ardu/Microservices/ArduMissionProgressClient.cs) — ArduPilot base class handling ArduPilot-specific `MISSION_CURRENT.total` accounting (`items.Count - 1`) and excluding Home (`Seq 0`) from executable items (for both `State` and `ItemState`):
  - [ArduCopterMissionProgressClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Devices/Client/Vehicles/Ardu/Copter/Microservices/ArduCopterMissionProgressClient.cs) — active in `ArduCopterMode.Auto`.
  - [ArduPlaneMissionProgressClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Devices/Client/Vehicles/Ardu/Plane/Microservices/ArduPlaneMissionProgressClient.cs) — active in `ArduPlaneMode.Auto` for both `ArduPlane` and `ArduQuadPlane`.
- [Px4CopterMissionProgressClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Devices/Client/Vehicles/Px4/Copter/Px4CopterMissionProgressClient.cs) — active in `Px4Mode.Mission` using standard MAVLink `MISSION_CURRENT.total == items.Count` and all items starting at `Seq 0`.
