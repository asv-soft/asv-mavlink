# Mission progress

Monitors live mission execution progress using `IMissionProgressClient`, and optionally uploads a JSON mission preset
to the vehicle before monitoring.

```bash
Asv.Mavlink.Shell.exe mission-progress -cs tcp://127.0.0.1:5760
```

![image](asv-drones-mavlink-mission-progress-command.png){style="block"}

## Usage

```bash
Usage: mission-progress [options...] [-h|--help] [--version]

Connects to a vehicle, optionally uploads a JSON mission preset, and monitors live mission progress.

Options:
  -cs, --connection <string>    MAVLink connection string, e.g. tcp://127.0.0.1:5760 [Required]
  -p, --preset <string?>        Optional sample preset name (e.g. basic-rtl) or path to a JSON mission file to upload on start [Default: null]
  -s, --start                   Arm the vehicle and start the mission automatically
  -r, --refresh-rate <int>      Console refresh interval in ms [Default: 250]
```

> Starting a mission (via `--start` or by pressing `S` during live monitoring) requires the vehicle to expose
> `IControlClient` (supported on ArduPilot vehicles; PX4 vehicles do not currently expose `IControlClient`).
> {style="note"}

Both `--start` and `S` select the beginning of the mission and send `MAV_CMD_MISSION_START`. If the vehicle is
disarmed, the command first ensures Guided mode and arms the vehicle. For a ground start, include a takeoff command as
the first executable mission item. The CLI does not perform a separate takeoff.

The [route progress](MissionProgressClient.md) bar can reach 100% while Return to Launch (RTL) is still `ACTIVE`,
while the `Items` row tracks executable items (`ItemState`) until completion. The table shows `PAUSED` for a paused or
suspended mission and `CURRENT` when the execution state is unknown. Only `MissionStateComplete` marks all items `DONE`.

## Examples

- Monitor the mission currently stored on the vehicle:
```bash
Asv.Mavlink.Shell.exe mission-progress -cs tcp://127.0.0.1:5760
```

- Upload a bundled sample mission preset, arm, start the mission, and monitor execution:
```bash
Asv.Mavlink.Shell.exe mission-progress -cs tcp://127.0.0.1:5760 -p basic-rtl --start
```

- Upload a custom JSON mission file with custom refresh rate:
```bash
Asv.Mavlink.Shell.exe mission-progress -cs tcp://127.0.0.1:5760 -p ./my-mission.json -r 500
```

## Sample presets

Sample presets are copied to `Resources/Missions/` next to `Asv.Mavlink.Shell.exe` on build and can be passed by short
name (e.g. `-p basic-rtl`) or by file path:

- `basic-rtl` — takeoff, 3-waypoint square (200 m legs), and RTL.
- `end-waypoint` — takeoff and 2 waypoints without trailing RTL.
- `many-waypoints` — takeoff and 30 closely spaced waypoints (10 m steps) to exercise long-mission rendering and table scrolling.
- `with-do-commands` — takeoff, waypoint, speed change, loiter, second waypoint, and landing.
- `with-do-jump` — mission containing a `DO_JUMP` command (route progress reports `null`; item progress stays active).

## Preset JSON format

Each item supports either absolute coordinates (`latitude`, `longitude`) or offsets in meters relative to the vehicle's
Home/current position (`offsetNorthMeters`, `offsetEastMeters`), plus `altitude` (default `0`), `command` (default
`MavCmdNavWaypoint`), `frame` (default `MavFrameGlobalRelativeAltInt`), `autoContinue` (default `true`), and optional
`param1`…`param4` (default `0`). Unknown JSON properties are rejected. For ArduPilot vehicles, `Seq 0` (Home) is
prepended automatically and `DO_JUMP` `param1` is adjusted accordingly.

```json
{
  "name": "sample",
  "items": [
    {
      "command": "MavCmdNavTakeoff",
      "frame": "MavFrameGlobalRelativeAltInt",
      "offsetNorthMeters": 0,
      "offsetEastMeters": 0,
      "altitude": 20
    },
    {
      "command": "MavCmdNavWaypoint",
      "frame": "MavFrameGlobalRelativeAltInt",
      "offsetNorthMeters": 150,
      "offsetEastMeters": 0,
      "altitude": 20
    }
  ]
}
```
