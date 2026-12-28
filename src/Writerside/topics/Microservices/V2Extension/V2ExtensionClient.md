# V2Extension client

To exchange custom binary data with a device, you can request [IV2ExtensionClient](#iv2extensionclient) from the device instance.
The built-in vehicle clients for ArduPilot and PX4 register it by default.

```c#
var client = device.GetMicroservice<IV2ExtensionClient>()
    ?? throw new Exception("V2Extension client not found");
```

You can then subscribe to `OnData` to receive messages from the vehicle.
When you call `SendData`, the client fills in the vehicle's system and component IDs for you.

For example, suppose you want to read the temperature from sensor `1` on the vehicle.
Let's use `40000` for the request and `40001` for the reply.
The client sends the sensor ID, and the [server](V2ExtensionServer.md) returns the temperature in °C
in the first byte of the reply.

```c#
using var subscription = client.OnData.Subscribe(packet =>
{
    if (packet == null || packet.Payload.MessageType != 40001) return;

    Console.WriteLine($"Temperature: {packet.Payload.Payload[0]} °C");
});

await client.SendData(
    targetNetworkId: 0,
    messageType: 40000,
    data: new byte[] { 1 },
    cancel: CancellationToken.None);
```

`SendData` completes without waiting for a reply. Keep the subscription alive while you need readings.
The client filters incoming packets by the sender's system and component IDs.

## [IV2ExtensionClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/V2Extention/Client/IV2ExtensionClient.cs#L12)

| Property      | Type                                          | Description                                                                           |
|---------------|-----------------------------------------------|---------------------------------------------------------------------------------------|
| `OnData`      | `ReadOnlyReactiveProperty<V2ExtensionPacket>` | Last packet from the target device, or `null` before the first packet arrives.        |
| `MaxDataSize` | `int`                                         | 254 bytes, including the message type and target IDs. Use at most 249 bytes for data. |

| Method                                                                                      | Return Type | Description                      |
|---------------------------------------------------------------------------------------------|-------------|----------------------------------|
| `SendData(byte targetNetworkId, ushort messageType, byte[] data, CancellationToken cancel)` | `ValueTask` | Sends data to the target device. |

### `IV2ExtensionClient.SendData`

| Parameter         | Type                | Description                                  |
|-------------------|---------------------|----------------------------------------------|
| `targetNetworkId` | `byte`              | Target network ID. Use `0` for all networks. |
| `messageType`     | `ushort`            | Identifies the format of `data`.             |
| `data`            | `byte[]`            | Application data, up to 249 bytes.           |
| `cancel`          | `CancellationToken` | Cancellation token for the send operation.   |
