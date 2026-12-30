# DGPS client

To send RTCM differential corrections to a vehicle, request [IDgpsClient](#idgpsclient) from the device instance.
It is registered by default for the built-in ArduPilot and PX4 vehicle client devices.
Generic and payload client devices (such as ADS-B, GBS, SDR, radio, RSGA, and RFSA) do not register it.

```c#
var dgps = device.GetMicroservice<IDgpsClient>()
    ?? throw new Exception("No DGPS client found");
```

Pass a buffer containing an RTCM correction message and its byte length to `SendRtcmData`:

```c#
// Example RTCM frame received from an RTK base station or NTRIP stream
byte[] buffer = new byte[1024];
int bytesRead = await rtcmStream.ReadAsync(buffer.AsMemory(0, 720), cancellationToken);
if (bytesRead > 0)
{
    await dgps.SendRtcmData(buffer, bytesRead, cancellationToken);
}
```

`SendRtcmData` automatically splits messages up to `720` bytes into `1` to `4` `GPS_RTCM_DATA` packets
(up to `180` bytes per packet) and sends them over the MAVLink link.
Because `data` can be larger than `length`, you can reuse a preallocated buffer and pass the actual message size
in `length`.

> Messages longer than `720` bytes (`4 * 180`) are not sent: the client logs an error and returns without throwing an
> exception.
> {style="warning"}

> `SendRtcmData` completes as soon as the packets are sent and does not wait for acknowledgement from the vehicle.
> Calling it with `length = 0` sends a single unfragmented packet with `Len = 0`.
> {style="note"}

## [IDgpsClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Dgps/Client/IDgpsClient.cs#L9)

Represents a client for sending RTCM differential correction data via MAVLink `GPS_RTCM_DATA` messages.

| Method                                                            | Return Type | Description                                                                                 |
|-------------------------------------------------------------------|-------------|---------------------------------------------------------------------------------------------|
| `SendRtcmData(byte[] data, int length, CancellationToken cancel)` | `Task`      | Sends an RTCM correction message as one or more `GPS_RTCM_DATA` packets (up to 720 bytes).  |

### `IDgpsClient.SendRtcmData`

| Parameter | Type                | Description                                                                                           |
|-----------|---------------------|-------------------------------------------------------------------------------------------------------|
| `data`    | `byte[]`            | Buffer containing the RTCM message bytes to send.                                                     |
| `length`  | `int`               | Number of bytes from `data` to send, starting at index `0` (`0 <= length <= data.Length`, max `720`). |
| `cancel`  | `CancellationToken` | Cancellation token for the send operation.                                                            |
