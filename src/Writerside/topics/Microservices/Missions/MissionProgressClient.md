# Mission progress client

To track mission execution progress on a vehicle, request
[IMissionProgressClient](#imissionprogressclient) from the device instance.
[Implementations](#implementations) aggregate [MissionsClientEx](MissionsClientEx.md),
[IMissionStatusClient](MissionsClient.md#imissionstatusclient), [Position](Position.md),
[Gnss](Gnss.md), and [Mode](Mode.md) microservices and publish an atomic reactive
snapshot via `State`.

The Mission Progress microservice is only registered for supported vehicle devices
(payload devices such as SDR do not expose it).

You can get the mission progress client from a device:

```C#
var missionProgress = device.GetMicroservice<IMissionProgressClient>()
    ?? throw new Exception("MissionProgressClient not found");
```

Basic usage:

```C#
using var subscription = missionProgress.State.Subscribe(state =>
{
    if (state is null)
    {
        Console.WriteLine("Not executing a mission");
        return;
    }

    var s = state.Value;
    Console.WriteLine(
        $"Progress: {s.Progress:P1}, Remaining: {s.RemainingDistance:F3} km, ETA: {s.RemainingTime:F0} s"
    );
});
```

> All distances are horizontal (2D) and expressed in kilometers (same unit as
> `IMissionClientEx.AllMissionsDistance`) so mixed mission altitude frames (such as
> `MSL` Home and `RelativeAlt` waypoints) do not distort path length.
> For autopilots that do not include Home in the mission list (e.g., PX4), the approach leg
> before the first mission waypoint is not part of `MissionDistance`, so `Progress` remains
> `0.0` until the first waypoint is passed.
>
> `State` emits `null` when the vehicle is not in its mission mode, the mission is not synced,
> contains `DO_JUMP` / `DO_JUMP_TAG` commands, no `MISSION_CURRENT` packet has arrived,
> `MISSION_CURRENT` reports `NoMission` / `NotStarted` / suspended mode / mismatched `Total`,
> the vehicle is disarmed before completion, or navigation data is incomplete.
{style="note"}

## [IMissionProgressClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Missions/Client/Ex/Progress/IMissionProgressClient.cs)

Represents a reactive client that calculates active mission execution progress.

| Property | Type | Description |
|----------|------|-------------|
| `State` | `ReadOnlyReactiveProperty<MissionProgressState?>` | Atomic snapshot of active mission progress, or `null` when not executing a valid synchronized mission. |

## MissionProgressState

Immutable `readonly record struct` returned by `IMissionProgressClient.State`.

| Property | Type | Unit / Range | Description |
|----------|------|--------------|-------------|
| `Progress` | `double` | `0.0 .. 1.0` | Normalized completion fraction (`PassedDistance / MissionDistance`). |
| `MissionDistance` | `double` | kilometers | Total horizontal (2D) path distance across all spatial mission waypoints. |
| `PassedDistance` | `double` | kilometers | Horizontal distance already covered along the mission path. |
| `RemainingDistance` | `double` | kilometers | Horizontal distance remaining from the current vehicle position to the end of the mission. |
| `RemainingTime` | `double` | seconds | Estimated time remaining (`RemainingDistance * 1000 / GroundVelocity`), `0.0` when remaining distance is `0`, or `double.NaN` when ground velocity is zero/invalid or result overflows. |

## Implementations

Different vehicle types provide their own implementations derived from
[MissionProgressClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Missions/Client/Ex/Progress/MissionProgressClient.cs):

- [ArduMissionProgressClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Devices/Client/Vehicles/Ardu/Microservices/ArduMissionProgressClient.cs) — ArduPilot base class handling ArduPilot-specific `MISSION_CURRENT.total` accounting (`items.Length - 1`, excluding Home at `Seq 0`):
  - [ArduCopterMissionProgressClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Devices/Client/Vehicles/Ardu/Copter/Microservices/ArduCopterMissionProgressClient.cs) — active in `ArduCopterMode.Auto`.
  - [ArduPlaneMissionProgressClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Devices/Client/Vehicles/Ardu/Plane/Microservices/ArduPlaneMissionProgressClient.cs) — active in `ArduPlaneMode.Auto` for both `ArduPlane` and `ArduQuadPlane`.
- [Px4CopterMissionProgressClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Devices/Client/Vehicles/Px4/Copter/Px4CopterMissionProgressClient.cs) — active in `Px4Mode.Mission` using standard MAVLink `MISSION_CURRENT.total == items.Length`.
