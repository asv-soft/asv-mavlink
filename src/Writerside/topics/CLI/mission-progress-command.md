# Mission progress

Monitors live mission execution progress using `IMissionProgressClient` with an
`Asv.Drones`-like telemetry layout, and optionally uploads a JSON mission preset to
the vehicle before monitoring.

```bash
Asv.Mavlink.Shell.exe mission-progress -cs tcp://127.0.0.1:5760
```

## Usage

```bash
Usage: mission-progress [options...] [-h|--help] [--version]

Connects to a vehicle, optionally uploads a JSON mission preset, and monitors live mission progress.

Options:
  -cs, --connection <string>    MAVLink connection string, e.g. tcp://127.0.0.1:5760 [Required]
  -p, --preset <string?>        Optional path to a JSON mission preset file to upload on start [Default: null]
  -s, --start                   Arm the vehicle and start the mission automatically
  -r, --refresh-rate <int>      Console refresh interval in ms [Default: 250]
```

> `--start` requires the vehicle to expose `IControlClient` (supported on ArduPilot vehicles;
> PX4 vehicles do not currently expose `IControlClient`).
{style="note"}

## Examples

- Monitor the mission currently stored on the vehicle:
```bash
Asv.Mavlink.Shell.exe mission-progress -cs tcp://127.0.0.1:5760
```

- Upload a sample mission preset (path relative to the repository root), arm, start the mission, and monitor execution:
```bash
Asv.Mavlink.Shell.exe mission-progress -cs tcp://127.0.0.1:5760 -p src/Asv.Mavlink.Shell/Resources/Missions/basic-rtl.json --start
```

- Upload a custom JSON mission file with custom refresh rate:
```bash
Asv.Mavlink.Shell.exe mission-progress -cs tcp://127.0.0.1:5760 -p ./my-mission.json -r 500
```

## Sample presets

Sample presets are located in `src/Asv.Mavlink.Shell/Resources/Missions/`:

- `basic-rtl` — takeoff, 3-waypoint square (200 m legs), and RTL.
- `end-waypoint` — takeoff and 2 waypoints without trailing RTL.
- `with-do-commands` — takeoff, waypoint, speed change, loiter, second waypoint, and landing.
- `with-do-jump` — mission containing a `DO_JUMP` command (progress explicitly reports `null`).

## Preset JSON format

Each item supports either absolute coordinates (`latitude`, `longitude`) or offsets in
meters relative to the vehicle's Home/current position (`offsetNorthMeters`,
`offsetEastMeters`), plus `altitude` (default `0`), `command` (default `MavCmdNavWaypoint`),
`frame` (default `MavFrameGlobalRelativeAltInt`), `autoContinue` (default `true`), and
optional `param1`..`param4` (default `0`).
For ArduPilot vehicles, `Seq 0` (Home) is prepended automatically and `DO_JUMP` `param1`
is adjusted accordingly.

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
