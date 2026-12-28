# GpsInfo

[Source code](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Gnss/Client/Ex/GpsInfo.cs#L10)

Represents a parsed snapshot of GNSS receiver status published by [IGnssStatusClient.Info](GnssClientEx.md#ignssstatusclient).
Use [IGnssStatusClient.Position](GnssClientEx.md#ignssstatusclient) for latitude and longitude.

| Property            | Type            | Description                                                                                                          |
|---------------------|-----------------|----------------------------------------------------------------------------------------------------------------------|
| `NoGps`             | `GpsInfo`       | Static property returning a default `GpsInfo` instance with `FixType` set to `GpsFixTypeNoGps`.                      |
| `FixType`           | `GpsFixType`    | Current GPS fix type. See [GpsFixType](Gnss.md#gpsfixtype).                                                          |
| `SatellitesVisible` | `int`           | Number of visible satellites reported by the receiver.                                                               |
| `AltitudeMsl`       | `double`        | Altitude above mean sea level (MSL) in meters (`Alt / 1000`).                                                        |
| `AltitudeEllipsoid` | `double?`       | Altitude above the WGS84/EGM96 ellipsoid in meters (`AltEllipsoid / 1000` when populated), or `null` when not populated. |
| `CourseOverGround`  | `double`        | Course over ground in degrees (`Cog / 100`).                                                                         |
| `Time`              | `DateTime`      | Timestamp associated with the GNSS reading.                                                                          |
| `Hdop`              | `double?`       | Horizontal dilution of precision (`Eph / 100`), or `null` when `Eph == ushort.MaxValue`.                             |
| `HdopStatus`        | `DopStatusEnum` | Quality rating for `Hdop`. See [DopStatusEnum](#dopstatusenum).                                                      |
| `Vdop`              | `double?`       | Vertical dilution of precision (`Epv / 100`), or `null` when `Epv == ushort.MaxValue`.                               |
| `VdopStatus`        | `DopStatusEnum` | Quality rating for `Vdop`. See [DopStatusEnum](#dopstatusenum).                                                      |
| `Pdop`              | `double?`       | Position (3D) dilution of precision computed as `sqrt(Hdop^2 + Vdop^2)`, or `null` when either `Hdop` or `Vdop` is `null`. |
| `PdopStatus`        | `DopStatusEnum` | Quality rating for `Pdop`. See [DopStatusEnum](#dopstatusenum).                                                      |

> When an incoming packet reports `GpsFixTypeNoGps` or an undefined fix type, `GpsInfo` keeps default values
> (`FixType = GpsFixTypeNoGps` and `null` for `AltitudeEllipsoid` and DOP properties).
> {style="note"}

## Constructors

| Constructor                        | Description                                                     |
|------------------------------------|-----------------------------------------------------------------|
| `GpsInfo(GpsRawIntPayload rawGps)` | Initializes a new `GpsInfo` instance from a `GpsRawIntPayload`. |
| `GpsInfo(Gps2RawPayload rawGps)`   | Initializes a new `GpsInfo` instance from a `Gps2RawPayload`.   |

### `GpsInfo(GpsRawIntPayload rawGps)`

| Parameter | Type               | Description                                                           |
|-----------|--------------------|-----------------------------------------------------------------------|
| `rawGps`  | `GpsRawIntPayload` | Raw payload from a [`GPS_RAW_INT`](Gnss.md#gpsrawintpayload) message. |

### `GpsInfo(Gps2RawPayload rawGps)`

| Parameter | Type             | Description                                                        |
|-----------|------------------|--------------------------------------------------------------------|
| `rawGps`  | `Gps2RawPayload` | Raw payload from a [`GPS2_RAW`](Gnss.md#gps2rawpayload) message.   |

## [DopStatusEnum](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Gnss/Client/Ex/GpsInfo.cs#L147)

Classifies a numeric dilution of precision (DOP) value into a human-readable quality level.

| Value       | Description                                                                                            |
|-------------|--------------------------------------------------------------------------------------------------------|
| `Unknown`   | DOP value is `null` (not available).                                                                   |
| `Ideal`     | `DOP <= 1`. Highest confidence level, suitable for applications requiring maximum precision.           |
| `Excellent` | `1 < DOP <= 2`. Accurate enough for almost all applications.                                           |
| `Good`      | `2 < DOP <= 5`. Minimum level suitable for reliable navigation decisions.                              |
| `Moderate`  | `5 < DOP <= 10`. Usable for calculations, though fix quality could be improved.                        |
| `Fair`      | `10 < DOP <= 20`. Low confidence level; suitable only for rough location estimates.                    |
| `Poor`      | `DOP > 20`. Low accuracy; measurements should generally be discarded.                                  |

## [GpsInfoHelper](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Gnss/Client/Ex/GpsInfoHelper.cs#L9)

Helper and extension methods for classifying DOP values and formatting GNSS enums for display.

| Method                                         | Return Type     | Description                                                                                                                                    |
|------------------------------------------------|-----------------|------------------------------------------------------------------------------------------------------------------------------------------------|
| `GetDopStatus(double? value)`                  | `DopStatusEnum` | Maps a numeric DOP value to [DopStatusEnum](#dopstatusenum).                                                                                   |
| `GetDisplayName(this DopStatusEnum src)`       | `string`        | Returns a localized short display name for a DOP status (for example, `"Ideal"`, `"Good"`, `"Unknown"`).                                       |
| `GetDescription(this DopStatusEnum src)`       | `string`        | Returns a localized detailed description of the DOP confidence level.                                                                          |
| `GetShortDisplayName(this GpsFixType fixType)` | `string`        | Returns a short display label for a fix type (`"No GPS"`, `"No Fix"`, `"2D Fix"`, `"3D Fix"`, `"Dgps"`, `"RTK Float"`, `"RTK Fix"`, `"Static"`, `"Ppp"`, or `"Unknown"`). |
