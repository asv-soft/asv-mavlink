# MavlinkFtpHelper

[`MavlinkFtpHelper`](#mavlinkftphelper) provides constants, server registration methods, path and directory-entry utilities, low-level `FileTransferProtocolPacket` payload accessors, and NAK error formatting for the MAVLink FTP microservice.
The same source file also defines the [`FtpOpcode`](#ftpopcode) and [`NackError`](#nackerror) protocol enums.

## Use case

1. Register [FtpServer](FtpServer.md) and [FtpServerEx](FtpServerEx.md) on a server device and resolve them after building:

```C#
var serverDevice = ServerDevice.Create(
    new MavlinkIdentity(systemId, componentId),
    core,
    builder =>
    {
        builder.RegisterFtp();
        builder.RegisterFtpEx(new MavlinkFtpServerExConfig
        {
            RootDirectory = "/srv/mavlink-ftp",
        });
    });

var ftpServer = serverDevice.GetFtp();
var ftpServerEx = serverDevice.GetFtpEx();
```

> `RegisterFtpEx` depends on `IFtpServer`, so register `IFtpServer` with `RegisterFtp` on the same builder.
> {style="note"}

2. Read header fields from a raw `FileTransferProtocolPacket` returned by [IFtpClient](FtpClient.md) and format NAK errors from [FtpNackException](FtpExceptions.md):

```C#
try
{
    var response = await ftpClient.CreateDirectory("/FolderExample", cancel);
    Console.WriteLine($"{response.ReadOriginOpCode()} -> {response.ReadOpcode()}");
}
catch (FtpNackException ex)
{
    Console.WriteLine($"{ex.Action}: {MavlinkFtpHelper.GetErrorMessage(ex.NackError)}");
}
```

3. Parse a raw `ListDirectory` response buffer into [`IFtpEntry`](FtpEntry.md) items:

```C#
var buffer = new char[MavlinkFtpHelper.FtpEncoding.GetMaxCharCount(MavlinkFtpHelper.MaxDataSize)];
var charCount = await ftpClient.ListDirectory("/", 0, buffer, cancel);

var reader = new SequenceReader<char>(new ReadOnlySequence<char>(buffer, 0, charCount));
while (MavlinkFtpHelper.ParseFtpEntry(ref reader, "/", out var entry))
{
    if (entry == null || MavlinkFtpHelper.IgnorePaths.Contains(entry.Name))
    {
        continue;
    }

    Console.WriteLine(entry);
}
```

## Packet payload layout

The `Read*` and `Write*` extension methods on `FileTransferProtocolPacket` operate on the 251-byte `Payload.Payload` buffer using the MAVLink FTP layout:

- bytes `0–1`: `seq_number` (`ushort`)
- byte `2`: `session` (`byte`)
- byte `3`: `opcode` ([`FtpOpcode`](#ftpopcode))
- byte `4`: `size` (`byte`, data section length, or requested byte count for `ReadFile` / `BurstReadFile` requests)
- byte `5`: `req_opcode` / origin opcode ([`FtpOpcode`](#ftpopcode))
- byte `6`: `burst_complete` (`byte` / `bool`)
- byte `7`: `padding` (`byte`)
- bytes `8–11`: `offset` (`uint`)
- bytes `12–250`: `data` (up to `MaxDataSize` = `239` bytes); all `WriteData*` methods also update the header `size` field.

## API {collapsible="true"}

### [MavlinkFtpHelper](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Ftp/MavlinkFtpHelper.cs#L17)

Static utility class for the MAVLink FTP microservice.

| Field                   | Type                       | Description                                                                                                                   |
|-------------------------|----------------------------|-------------------------------------------------------------------------------------------------------------------------------|
| `FtpMicroserviceName`   | `string`                   | Base MAVLink FTP microservice type identifier (`"FTP"`).                                                                      |
| `FtpMicroserviceExName` | `string`                   | Extended MAVLink FTP microservice type identifier (`"FTPEX"`).                                                                |
| `DirectorySeparator`    | `char`                     | Path separator character used in MAVLink FTP paths (`'/'`).                                                                   |
| `MaxDataSize`           | `byte`                     | Maximum size, in bytes, of the data section inside a single MAVLink FTP packet payload (`239`).                               |
| `FileSizeSeparator`     | `char`                     | Separator character between a file name and its size in `ListDirectory` responses (`'\t'`).                                   |
| `DirectoryChar`         | `char`                     | Entry prefix character indicating a directory in `ListDirectory` responses (`'D'`).                                           |
| `FileChar`              | `char`                     | Entry prefix character indicating a file in `ListDirectory` responses (`'F'`).                                                |
| `PathSeparator`         | `char`                     | Null terminator character separating entries or paths in MAVLink FTP payloads (`'\0'`).                                       |
| `SpecialPathCurrent`    | `string`                   | Relative directory name representing the current directory (`"."`).                                                           |
| `SpecialPathBack`       | `string`                   | Relative directory name representing the parent directory (`".."`).                                                           |
| `IgnorePaths`           | `ImmutableHashSet<string>` | Read-only set containing `SpecialPathCurrent` (`"."`) and `SpecialPathBack` (`".."`), typically skipped during listing walks. |

| Property      | Type       | Description                                                                             |
|---------------|------------|-----------------------------------------------------------------------------------------|
| `FtpEncoding` | `Encoding` | Gets the encoding used for MAVLink FTP paths and directory listings (`Encoding.ASCII`). |

| Method                                                                                                           | Return Type            | Description                                                                                                                          |
|------------------------------------------------------------------------------------------------------------------|------------------------|--------------------------------------------------------------------------------------------------------------------------------------|
| `RegisterFtp(this IServerDeviceBuilder builder)`                                                                 | `IServerDeviceBuilder` | Registers `FtpServer` (`IFtpServer`) with `MavlinkFtpServerConfig` loaded from the device configuration.                             |
| `RegisterFtp(this IServerDeviceBuilder builder, MavlinkFtpServerConfig config)`                                  | `IServerDeviceBuilder` | Registers `FtpServer` (`IFtpServer`) with the specified configuration.                                                               |
| `RegisterFtpEx(this IServerDeviceBuilder builder, IFileSystem? fileSystem = null)`                               | `IServerDeviceBuilder` | Registers `FtpServerEx` (`IFtpServerEx`) on top of `IFtpServer` with `MavlinkFtpServerExConfig` from the device configuration.       |
| `RegisterFtpEx(this IServerDeviceBuilder builder, MavlinkFtpServerExConfig config, IFileSystem? fileSystem = null)` | `IServerDeviceBuilder` | Registers `FtpServerEx` (`IFtpServerEx`) on top of `IFtpServer` with the specified configuration and optional `IFileSystem`.         |
| `GetFtp(this IServerDevice factory)`                                                                             | `IFtpServer`           | Resolves the registered `IFtpServer` instance from the server device.                                                                |
| `GetFtpEx(this IServerDevice factory)`                                                                           | `IFtpServerEx`         | Resolves the registered `IFtpServerEx` instance from the server device.                                                              |
| `CheckFilePath(string path)`                                                                                     | `void`                 | Validates that `path` is not null/whitespace and its `FtpEncoding` byte count does not exceed `MaxDataSize`.                         |
| `CheckFolderPath(ReadOnlySpan<char> path)`                                                                       | `void`                 | Validates that the `FtpEncoding` byte count of `path` does not exceed `MaxDataSize`.                                                 |
| `IsRootPath(ReadOnlySpan<char> path)`                                                                            | `bool`                 | Returns `true` if `path` (trimmed of whitespace) is `"/"`.                                                                           |
| `CreateFtpDirectoryFromPath(string path)`                                                                        | `IFtpEntry`            | Creates a canonical [FtpDirectory](FtpEntry.md) entry from a directory path string.                                                  |
| `ParseFtpEntry(ref SequenceReader<char> rdr, string parentPath, out IFtpEntry? entry)`                           | `bool`                 | Reads the next null-terminated directory (`D<name>`) or file (`F<name>\t<size>`) entry from a `ListDirectory` response sequence.     |
| `MakeFullPath(this IFileSystem fs, string relative, string root)`                                                | `string`               | Resolves `relative` against `root` and throws `ArgumentException` if the normalized path does not start with the normalized root path. |
| `Combine(string path1, string path2)`                                                                            | `string`               | Combines two FTP paths using `DirectorySeparator` without duplicating the joining separator.                                         |
| `GetFileName(string path)`                                                                                       | `string`               | Extracts the substring after the last `DirectorySeparator` (or returns `string.Empty` if null/empty).                                |
| `GetErrorMessage(NackError errorCode)`                                                                           | `string`               | Returns a human-readable message for a [`NackError`](#nackerror) value; throws `ArgumentOutOfRangeException` if undefined.           |
| `WriteSequenceNumber(this FileTransferProtocolPacket packet, in ushort seqNumber)`                               | `void`                 | Writes `seq_number` (bytes `0–1`).                                                                                                   |
| `ReadSequenceNumber(this FileTransferProtocolPacket packet, out ushort seqNumber)`                               | `void`                 | Reads `seq_number` (bytes `0–1`) into `seqNumber`.                                                                                   |
| `ReadSequenceNumber(this FileTransferProtocolPacket packet)`                                                     | `ushort`               | Reads and returns `seq_number` (bytes `0–1`).                                                                                        |
| `WriteSession(this FileTransferProtocolPacket packet, in byte session)`                                          | `void`                 | Writes `session` (byte `2`).                                                                                                         |
| `ReadSession(this FileTransferProtocolPacket packet, out byte session)`                                          | `void`                 | Reads `session` (byte `2`) into `session`.                                                                                           |
| `ReadSession(this FileTransferProtocolPacket packet)`                                                            | `byte`                 | Reads and returns `session` (byte `2`).                                                                                              |
| `WriteOpcode(this FileTransferProtocolPacket packet, in FtpOpcode ftpOpcode)`                                    | `void`                 | Writes `opcode` (byte `3`). See [`FtpOpcode`](#ftpopcode).                                                                           |
| `ReadOpcode(this FileTransferProtocolPacket packet, out FtpOpcode ftpOpcode)`                                    | `void`                 | Reads `opcode` (byte `3`) into `ftpOpcode`.                                                                                          |
| `ReadOpcode(this FileTransferProtocolPacket packet)`                                                             | `FtpOpcode`            | Reads and returns `opcode` (byte `3`).                                                                                               |
| `WriteSize(this FileTransferProtocolPacket packet, in byte size)`                                                | `void`                 | Writes `size` (byte `4`): data length or requested read byte count.                                                                  |
| `ReadSize(this FileTransferProtocolPacket packet, out byte size)`                                                | `void`                 | Reads `size` (byte `4`) into `size`.                                                                                                 |
| `ReadSize(this FileTransferProtocolPacket packet)`                                                               | `byte`                 | Reads and returns `size` (byte `4`).                                                                                                 |
| `WriteOriginOpCode(this FileTransferProtocolPacket packet, in FtpOpcode offset)`                                 | `void`                 | Writes originating `req_opcode` (byte `5`).                                                                                          |
| `ReadOriginOpCode(this FileTransferProtocolPacket packet, out FtpOpcode offset)`                                 | `void`                 | Reads originating `req_opcode` (byte `5`) into `offset`.                                                                             |
| `ReadOriginOpCode(this FileTransferProtocolPacket packet)`                                                       | `FtpOpcode`            | Reads and returns originating `req_opcode` (byte `5`).                                                                               |
| `WriteBurstComplete(this FileTransferProtocolPacket packet, in byte complete)`                                   | `void`                 | Writes `burst_complete` (byte `6`).                                                                                                  |
| `ReadBurstComplete(this FileTransferProtocolPacket packet, out byte complete)`                                   | `void`                 | Reads raw `burst_complete` (byte `6`) into `complete`.                                                                               |
| `ReadBurstComplete(this FileTransferProtocolPacket packet)`                                                      | `bool`                 | Returns `true` if `burst_complete` (byte `6`) is non-zero.                                                                           |
| `WritePadding(this FileTransferProtocolPacket packet, in byte padding)`                                          | `void`                 | Writes `padding` (byte `7`).                                                                                                         |
| `ReadPadding(this FileTransferProtocolPacket packet, out byte padding)`                                          | `void`                 | Reads `padding` (byte `7`) into `padding`.                                                                                           |
| `ReadPadding(this FileTransferProtocolPacket packet)`                                                            | `byte`                 | Reads and returns `padding` (byte `7`).                                                                                              |
| `WriteOffset(this FileTransferProtocolPacket packet, in uint offset)`                                            | `void`                 | Writes `offset` (bytes `8–11`).                                                                                                      |
| `ReadOffset(this FileTransferProtocolPacket packet, out uint offset)`                                            | `void`                 | Reads `offset` (bytes `8–11`) into `offset`.                                                                                         |
| `ReadOffset(this FileTransferProtocolPacket packet)`                                                             | `uint`                 | Reads and returns `offset` (bytes `8–11`).                                                                                           |
| `WriteData(this FileTransferProtocolPacket packet, in ReadOnlySpan<byte> data)`                                  | `void`                 | Copies `data` to payload offset `12` and sets `size` to `data.Length`.                                                               |
| `WriteDataAsByte(this FileTransferProtocolPacket packet, in byte firstByte)`                                     | `void`                 | Writes `firstByte` at offset `12` and sets `size` to `1`.                                                                            |
| `WriteDataAsTwoByte(this FileTransferProtocolPacket packet, in byte firstByte, in byte secondByte)`              | `void`                 | Writes two bytes at offsets `12–13` and sets `size` to `2`.                                                                          |
| `WriteDataAsInt(this FileTransferProtocolPacket packet, in int data)`                                            | `void`                 | Writes a 32-bit signed integer at offsets `12–15` and sets `size` to `4`.                                                            |
| `WriteDataAsUint(this FileTransferProtocolPacket packet, uint value)`                                            | `void`                 | Writes a 32-bit unsigned integer at offsets `12–15` and sets `size` to `4`.                                                          |
| `WriteDataAsString(this FileTransferProtocolPacket packet, ReadOnlySpan<char> value)`                            | `void`                 | Encodes `value` with `FtpEncoding`, copies bytes to offset `12`, and sets `size` to the encoded byte count.                          |
| `ReadData(this FileTransferProtocolPacket packet, out ReadOnlySpan<byte> data)`                                  | `void`                 | Outputs a read-only span over `ReadSize()` bytes starting at offset `12`.                                                            |
| `ReadData(this FileTransferProtocolPacket packet, IBufferWriter<byte> data)`                                     | `byte`                 | Copies `ReadSize()` bytes from offset `12` into `data`, advances the writer, and returns the byte count.                             |
| `ReadData(this FileTransferProtocolPacket packet, Memory<byte> data)`                                            | `byte`                 | Copies `ReadSize()` bytes from offset `12` into `data` and returns the byte count.                                                   |
| `ReadDataFirstByte(this FileTransferProtocolPacket packet)`                                                      | `byte`                 | Reads byte `12` (`data[0]`, typically a [`NackError`](#nackerror) code).                                                             |
| `ReadDataSecondByte(this FileTransferProtocolPacket packet)`                                                     | `byte`                 | Reads byte `13` (`data[1]`, typically the filesystem error code for `NackError.FailErrno`).                                          |
| `ReadDataAsInt(this FileTransferProtocolPacket packet)`                                                          | `int`                  | Reads a 32-bit signed integer from offset `12` using a slice of length `ReadSize()`.                                                 |
| `ReadDataAsUint(this FileTransferProtocolPacket packet)`                                                         | `uint`                 | Reads 4 bytes from offsets `12–15` as a 32-bit unsigned integer (does not check `ReadSize()`).                                       |
| `ReadDataAsString(this FileTransferProtocolPacket packet)`                                                       | `string`               | Decodes `ReadSize()` bytes from offset `12` into a `string` using `FtpEncoding`.                                                     |
| `ReadDataAsString(this FileTransferProtocolPacket packet, Memory<char> buffer)`                                  | `byte`                 | Decodes `ReadSize()` bytes from offset `12` into `buffer` using `FtpEncoding` and returns the char count.                            |
| `ReadDataAsString(this FileTransferProtocolPacket packet, Span<char> buffer)`                                    | `byte`                 | Decodes `ReadSize()` bytes from offset `12` into `buffer` using `FtpEncoding` and returns the char count.                            |
| `ReadDataAsString(this FileTransferProtocolPacket packet, IBufferWriter<char> data)`                             | `byte`                 | Decodes `ReadSize()` bytes from offset `12` into `data` using `FtpEncoding` and returns the char count.                              |

#### `MavlinkFtpHelper.RegisterFtp`
| Parameter | Type                   | Description            |
|-----------|------------------------|------------------------|
| `builder` | `IServerDeviceBuilder` | Server device builder. |

| Parameter | Type                     | Description                                                                        |
|-----------|--------------------------|------------------------------------------------------------------------------------|
| `builder` | `IServerDeviceBuilder`   | Server device builder.                                                             |
| `config`  | `MavlinkFtpServerConfig` | Configuration for [`FtpServer`](FtpServer.md#mavlinkftpserverconfig).              |

#### `MavlinkFtpHelper.RegisterFtpEx`
| Parameter    | Type                   | Description                                                                                  |
|--------------|------------------------|----------------------------------------------------------------------------------------------|
| `builder`    | `IServerDeviceBuilder` | Server device builder.                                                                       |
| `fileSystem` | `IFileSystem?`         | Optional filesystem abstraction; defaults to the host OS filesystem when `null`.             |

| Parameter    | Type                       | Description                                                                                  |
|--------------|----------------------------|----------------------------------------------------------------------------------------------|
| `builder`    | `IServerDeviceBuilder`     | Server device builder.                                                                       |
| `config`     | `MavlinkFtpServerExConfig` | Configuration for [`FtpServerEx`](FtpServerEx.md#mavlinkftpserverexconfig).                  |
| `fileSystem` | `IFileSystem?`             | Optional filesystem abstraction; defaults to the host OS filesystem when `null`.             |

#### `MavlinkFtpHelper.CheckFilePath`
| Parameter | Type     | Description                                                                                                                   |
|-----------|----------|-------------------------------------------------------------------------------------------------------------------------------|
| `path`    | `string` | Remote file path to validate. Throws `ArgumentNullException`, `ArgumentException`, or `ArgumentOutOfRangeException` on error. |

#### `MavlinkFtpHelper.CheckFolderPath`
| Parameter | Type                 | Description                                                                                              |
|-----------|----------------------|----------------------------------------------------------------------------------------------------------|
| `path`    | `ReadOnlySpan<char>` | Remote folder path to validate. Throws `ArgumentOutOfRangeException` if longer than `MaxDataSize` bytes. |

#### `MavlinkFtpHelper.CreateFtpDirectoryFromPath`
| Parameter | Type     | Description                                                       |
|-----------|----------|-------------------------------------------------------------------|
| `path`    | `string` | Directory path (with or without a trailing `DirectorySeparator`). |

#### `MavlinkFtpHelper.ParseFtpEntry`
| Parameter    | Type                   | Description                                                                                      |
|--------------|------------------------|--------------------------------------------------------------------------------------------------|
| `rdr`        | `SequenceReader<char>` | Sequence reader positioned inside the decoded `ListDirectory` payload.                           |
| `parentPath` | `string`               | Parent directory path assigned to the parsed entry.                                              |
| `entry`      | `IFtpEntry?`           | Outputs the parsed `FtpDirectory` or `FtpFile` when the method returns `true`; otherwise `null`. |

#### `MavlinkFtpHelper.MakeFullPath`
| Parameter  | Type          | Description                                                |
|------------|---------------|------------------------------------------------------------|
| `fs`       | `IFileSystem` | Filesystem abstraction used to resolve canonical paths.    |
| `relative` | `string`      | User-supplied relative FTP path (may start with `'/'`).    |
| `root`     | `string`      | Root directory to resolve `relative` against.              |

#### `MavlinkFtpHelper.Combine`
| Parameter | Type     | Description          |
|-----------|----------|----------------------|
| `path1`   | `string` | First path segment.  |
| `path2`   | `string` | Second path segment. |

#### `MavlinkFtpHelper.GetErrorMessage`
| Parameter   | Type        | Description                                            |
|-------------|-------------|--------------------------------------------------------|
| `errorCode` | `NackError` | Protocol NAK error code. See [`NackError`](#nackerror). |

#### `MavlinkFtpHelper.WriteData`
| Parameter | Type                         | Description                                                     |
|-----------|------------------------------|-----------------------------------------------------------------|
| `packet`  | `FileTransferProtocolPacket` | Target FTP packet.                                              |
| `data`    | `ReadOnlySpan<byte>`         | Source bytes to copy (at most `MaxDataSize` bytes).             |

#### `MavlinkFtpHelper.WriteDataAsTwoByte`
| Parameter    | Type                         | Description        |
|--------------|------------------------------|--------------------|
| `packet`     | `FileTransferProtocolPacket` | Target FTP packet. |
| `firstByte`  | `byte`                       | First data byte.   |
| `secondByte` | `byte`                       | Second data byte.  |

#### `MavlinkFtpHelper.WriteDataAsString`
| Parameter | Type                         | Description                                                           |
|-----------|------------------------------|-----------------------------------------------------------------------|
| `packet`  | `FileTransferProtocolPacket` | Target FTP packet.                                                    |
| `value`   | `ReadOnlySpan<char>`         | Characters to encode with `FtpEncoding` (at most `MaxDataSize` bytes). |

#### `MavlinkFtpHelper.ReadData`
| Parameter | Type                         | Description                                                  |
|-----------|------------------------------|--------------------------------------------------------------|
| `packet`  | `FileTransferProtocolPacket` | Source FTP packet.                                           |
| `data`    | `ReadOnlySpan<byte>`         | Outputs a read-only span over the data section (`out`).      |

| Parameter | Type                         | Description                                                  |
|-----------|------------------------------|--------------------------------------------------------------|
| `packet`  | `FileTransferProtocolPacket` | Source FTP packet.                                           |
| `data`    | `IBufferWriter<byte>`        | Destination buffer writer (advanced by the bytes copied).    |

| Parameter | Type                         | Description                                                                   |
|-----------|------------------------------|-------------------------------------------------------------------------------|
| `packet`  | `FileTransferProtocolPacket` | Source FTP packet.                                                            |
| `data`    | `Memory<byte>`               | Destination memory buffer (must be at least `ReadSize()` bytes long).         |

#### `MavlinkFtpHelper.ReadDataAsString`
| Parameter | Type                         | Description        |
|-----------|------------------------------|--------------------|
| `packet`  | `FileTransferProtocolPacket` | Source FTP packet. |

| Parameter | Type                         | Description                  |
|-----------|------------------------------|------------------------------|
| `packet`  | `FileTransferProtocolPacket` | Source FTP packet.           |
| `buffer`  | `Memory<char>`               | Destination character buffer. |

| Parameter | Type                         | Description                |
|-----------|------------------------------|----------------------------|
| `packet`  | `FileTransferProtocolPacket` | Source FTP packet.         |
| `buffer`  | `Span<char>`                 | Destination character span. |

| Parameter | Type                         | Description                         |
|-----------|------------------------------|-------------------------------------|
| `packet`  | `FileTransferProtocolPacket` | Source FTP packet.                  |
| `data`    | `IBufferWriter<char>`        | Destination character buffer writer. |

### [FtpOpcode](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Ftp/MavlinkFtpHelper.cs#L860)

MAVLink FTP operation and response opcodes (`byte`) stored in byte `3` (`opcode`) and byte `5` (`req_opcode`) of the FTP payload header.

| Value              | Numeric value | Description                                                                                            |
|--------------------|---------------|--------------------------------------------------------------------------------------------------------|
| `None`             | `0`           | Ignored, always ACKed.                                                                                 |
| `TerminateSession` | `1`           | Terminates an open session, closes the associated file, and frees the session ID for reuse.            |
| `ResetSessions`    | `2`           | Terminates all open sessions, closes all open files, and clears server state.                          |
| `ListDirectory`    | `3`           | Lists directory entries at a path starting from `offset`; ends with a NAK (`EOF`) past the last entry. |
| `OpenFileRO`       | `4`           | Opens a file for reading and returns the allocated session ID and file size in the ACK payload.        |
| `ReadFile`         | `5`           | Seeks to `offset` in an open read session and reads the requested number of bytes.                     |
| `CreateFile`       | `6`           | Creates a file for writing and returns the allocated session ID (handling of existing files depends on the server).                    |
| `WriteFile`        | `7`           | Writes bytes at `offset` into an open write session.                                                   |
| `RemoveFile`       | `8`           | Deletes the file at the specified path.                                                                |
| `CreateDirectory`  | `9`           | Creates a directory at the specified path.                                                             |
| `RemoveDirectory`  | `10`          | Deletes an empty directory at the specified path.                                                      |
| `OpenFileWO`       | `11`          | Opens a file for writing and returns the allocated session ID (creating missing files depends on the server).                          |
| `TruncateFile`     | `12`          | Truncates the file at the specified path to the length given in `offset`.                              |
| `Rename`           | `13`          | Renames a file or directory from source path to destination path (`path1\0path2`).                     |
| `CalcFileCRC32`    | `14`          | Calculates the CRC32 checksum of the file at the specified path and returns it in the ACK payload.     |
| `BurstReadFile`    | `15`          | Streams chunks of a file without per-packet ACKs until `burst_complete` is set to `1`.                 |
| `Ack`              | `128`         | Positive acknowledgement response.                                                                     |
| `Nak`              | `129`         | Negative acknowledgement (error) response; `data[0]` contains a [`NackError`](#nackerror) code.        |

### [NackError](https://github.com/asv-soft/asv-mavlink/blob/main/src/Asv.Mavlink/Microservices/Ftp/MavlinkFtpHelper.cs#L987)

Error codes (`ushort`, transmitted as a single byte in `data[0]`) returned in `FtpOpcode.Nak` responses.
When the error code is `FailErrno`, `data[1]` carries a server-specific filesystem error number and the payload `size` is `2` (otherwise `1`).

| Value                 | Numeric value | Description                                                                             |
|-----------------------|---------------|-----------------------------------------------------------------------------------------|
| `None`                | `0`           | No error occurred.                                                                      |
| `Fail`                | `1`           | Unknown failure.                                                                        |
| `FailErrno`           | `2`           | Command failed with an OS/filesystem error number in `data[1]`.                         |
| `InvalidDataSize`     | `3`           | Payload size is invalid.                                                                |
| `InvalidSession`      | `4`           | Session is not currently open.                                                          |
| `NoSessionsAvailable` | `5`           | All available sessions are already in use.                                              |
| `EOF`                 | `6`           | Offset is past the end of the file or directory listing (`ReadFile` / `ListDirectory`). |
| `UnknownCommand`      | `7`           | Unknown command or opcode.                                                              |
| `FileExists`          | `8`           | File or directory already exists.                                                       |
| `FileProtected`       | `9`           | File or directory is write-protected.                                                   |
| `FileNotFound`        | `10`          | File or directory could not be found.                                                   |
