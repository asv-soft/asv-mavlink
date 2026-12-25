# StatusText

The status text microservice is used to send short human-readable text messages with a severity level
from a device to other nodes in a MAVLink network, for example, to show them to an operator in a ground control app.
It works by sending and receiving the [`StatustextPayload`](#statustextpayload) message.

The message has no target system or component fields: it is broadcast to the network,
and receivers identify the sender by the system and component IDs from the packet header.
Delivery is not acknowledged, and no response is expected.

The status text microservice can be used in two roles:

- A [client](StatusTextClient.md) implementing [IStatusTextClient](StatusTextClient.md#istatustextclient)  
  (for example, a ground control app) receives text messages from the target device.

- A [server](StatusTextServer.md) implementing [IStatusTextServer](StatusTextServer.md#istatustextserver)  
  (for example, a drone or a payload device) queues text messages and sends them at a limited rate.

> You can read more about the status text message in the official [MAVLink docs](https://mavlink.io/en/messages/common.html#STATUSTEXT).
> See the [StatustextPayload](#statustextpayload) section below for the exact structure of the payload.
> {style="info"}

## [StatustextPayload](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Protocol/Messages/common.cs#L42531)

Here is a quick reference for our `StatustextPayload` type, an implementation of [MAVLink status text message](https://mavlink.io/en/messages/common.html#STATUSTEXT).

| Property   | Type          | Description                                                                                                                       |
|------------|---------------|-----------------------------------------------------------------------------------------------------------------------------------|
| `Severity` | `MavSeverity` | Severity of the message. See [MavSeverity](#mavseverity).                                                                         |
| `Text`     | `char[]`      | Message text, up to 50 characters. It is not null-terminated when all 50 characters are used.                                     |
| `Id`       | `ushort`      | Extension field. Identifier used to reassemble a long message from a sequence of chunks. `0` means the message is a single chunk. |
| `ChunkSeq` | `byte`        | Extension field. Sequence number of this chunk, starting from zero.                                                               |

> The text is serialized and deserialized with ASCII encoding, so non-ASCII characters (for example, Cyrillic) are replaced with `?`.
> {style="warning"}

> Long messages split into chunks are not supported. [StatusTextServer](StatusTextServer.md) always sends `Id = 0` and `ChunkSeq = 0`
> and truncates text longer than 50 characters. [StatusTextClient](StatusTextClient.md) does not reassemble chunks
> and publishes every received packet as a separate message.
> {style="warning"}

## [MavSeverity](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Protocol/Messages/common.cs#L5686)

Severity levels are based on [RFC 5424](https://datatracker.ietf.org/doc/html/rfc5424). A lower value means a more severe message.

| Value                  | Numeric value | Description                                                                                         |
|------------------------|---------------|-----------------------------------------------------------------------------------------------------|
| `MavSeverityEmergency` | `0`           | System is unusable. This is a "panic" condition.                                                    |
| `MavSeverityAlert`     | `1`           | Action should be taken immediately. Indicates error in non-critical systems.                        |
| `MavSeverityCritical`  | `2`           | Action must be taken immediately. Indicates failure in a primary system.                            |
| `MavSeverityError`     | `3`           | Indicates an error in secondary/redundant systems.                                                  |
| `MavSeverityWarning`   | `4`           | Indicates about a possible future error if this is not resolved within a given timeframe.           |
| `MavSeverityNotice`    | `5`           | An unusual event has occurred, though not an error condition.                                       |
| `MavSeverityInfo`      | `6`           | Normal operational messages. Useful for logging. No action is required for these messages.          |
| `MavSeverityDebug`     | `7`           | Useful non-operational messages that can assist in debugging. Should not occur in normal operation. |
