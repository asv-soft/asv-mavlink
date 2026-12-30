# GNSS

The GNSS microservice provides access to raw telemetry from up to two onboard GNSS receivers on a vehicle:
the primary receiver via [`GPS_RAW_INT`](#gpsrawintpayload) (ID `24`) and a secondary receiver via
[`GPS2_RAW`](#gps2rawpayload) (ID `124`).

Unlike the [Position](Position.md) microservice, which exposes the vehicle's fused global position estimate
(`GLOBAL_POSITION_INT`) and offboard position commands, the GNSS microservice reports raw receiver data such as
fix type, satellite count, dilution of precision (DOP), and raw GNSS coordinates and ground speed.
To send RTCM differential corrections to a vehicle, use the [Dgps](Dgps.md) microservice instead.

The microservice currently provides only client implementations (there is no functional server implementation):

- [GNSS client](GnssClient.md) implementing [IGnssClient](GnssClient.md#ignssclient) exposes the raw
  `GPS_RAW_INT` and `GPS2_RAW` payloads as reactive properties.
- [GNSS ex-client](GnssClientEx.md) implementing [IGnssClientEx](GnssClientEx.md#ignssclientex) wraps
  `IGnssClient` and converts the raw telemetry into geographic coordinates (`GeoPoint`), ground speed in m/s,
  and parsed [GpsInfo](GpsInfo.md) snapshots with DOP quality ratings.

> You can read more about the GNSS messages in the official MAVLink documentation for
> [GPS_RAW_INT](https://mavlink.io/en/messages/common.html#GPS_RAW_INT) and
> [GPS2_RAW](https://mavlink.io/en/messages/common.html#GPS2_RAW).
> {style="info"}

## [GpsRawIntPayload](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Protocol/Messages/common.cs#L14099)

Represents the MAVLink `GPS_RAW_INT` message (ID `24`) from the primary GNSS receiver.

| Property            | Type         | Description                                                                                                                          |
|---------------------|--------------|--------------------------------------------------------------------------------------------------------------------------------------|
| `TimeUsec`          | `ulong`      | Timestamp in microseconds (UNIX epoch time or time since system boot).                                                               |
| `Lat`               | `int`        | Latitude (WGS84, EGM96 ellipsoid), in `degE7` (degrees * 10^7).                                                                      |
| `Lon`               | `int`        | Longitude (WGS84, EGM96 ellipsoid), in `degE7` (degrees * 10^7).                                                                     |
| `Alt`               | `int`        | Altitude (MSL) in millimeters. Positive for up.                                                                                      |
| `Eph`               | `ushort`     | GPS HDOP horizontal dilution of position (unitless * 100). `ushort.MaxValue` if unknown.                                             |
| `Epv`               | `ushort`     | GPS VDOP vertical dilution of position (unitless * 100). `ushort.MaxValue` if unknown.                                               |
| `Vel`               | `ushort`     | GPS ground speed in `cm/s`. `ushort.MaxValue` if unknown.                                                                            |
| `Cog`               | `ushort`     | Course over ground (direction of movement, not heading) in `cdeg` (0.0..359.99 deg * 100). `ushort.MaxValue` if unknown.             |
| `FixType`           | `GpsFixType` | GPS fix type. See [GpsFixType](#gpsfixtype).                                                                                         |
| `SatellitesVisible` | `byte`       | Number of satellites visible. `byte.MaxValue` (`255`) if unknown.                                                                    |
| `AltEllipsoid`      | `int`        | Extension field. Altitude above the WGS84/EGM96 ellipsoid, in millimeters. Positive for up.                                          |
| `HAcc`              | `uint`       | Extension field. Position uncertainty in millimeters.                                                                                |
| `VAcc`              | `uint`       | Extension field. Altitude uncertainty in millimeters.                                                                                |
| `VelAcc`            | `uint`       | Extension field. Speed uncertainty in millimeters.                                                                                   |
| `HdgAcc`            | `uint`       | Extension field. Heading / track uncertainty in `degE5`.                                                                             |
| `Yaw`               | `ushort`     | Extension field. Yaw in earth frame from north, in `cdeg` (`0` if unsupported, `ushort.MaxValue` if unavailable, `36000` for north). |

## [Gps2RawPayload](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Protocol/Messages/common.cs#L32012)

Represents the MAVLink `GPS2_RAW` message (ID `124`) from a secondary GNSS receiver.
It carries the same core and extension fields as [`GpsRawIntPayload`](#gpsrawintpayload) plus DGPS metadata:

| Property            | Type         | Description                                                                                                                          |
|---------------------|--------------|--------------------------------------------------------------------------------------------------------------------------------------|
| `TimeUsec`          | `ulong`      | Timestamp in microseconds (UNIX epoch time or time since system boot).                                                               |
| `Lat`               | `int`        | Latitude (WGS84), in `degE7` (degrees * 10^7).                                                                                       |
| `Lon`               | `int`        | Longitude (WGS84), in `degE7` (degrees * 10^7).                                                                                      |
| `Alt`               | `int`        | Altitude (MSL) in millimeters. Positive for up.                                                                                      |
| `DgpsAge`           | `uint`       | Age of DGPS info, in milliseconds.                                                                                                   |
| `Eph`               | `ushort`     | GPS HDOP horizontal dilution of position (unitless * 100). `ushort.MaxValue` if unknown.                                             |
| `Epv`               | `ushort`     | GPS VDOP vertical dilution of position (unitless * 100). `ushort.MaxValue` if unknown.                                               |
| `Vel`               | `ushort`     | GPS ground speed in `cm/s`. `ushort.MaxValue` if unknown.                                                                            |
| `Cog`               | `ushort`     | Course over ground (direction of movement, not heading) in `cdeg` (0.0..359.99 deg * 100). `ushort.MaxValue` if unknown.             |
| `FixType`           | `GpsFixType` | GPS fix type. See [GpsFixType](#gpsfixtype).                                                                                         |
| `SatellitesVisible` | `byte`       | Number of satellites visible. `byte.MaxValue` (`255`) if unknown.                                                                    |
| `DgpsNumch`         | `byte`       | Number of DGPS satellites.                                                                                                           |
| `Yaw`               | `ushort`     | Extension field. Yaw in earth frame from north, in `cdeg` (`0` if unsupported, `ushort.MaxValue` if unavailable, `36000` for north). |
| `AltEllipsoid`      | `int`        | Extension field. Altitude above the WGS84/EGM96 ellipsoid, in millimeters. Positive for up.                                          |
| `HAcc`              | `uint`       | Extension field. Position uncertainty in millimeters.                                                                                |
| `VAcc`              | `uint`       | Extension field. Altitude uncertainty in millimeters.                                                                                |
| `VelAcc`            | `uint`       | Extension field. Speed uncertainty in millimeters.                                                                                   |
| `HdgAcc`            | `uint`       | Extension field. Heading / track uncertainty in `degE5`.                                                                             |

## [GpsFixType](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Protocol/Messages/common.cs#L7884)

Indicates the current GNSS fix state reported in `GPS_RAW_INT` and `GPS2_RAW`.

| Value                | Numeric value | Description                                        |
|----------------------|---------------|----------------------------------------------------|
| `GpsFixTypeNoGps`    | `0`           | No GPS connected.                                  |
| `GpsFixTypeNoFix`    | `1`           | GPS is connected, but no position fix is available. |
| `GpsFixType2dFix`    | `2`           | 2D position fix.                                   |
| `GpsFixType3dFix`    | `3`           | 3D position fix.                                   |
| `GpsFixTypeDgps`     | `4`           | DGPS/SBAS-aided 3D position fix.                   |
| `GpsFixTypeRtkFloat` | `5`           | RTK float 3D position fix.                         |
| `GpsFixTypeRtkFixed` | `6`           | RTK fixed 3D position fix.                         |
| `GpsFixTypeStatic`   | `7`           | Static fixed position, typically for base stations. |
| `GpsFixTypePpp`      | `8`           | PPP 3D position fix.                               |
