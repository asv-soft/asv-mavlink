# GNSS ex-client

For converted units and parsed receiver status, request [IGnssClientEx](#ignssclientex) from the device instance.
Like [IGnssClient](GnssClient.md#ignssclient), it is registered by default on the built-in ArduPilot and PX4
vehicle client devices.

```c#
var gnssEx = device.GetMicroservice<IGnssClientEx>()
    ?? throw new Exception("No GNSS ex-client found");

using var positionSub = gnssEx.Main.Position.Subscribe(pos =>
{
    Console.WriteLine($"Position: {pos.Latitude:F6}, {pos.Longitude:F6}, Alt: {pos.Altitude:F1} m");
});

using var speedSub = gnssEx.Main.GroundVelocity.Subscribe(speed =>
{
    Console.WriteLine(double.IsNaN(speed)
        ? "Ground speed: unknown"
        : $"Ground speed: {speed:F2} m/s");
});

using var infoSub = gnssEx.Main.Info.Subscribe(info =>
{
    Console.WriteLine(
        $"Fix: {info.FixType.GetShortDisplayName()}, " +
        $"Sats: {info.SatellitesVisible}, " +
        $"HDOP: {info.Hdop} ({info.HdopStatus.GetDisplayName()})");
});
```

If the vehicle has a second GNSS receiver, subscribe to `gnssEx.Additional` in the same way:

```c#
using var secondReceiverSub = gnssEx.Additional.Info.Subscribe(info =>
{
    if (info.FixType == GpsFixType.GpsFixTypeNoGps) return;

    Console.WriteLine($"GPS2: {info.FixType.GetShortDisplayName()}, Sats: {info.SatellitesVisible}");
});
```

> Don't forget to dispose subscriptions when they are no longer needed.
> {style="warning"}

> [MissionProgressClient](MissionProgressClient.md) also consumes `IGnssClientEx.Main.GroundVelocity`
> to estimate remaining mission time.
> {style="note"}

## [IGnssClientEx](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Gnss/Client/Ex/IGnssClientEx.cs#L6)

Provides high-level GNSS status clients for the primary and secondary receivers.

| Property     | Type                | Description                                                                                             |
|--------------|---------------------|---------------------------------------------------------------------------------------------------------|
| `Main`       | `IGnssStatusClient` | [IGnssStatusClient](#ignssstatusclient) wrapping `IGnssClient.Main` (`GPS_RAW_INT`).                    |
| `Additional` | `IGnssStatusClient` | [IGnssStatusClient](#ignssstatusclient) wrapping `IGnssClient.Additional` (`GPS2_RAW`).                 |

## [IGnssStatusClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Gnss/Client/Ex/IGnssStatusClient.cs#L10)

Exposes converted reactive properties for a single GNSS receiver.

| Property         | Type                                | Description                                                                                                                                                     |
|------------------|-------------------------------------|-----------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `Position`       | `ReadOnlyReactiveProperty<GeoPoint>` | Receiver position converted to latitude and longitude in degrees and MSL altitude in meters. Starts at `GeoPoint.Zero` (`0, 0, 0`) before the first reading.   |
| `GroundVelocity` | `ReadOnlyReactiveProperty<double>`   | Ground speed in meters per second (`Vel / 100`), or `double.NaN` before the first reading or when the receiver reports `ushort.MaxValue`.                       |
| `Info`           | `ReadOnlyReactiveProperty<GpsInfo>`  | Parsed [GpsInfo](GpsInfo.md) snapshot containing fix type, visible satellite count, altitudes, course over ground, DOP metrics, and timestamp. Starts at `GpsInfo.NoGps`. |
