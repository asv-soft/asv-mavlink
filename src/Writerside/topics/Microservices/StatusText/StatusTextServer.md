# StatusText server

If you implement a server device or simulator, you can use [IStatusTextServer](#istatustextserver) to send status text messages.

First of all, you have to register the status text service when building server device:

```c#
var serverDevice = ServerDevice.Create(
    new MavlinkIdentity(config.SystemId, config.ComponentId), 
    core, 
    builder =>
{
    // register some other services here...
    
    builder.RegisterStatus();
});
```

The parameterless `RegisterStatus` overload reads [StatusTextLoggerConfig](#statustextloggerconfig) from the server device configuration
and uses the default values if it is not set.
You can also pass the config explicitly:

```c#
builder.RegisterStatus(new StatusTextLoggerConfig
{
    MaxQueueSize = 50,
    MaxSendRateHz = 5,
});
```

After building the device, you can get the service and log messages:

```c#
var statusText = serverDevice.GetStatus();

statusText.Log(MavSeverity.MavSeverityInfo, "Device started");
statusText.Warning("Low battery");
statusText.Error("Calibration failed");
```

Other services, such as [ParamsServerEx](ParamsServerEx.md) and [Mode server](ModeServer.md), depend on the status text service
and use it to report their events.

## How messages are sent

`Log` does not send a packet immediately. It puts the message into a queue and returns:

- `false` if the message is `null`, empty, or consists only of white-space characters;
- `false` if the queue is full (see the warning below);
- `true` if the message was queued.

Messages longer than 50 characters are truncated to 47 characters followed by `...`.

A timer with a period of `1 / MaxSendRateHz` seconds takes one message from the queue on each tick and sends it as a `STATUSTEXT` packet.
If sending fails, the error is written to the log, and the message is not resent.

> The current implementation has two known limitations:
>
> - the queue overflow check uses `Count > MaxQueueSize`, so the queue can hold `MaxQueueSize + 1` messages;
> - truncated long messages are queued without the overflow check.
> {style="warning"}

## [StatusTextLoggerConfig](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/StatusText/Server/StatusTextServer.cs#L14)

| Property        | Type  | Default | Description                                                                       |
|-----------------|-------|---------|-----------------------------------------------------------------------------------|
| `MaxQueueSize`  | `int` | `100`   | Maximum number of messages waiting to be sent.                                    |
| `MaxSendRateHz` | `int` | `10`    | Maximum number of `STATUSTEXT` packets sent per second. Must be greater than `0`. |

## [IStatusTextServer](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/StatusText/Server/IStatusTextServer.cs#L9)

Represents a status text server that queues messages with different severity levels and sends them to the network.

| Method                                            | Return Type | Description                                         |
|---------------------------------------------------|-------------|-----------------------------------------------------|
| `Log((MavSeverity severity, string message) msg)` | `bool`      | Queues a message with the given severity.           |
| `Log(MavSeverity severity, string message)`       | `bool`      | Queues a message with the specified severity level. |

### `IStatusTextServer.Log((MavSeverity severity, string message) msg)`
| Parameter | Type                                     | Description                                 |
|-----------|------------------------------------------|---------------------------------------------|
| `msg`     | `(MavSeverity severity, string message)` | Tuple containing the severity and the text. |

### `IStatusTextServer.Log(MavSeverity severity, string message)`
| Parameter  | Type          | Description                    |
|------------|---------------|--------------------------------|
| `severity` | `MavSeverity` | Severity level of the message. |
| `message`  | `string`      | Message text.                  |

## [StatusTextLoggerHelper](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/StatusText/Server/IStatusTextServer.cs#L37)

Helper class containing extension methods for the `IStatusTextServer` interface. Each method calls `Log` with the corresponding [MavSeverity](StatusText.md#mavseverity) value.

| Method                                                  | Return Type | Description                                   |
|---------------------------------------------------------|-------------|-----------------------------------------------|
| `Emergency(this IStatusTextServer src, string message)` | `bool`      | Queues a message with `MavSeverityEmergency`. |
| `Alert(this IStatusTextServer src, string message)`     | `bool`      | Queues a message with `MavSeverityAlert`.     |
| `Critical(this IStatusTextServer src, string message)`  | `bool`      | Queues a message with `MavSeverityCritical`.  |
| `Error(this IStatusTextServer src, string message)`     | `bool`      | Queues a message with `MavSeverityError`.     |
| `Warning(this IStatusTextServer src, string message)`   | `bool`      | Queues a message with `MavSeverityWarning`.   |
| `Notice(this IStatusTextServer src, string message)`    | `bool`      | Queues a message with `MavSeverityNotice`.    |
| `Info(this IStatusTextServer src, string message)`      | `bool`      | Queues a message with `MavSeverityInfo`.      |
| `Debug(this IStatusTextServer src, string message)`     | `bool`      | Queues a message with `MavSeverityDebug`.     |

## [StatusTextHelper](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/StatusText/StatusTextHelper.cs#L5)

Helper class containing extension methods for registering and getting the status text server.

| Method                                                                             | Return Type            | Description                                                     |
|------------------------------------------------------------------------------------|------------------------|-----------------------------------------------------------------|
| `RegisterStatus(this IServerDeviceBuilder builder)`                                | `IServerDeviceBuilder` | Registers the server with config from the device configuration. |
| `RegisterStatus(this IServerDeviceBuilder builder, StatusTextLoggerConfig config)` | `IServerDeviceBuilder` | Registers the server with the specified config.                 |
| `GetStatus(this IServerDevice factory)`                                            | `IStatusTextServer`    | Gets the registered status text server.                         |
