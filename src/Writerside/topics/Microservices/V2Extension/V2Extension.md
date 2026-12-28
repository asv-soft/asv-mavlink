# V2Extension

Use V2Extension to exchange custom binary data over MAVLink without defining a new dialect.
Both sides agree on a message type and the format of the bytes it carries.
Each call to `SendData` sends one `V2_EXTENSION` message (ID 248).

Both the client and the server can send and receive data.
For example, a ground station can request a temperature reading from a vehicle.
You choose the message types for the request and the reply.

- The [client](V2ExtensionClient.md) on the ground station uses `40000` to send the sensor ID.
- The [server](V2ExtensionServer.md) on the vehicle uses `40001` to send back the temperature in °C.

If you need to know whether a message arrived, have the receiver send a reply.
V2Extension doesn't confirm delivery or retry messages automatically.

> You can read more about the `V2_EXTENSION` message in the official [MAVLink docs](https://mavlink.io/en/messages/common.html#V2_EXTENSION).
> See the [V2ExtensionPayload](#v2extensionpayload) section below for the exact structure of the payload.
> {style="info"}

## [V2ExtensionPayload](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Protocol/Messages/common.cs#L41785)

| Property          | Type     | Description                                                                           |
|-------------------|----------|---------------------------------------------------------------------------------------|
| `TargetNetwork`   | `byte`   | Target network ID. Use `0` for all networks.                                          |
| `TargetSystem`    | `byte`   | Target system ID. Use `0` for all systems.                                            |
| `TargetComponent` | `byte`   | Target component ID. Use `0` for all components.                                      |
| `MessageType`     | `ushort` | Identifies the data format. Values from `32768` to `65535` are for local experiments. |
| `Payload`         | `byte[]` | Up to 249 bytes of application data.                                                  |

> MAVLink 2 can trim trailing zeros. If your data varies in length, you can use the first byte of `Payload`
> to tell the receiver how many bytes of data follow.
> {style="note"}

## Automatic packet wrapping

You can send custom MAVLink messages directly. If a router only forwards known messages,
enable [`MavlinkV2WrapFeature`](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Protocol/Features/MavlinkV2WrapFeature.cs) on both ends
with `builder.Features.RegisterMavlinkV2WrapFeature(messageFactory)`.
It wraps packets marked with `WrapToV2Extension = true` in `V2_EXTENSION` with `MessageType = 32535`
and unpacks them on receipt. Your code keeps using the original packet types.
