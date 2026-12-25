# StatusText client

To receive status text messages from a device, you can request the [IStatusTextClient](#istatustextclient) from the device instance.
It is registered by default for the built-in vehicle, generic, GBS, SDR, radio, RSGA, and RFSA client devices.
The ADS-B client device does not register it.

```c#
var statusText = device.GetMicroservice<IStatusTextClient>() 
    ?? throw new Exception("No status text client found");
```

After that you can subscribe to incoming messages:

```c#
var subscription = statusText.OnMessage.Subscribe(msg =>
{
    Console.WriteLine($"{msg.Sender} [{msg.Type}]: {msg.Text}");
});
```

The client only publishes `STATUSTEXT` packets whose header system and component IDs match the target device.

> Don't forget to dispose subscriptions when they are no longer needed.
> {style="warning"}

## [IStatusTextClient](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/StatusText/Client/IStatusTextClient.cs#L10)

Represents a client that receives status text messages from the target device.

| Property     | Type                        | Description                                                                                                     |
|--------------|-----------------------------|-----------------------------------------------------------------------------------------------------------------|
| `DeviceName` | `ReactiveProperty<string>`  | Editable device name used as `StatusMessage.Sender`. Defaults to `[systemId,componentId]` of the target device. |
| `OnMessage`  | `Observable<StatusMessage>` | Stream of [StatusMessage](#statusmessage) values created from received `STATUSTEXT` packets.                    |

> `Sender` is taken from the current `DeviceName` value when a packet is received, so changing `DeviceName` affects only subsequent messages.
> {style="note"}

## [StatusMessage](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/StatusText/Client/IStatusTextClient.cs#L35)

Represents a received status message.

| Property | Type          | Description                                                            |
|----------|---------------|------------------------------------------------------------------------|
| `Sender` | `string?`     | Name of the sender. Contains the `DeviceName` value of the client.     |
| `Text`   | `string?`     | Message text up to the first null character.                           |
| `Type`   | `MavSeverity` | Severity of the message. See [MavSeverity](StatusText.md#mavseverity). |
