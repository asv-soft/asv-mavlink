# GNSS client

To read raw GNSS messages from a device, request [IGnssClient](#ignssclient) from the device instance.
It is registered by default for the built-in ArduPilot and PX4 vehicle client devices.
Generic and payload client devices (such as ADS-B, GBS, SDR, radio, RSGA, and RFSA) do not register it.

```c#
var gnss = device.GetMicroservice<IGnssClient>()
    ?? throw new Exception("No GNSS client found");
```

You can then subscribe to `Main` for `GPS_RAW_INT` packets from the primary receiver, or to `Additional` for
`GPS2_RAW` packets from a secondary receiver:

```c#
using var mainSub = gnss.Main.Subscribe(payload =>
{
    if (payload == null) return;

    Console.WriteLine(
        $"Fix: {payload.FixType}, Sats: {payload.SatellitesVisible}, " +
        $"Lat: {payload.Lat}, Lon: {payload.Lon}, Alt: {payload.Alt} mm");
});

using var additionalSub = gnss.Additional.Subscribe(payload =>
{
    if (payload == null) return;

    Console.WriteLine(
        $"GPS2 Fix: {payload.FixType}, Sats: {payload.SatellitesVisible}, " +
        $"DGPS sats: {payload.DgpsNumch}");
});
```

The client filters incoming packets by the target device's system and component IDs.
Both properties hold `null` until the first corresponding packet arrives.

> Don't forget to dispose subscriptions when they are no longer needed.
> {style="warning"}

> If you prefer ready-to-use geographic coordinates, ground speed in m/s, and DOP quality ratings,
> use [IGnssClientEx](GnssClientEx.md) instead.
> {style="note"}

## [IGnssClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Gnss/Client/IGnssClient.cs#L10)

Represents a low-level client for receiving raw GNSS payloads from the target device.

| Property     | Type                                        | Description                                                                                                                   |
|--------------|---------------------------------------------|-------------------------------------------------------------------------------------------------------------------------------|
| `Main`       | `ReadOnlyReactiveProperty<GpsRawIntPayload?>` | Latest [`GpsRawIntPayload`](Gnss.md#gpsrawintpayload) received from `GPS_RAW_INT`, or `null` before the first packet arrives. |
| `Additional` | `ReadOnlyReactiveProperty<Gps2RawPayload?>`   | Latest [`Gps2RawPayload`](Gnss.md#gps2rawpayload) received from `GPS2_RAW`, or `null` before the first packet arrives.        |
