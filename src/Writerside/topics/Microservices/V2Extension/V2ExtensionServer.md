# V2Extension server

If you're building a device or simulator, you can use [IV2ExtensionServer](#iv2extensionserver)
to exchange custom binary data with a ground station.

To get started, call `RegisterV2Ext()` when you create the server device.
Once the device is ready, `GetV2Ext()` gives you the registered service.

```c#
var serverDevice = ServerDevice.Create(
    new MavlinkIdentity(systemId, componentId),
    core,
    builder => builder.RegisterV2Ext());

var server = serverDevice.GetV2Ext();
```

You can then subscribe to `OnData` to receive messages addressed to your device, including broadcasts.
To reply, pass the sender's system and component IDs from the packet header to `SendData`.

For example, suppose the [client](V2ExtensionClient.md) asks for the temperature from sensor `1`.
Here we'll use `40000` for the request and `40001` for the reply, with a sample reading of 23 °C.

```c#
using var subscription = server.OnData.SubscribeAwait(async (packet, ct) =>
{
    if (packet.Payload.MessageType != 40000 || packet.Payload.Payload[0] != 1) return;

    await server.SendData(
        targetSystemId: packet.SystemId,
        targetComponentId: packet.ComponentId,
        targetNetworkId: 0,
        messageType: 40001,
        data: new byte[] { 23 },
        cancel: ct);
});
```

## [IV2ExtensionServer](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/V2Extention/Server/IV2ExtensionServer.cs#L12)

| Property | Type                            | Description                                                |
|----------|---------------------------------|------------------------------------------------------------|
| `OnData` | `Observable<V2ExtensionPacket>` | Stream of incoming [V2_EXTENSION](V2Extension.md) packets. |

| Method                                                                                                                                   | Return Type | Description                                       |
|------------------------------------------------------------------------------------------------------------------------------------------|-------------|---------------------------------------------------|
| `SendData(byte targetSystemId, byte targetComponentId, byte targetNetworkId, ushort messageType, byte[] data, CancellationToken cancel)` | `ValueTask` | Sends data to the specified system and component. |

### `IV2ExtensionServer.SendData`

| Parameter           | Type                | Description                                      |
|---------------------|---------------------|--------------------------------------------------|
| `targetSystemId`    | `byte`              | Target system ID. Use `0` for all systems.       |
| `targetComponentId` | `byte`              | Target component ID. Use `0` for all components. |
| `targetNetworkId`   | `byte`              | Target network ID. Use `0` for all networks.     |
| `messageType`       | `ushort`            | Identifies the format of `data`.                 |
| `data`              | `byte[]`            | Application data, up to 249 bytes.               |
| `cancel`            | `CancellationToken` | Cancellation token for the send operation.       |

## [V2Extension](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/V2Extention/V2Extension.cs#L3)

| Method                                             | Return Type            | Description                             |
|----------------------------------------------------|------------------------|-----------------------------------------|
| `RegisterV2Ext(this IServerDeviceBuilder builder)` | `IServerDeviceBuilder` | Registers the V2Extension server.       |
| `GetV2Ext(this IServerDevice factory)`             | `IV2ExtensionServer`   | Gets the registered V2Extension server. |
