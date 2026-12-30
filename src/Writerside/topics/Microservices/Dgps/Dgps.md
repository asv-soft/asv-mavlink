# DGPS

The DGPS microservice sends RTCM differential correction messages (for example, from an RTK/DGPS base station or NTRIP
caster) to an onboard GNSS receiver using the MAVLink [`GPS_RTCM_DATA`](#gpsrtcmdatapayload) message (ID `233`).

A single `GPS_RTCM_DATA` packet carries up to `180` bytes of RTCM payload, and the protocol allows splitting one RTCM
message across up to `4` fragments (up to `720` bytes total).
The message has no target system or component fields: it is broadcast on the MAVLink link without delivery
acknowledgement or automatic retries.

The microservice currently provides only a client implementation (there is no functional server implementation):

- [DGPS client](DgpsClient.md) implementing [IDgpsClient](DgpsClient.md#idgpsclient) splits RTCM correction messages
  into `GPS_RTCM_DATA` packets and sends them over the MAVLink connection.

> You can read more about the `GPS_RTCM_DATA` message in the official MAVLink documentation for
> [GPS_RTCM_DATA](https://mavlink.io/en/messages/common.html#GPS_RTCM_DATA).
> {style="info"}

## [GpsRtcmDataPayload](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Protocol/Messages/common.cs#L39207)

Represents the MAVLink `GPS_RTCM_DATA` message (ID `233`) carrying raw RTCM correction bytes.

| Property | Type     | Description                                                                                  |
|----------|----------|----------------------------------------------------------------------------------------------|
| `Flags`  | `byte`   | Fragmentation and sequence metadata bitfield. See [Flags bit layout](#flags-bit-layout).     |
| `Len`    | `byte`   | Number of valid RTCM bytes in `Data` (`0`..`180`).                                           |
| `Data`   | `byte[]` | Fixed-size buffer of `180` bytes (`DataMaxItemsCount`) holding the RTCM payload or fragment. |

### Flags bit layout

| Bits   | Mask   | Field       | Description                                                                        |
|--------|--------|-------------|------------------------------------------------------------------------------------|
| `0`    | `0x01` | Fragmented  | `1` if the RTCM message is split across multiple packets; `0` for a single packet. |
| `1..2` | `0x06` | Fragment ID | Zero-based fragment index (`0`..`3`) specifying fragment assembly order.           |
| `3..7` | `0xF8` | Sequence ID | 5-bit sequence identifier for tracking RTCM message buffers.                       |
