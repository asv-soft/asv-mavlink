using System;
using System.Buffers;
using System.Collections.Immutable;
using System.IO.Abstractions;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Asv.Cfg;
using Asv.Mavlink.Common;

namespace Asv.Mavlink;

/// <summary>
/// Provides constants, path and directory-entry utilities, low-level <see cref="FileTransferProtocolPacket"/>
/// payload accessors, error formatting, and server registration helpers for the MAVLink FTP microservice.
/// </summary>
public static class MavlinkFtpHelper
{
    /// <summary>
    /// Base MAVLink FTP microservice type identifier (<c>"FTP"</c>).
    /// </summary>
    public const string FtpMicroserviceName = "FTP";

    /// <summary>
    /// Extended MAVLink FTP microservice type identifier (<c>"FTPEX"</c>).
    /// </summary>
    public const string FtpMicroserviceExName = "FTPEX";
    
    /// <summary>
    /// Path separator character used in MAVLink FTP paths (<c>'/'</c>).
    /// </summary>
    public const char DirectorySeparator = '/';

    /// <summary>
    /// Maximum size, in bytes, of the data section inside a single MAVLink FTP packet payload (<c>239</c>).
    /// </summary>
    public const byte MaxDataSize = 239;

    /// <summary>
    /// Separator character between a file name and its size in <see cref="FtpOpcode.ListDirectory"/> responses (<c>'\t'</c>).
    /// </summary>
    public const char FileSizeSeparator = '\t';

    /// <summary>
    /// Entry prefix character indicating a directory in <see cref="FtpOpcode.ListDirectory"/> responses (<c>'D'</c>).
    /// </summary>
    public const char DirectoryChar = 'D';

    /// <summary>
    /// Entry prefix character indicating a file in <see cref="FtpOpcode.ListDirectory"/> responses (<c>'F'</c>).
    /// </summary>
    public const char FileChar = 'F';

    /// <summary>
    /// Null terminator character separating entries or paths in MAVLink FTP payloads (<c>'\0'</c>).
    /// </summary>
    public const char PathSeparator = '\0';

    /// <summary>
    /// Relative directory name representing the current directory.
    /// </summary>
    public const string SpecialPathCurrent = ".";

    /// <summary>
    /// Relative directory name representing the parent directory.
    /// </summary>
    public const string SpecialPathBack = "..";

    /// <summary>
    /// Set of special relative directory names (<see cref="SpecialPathCurrent"/> and <see cref="SpecialPathBack"/>) ignored during directory traversal.
    /// </summary>
    public static readonly ImmutableHashSet<string> IgnorePaths =
        new[] { SpecialPathCurrent, SpecialPathBack }.ToImmutableHashSet();

    /// <summary>
    /// Validates that a remote file path is not null or whitespace and fits within <see cref="MaxDataSize"/> bytes
    /// when encoded with <see cref="FtpEncoding"/>.
    /// </summary>
    /// <param name="path">Remote file path to validate.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> is empty or consists only of white-space characters.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the encoded length of <paramref name="path"/> exceeds <see cref="MaxDataSize"/>.</exception>
    public static void CheckFilePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (FtpEncoding.GetByteCount(path) > MaxDataSize)
        {
            throw new ArgumentOutOfRangeException(nameof(path), $"Max path size is {MaxDataSize}");
        }
    }


    /// <summary>
    /// Validates that a remote folder path fits within <see cref="MaxDataSize"/> bytes when encoded with <see cref="FtpEncoding"/>.
    /// </summary>
    /// <param name="path">Remote folder path to validate.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the encoded length of <paramref name="path"/> exceeds <see cref="MaxDataSize"/>.</exception>
    public static void CheckFolderPath(ReadOnlySpan<char> path)
    {
        if (FtpEncoding.GetByteCount(path) > MaxDataSize)
        {
            throw new ArgumentOutOfRangeException(nameof(path), $"Max path size is {MaxDataSize}");
        }
    }

    /// <summary>
    /// Determines whether the specified path represents the FTP root directory (<c>"/"</c>) after trimming surrounding whitespace.
    /// </summary>
    /// <param name="path">Remote path to check.</param>
    /// <returns><see langword="true"/> if <paramref name="path"/> represents the root directory; otherwise, <see langword="false"/>.</returns>
    public static bool IsRootPath(ReadOnlySpan<char> path) => path.Trim() is [DirectorySeparator];

    /// <summary>
    /// Creates a canonical <see cref="FtpDirectory"/> entry from a directory path string.
    /// </summary>
    /// <param name="path">Directory path (with or without a trailing <see cref="DirectorySeparator"/>).</param>
    /// <returns>An <see cref="IFtpEntry"/> describing the directory with normalized parent path, name, and canonical path.</returns>
    public static IFtpEntry CreateFtpDirectoryFromPath(string path)
    {
        var span = path.AsSpan();
        if (IsRootPath(span))
        {
            return new FtpDirectory(string.Empty);
        }

        span = span.TrimEnd(DirectorySeparator);
        var index = span.LastIndexOf(DirectorySeparator);
        return index == -1
            ? new FtpDirectory(span.ToString())
            : new FtpDirectory(span[(index + 1)..].ToString(), span[..(index + 1)].ToString());
    }

    /// <summary>
    /// Parses the next null-terminated directory or file entry from a <see cref="FtpOpcode.ListDirectory"/> character sequence.
    /// </summary>
    /// <param name="rdr">Sequence reader positioned within the decoded directory listing payload.</param>
    /// <param name="parentPath">Parent directory path assigned to the parsed entry.</param>
    /// <param name="entry">When this method returns <see langword="true"/>, contains the parsed <see cref="FtpDirectory"/> or <see cref="FtpFile"/>; otherwise, <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if an entry was parsed; <see langword="false"/> if no complete null-terminated entry remains.</returns>
    /// <remarks>
    /// Empty segments, unknown entry type prefixes, and file records missing <see cref="FileSizeSeparator"/> are skipped.
    /// </remarks>
    public static bool ParseFtpEntry(ref SequenceReader<char> rdr, string parentPath, out IFtpEntry? entry)
    {
        entry = null;
        while (true)
        {
            if (rdr.TryReadTo(out ReadOnlySpan<char> line, PathSeparator) == false) return false;
            if (line.IsEmpty) continue;
            switch (line[0])
            {
                case DirectoryChar:
                    line = line[1..];
                    if (line.IsEmpty) continue;
                    entry = new FtpDirectory(line.Trim().ToString(), parentPath);
                    return true;
                case FileChar:
                    line = line[1..];
                    if (line.IsEmpty) continue;
                    var tabIndex = line.IndexOf(FileSizeSeparator);
                    if (tabIndex == -1) continue;
                    entry = new FtpFile(line[..tabIndex].Trim(DirectorySeparator).ToString(),
                        uint.Parse(line[(tabIndex + 1)..]), parentPath);
                    return true;
            }
        }
    }
    
    /// <summary>
    /// Resolves <paramref name="relative"/> against <paramref name="root"/> and validates the resulting path prefix against <paramref name="root"/>.
    /// Throws <see cref="ArgumentException"/> when the normalized path does not start with the normalized root path.
    /// </summary>
    /// <param name="fs">IFileSystem abstraction (allows easy mocking in unit tests).</param>
    /// <param name="root">Root directory.</param>
    /// <param name="relative">User‑supplied path. May start with '/'.</param>
    /// <returns>Full, normalized path resolved under <paramref name="root"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="fs"/>, <paramref name="root"/>, or <paramref name="relative"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="root"/> or <paramref name="relative"/> is empty/whitespace, or when the resolved path fails the <paramref name="root"/> prefix check.</exception>
    public static string MakeFullPath(this IFileSystem fs, string relative, string root)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(relative);

        var rootFull = fs.Path.GetFullPath(root).TrimEnd(
            fs.Path.DirectorySeparatorChar,
            fs.Path.AltDirectorySeparatorChar);

        var rel = relative.TrimStart(
            fs.Path.DirectorySeparatorChar,
            fs.Path.AltDirectorySeparatorChar);

        var combined = fs.Path.Combine(rootFull, rel);
        var full = fs.Path.GetFullPath(combined);

        if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                new StringBuilder().Append("Path '")
                    .Append(relative)
                    .Append("' escapes root directory '")
                    .Append(root)
                    .Append("'.")
                    .ToString(), nameof(relative));
        }

        return full;
    }
    
    /// <summary>
    /// Combines two MAVLink FTP path segments using <see cref="DirectorySeparator"/> without duplicating the joining separator.
    /// </summary>
    /// <param name="path1">First path segment.</param>
    /// <param name="path2">Second path segment.</param>
    /// <returns>The combined FTP path, or the non-empty segment if either input is <see langword="null"/> or empty.</returns>
    public static string Combine(string path1, string path2)
    {
        if (string.IsNullOrEmpty(path1)) return path2;
        if (string.IsNullOrEmpty(path2)) return path1;

        if (path1.EndsWith(DirectorySeparator) && path2.StartsWith(DirectorySeparator))
        {
            return path1 + path2[1..];
        }

        if (!path1.EndsWith(DirectorySeparator) && !path2.StartsWith(DirectorySeparator))
        {
            return path1 + DirectorySeparator + path2;
        }

        return path1 + path2;
    }

    /// <summary>
    /// Extracts the trailing segment after the last <see cref="DirectorySeparator"/> from an FTP path.
    /// </summary>
    /// <param name="path">Remote FTP path.</param>
    /// <returns>
    /// The substring after the last <see cref="DirectorySeparator"/>, <see cref="string.Empty"/> if <paramref name="path"/> is
    /// <see langword="null"/> or empty, or <paramref name="path"/> itself if it contains no separator.
    /// </returns>
    public static string GetFileName(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return string.Empty;
        }
        var index = path.LastIndexOf(DirectorySeparator);
        if (index == -1)
        {
            return path;
        }
        return path[(index + 1)..];
    }

    /// <summary>
    /// Gets the text encoding used for MAVLink FTP paths and directory listings (<see cref="Encoding.ASCII"/>).
    /// </summary>
    public static Encoding FtpEncoding { get; } = Encoding.ASCII;

    /// <summary>
    /// Writes the 16-bit sequence number into the FTP payload header (bytes 0–1).
    /// </summary>
    /// <param name="packet">Target <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="seqNumber">Sequence number to write.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteSequenceNumber(this FileTransferProtocolPacket packet, in ushort seqNumber)
    {
        Unsafe.As<byte, ushort>(ref packet.Payload.Payload[0]) = seqNumber;
    }

    /// <summary>
    /// Reads the 16-bit sequence number from the FTP payload header (bytes 0–1).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="seqNumber">When this method returns, contains the sequence number.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReadSequenceNumber(this FileTransferProtocolPacket packet, out ushort seqNumber)
    {
        seqNumber = Unsafe.As<byte, ushort>(ref packet.Payload.Payload[0]);
    }

    /// <summary>
    /// Reads the 16-bit sequence number from the FTP payload header (bytes 0–1).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <returns>The sequence number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort ReadSequenceNumber(this FileTransferProtocolPacket packet)
    {
        return Unsafe.As<byte, ushort>(ref packet.Payload.Payload[0]);
    }


    /// <summary>
    /// Writes the session identifier into the FTP payload header (byte 2).
    /// </summary>
    /// <param name="packet">Target <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="session">Session identifier to write.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteSession(this FileTransferProtocolPacket packet, in byte session)
    {
        packet.Payload.Payload[2] = session;
    }

    /// <summary>
    /// Reads the session identifier from the FTP payload header (byte 2).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="session">When this method returns, contains the session identifier.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReadSession(this FileTransferProtocolPacket packet, out byte session)
    {
        session = packet.Payload.Payload[2];
    }

    /// <summary>
    /// Reads the session identifier from the FTP payload header (byte 2).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <returns>The session identifier.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadSession(this FileTransferProtocolPacket packet)
    {
        return packet.Payload.Payload[2];
    }

    /// <summary>
    /// Writes the FTP command or response opcode into the FTP payload header (byte 3).
    /// </summary>
    /// <param name="packet">Target <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="ftpOpcode">Opcode to write.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteOpcode(this FileTransferProtocolPacket packet, in FtpOpcode ftpOpcode)
    {
        packet.Payload.Payload[3] = (byte)ftpOpcode;
    }

    /// <summary>
    /// Reads the FTP command or response opcode from the FTP payload header (byte 3).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="ftpOpcode">When this method returns, contains the opcode.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReadOpcode(this FileTransferProtocolPacket packet, out FtpOpcode ftpOpcode)
    {
        ftpOpcode = (FtpOpcode)packet.Payload.Payload[3];
    }

    /// <summary>
    /// Reads the FTP command or response opcode from the FTP payload header (byte 3).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <returns>The FTP opcode.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FtpOpcode ReadOpcode(this FileTransferProtocolPacket packet)
    {
        return (FtpOpcode)packet.Payload.Payload[3];
    }

    /// <summary>
    /// Writes the payload <c>size</c> field (byte 4): data section length, or requested byte count for read requests.
    /// </summary>
    /// <param name="packet">Target <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="size">Size value in bytes (up to <see cref="MaxDataSize"/>).</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteSize(this FileTransferProtocolPacket packet, in byte size)
    {
        packet.Payload.Payload[4] = size;
    }

    /// <summary>
    /// Reads the payload <c>size</c> field (byte 4): data section length, or requested byte count for read requests.
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="size">When this method returns, contains the size value in bytes.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReadSize(this FileTransferProtocolPacket packet, out byte size)
    {
        size = packet.Payload.Payload[4];
    }

    /// <summary>
    /// Reads the payload <c>size</c> field (byte 4): data section length, or requested byte count for read requests.
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <returns>The size value in bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadSize(this FileTransferProtocolPacket packet)
    {
        return packet.Payload.Payload[4];
    }

    /// <summary>
    /// Writes the originating request opcode (<c>req_opcode</c>) into the FTP payload header (byte 5).
    /// </summary>
    /// <param name="packet">Target <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="offset">Originating request opcode to write.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteOriginOpCode(this FileTransferProtocolPacket packet, in FtpOpcode offset)
    {
        packet.Payload.Payload[5] = (byte)offset;
    }

    /// <summary>
    /// Reads the originating request opcode (<c>req_opcode</c>) from the FTP payload header (byte 5).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="offset">When this method returns, contains the originating request opcode.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReadOriginOpCode(this FileTransferProtocolPacket packet, out FtpOpcode offset)
    {
        offset = (FtpOpcode)packet.Payload.Payload[5];
    }

    /// <summary>
    /// Reads the originating request opcode (<c>req_opcode</c>) from the FTP payload header (byte 5).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <returns>The originating request opcode.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FtpOpcode ReadOriginOpCode(this FileTransferProtocolPacket packet)
    {
        return (FtpOpcode)packet.Payload.Payload[5];
    }

    /// <summary>
    /// Writes the <c>burst_complete</c> flag into the FTP payload header (byte 6).
    /// </summary>
    /// <param name="packet">Target <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="complete">Non-zero (<c>1</c>) if the burst read is complete; <c>0</c> otherwise.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteBurstComplete(this FileTransferProtocolPacket packet, in byte complete)
    {
        packet.Payload.Payload[6] = complete;
    }

    /// <summary>
    /// Reads the raw <c>burst_complete</c> byte from the FTP payload header (byte 6).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="complete">When this method returns, contains the raw <c>burst_complete</c> value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReadBurstComplete(this FileTransferProtocolPacket packet, out byte complete)
    {
        complete = packet.Payload.Payload[6];
    }

    /// <summary>
    /// Reads the <c>burst_complete</c> flag from the FTP payload header (byte 6) as a boolean.
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <returns><see langword="true"/> if the <c>burst_complete</c> byte is non-zero; otherwise, <see langword="false"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool ReadBurstComplete(this FileTransferProtocolPacket packet)
    {
        return packet.Payload.Payload[6] != 0;
    }

    /// <summary>
    /// Writes the reserved padding byte into the FTP payload header (byte 7).
    /// </summary>
    /// <param name="packet">Target <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="padding">Padding byte value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WritePadding(this FileTransferProtocolPacket packet, in byte padding)
    {
        packet.Payload.Payload[7] = padding;
    }

    /// <summary>
    /// Reads the reserved padding byte from the FTP payload header (byte 7).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="padding">When this method returns, contains the padding byte value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReadPadding(this FileTransferProtocolPacket packet, out byte padding)
    {
        padding = packet.Payload.Payload[7];
    }

    /// <summary>
    /// Reads the reserved padding byte from the FTP payload header (byte 7).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <returns>The padding byte value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadPadding(this FileTransferProtocolPacket packet)
    {
        return packet.Payload.Payload[7];
    }

    /// <summary>
    /// Writes the 32-bit file or directory offset into the FTP payload header (bytes 8–11).
    /// </summary>
    /// <param name="packet">Target <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="offset">Offset value to write.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteOffset(this FileTransferProtocolPacket packet, in uint offset)
    {
        Unsafe.As<byte, uint>(ref packet.Payload.Payload[8]) = offset;
    }

    /// <summary>
    /// Reads the 32-bit file or directory offset from the FTP payload header (bytes 8–11).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="offset">When this method returns, contains the offset value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReadOffset(this FileTransferProtocolPacket packet, out uint offset)
    {
        offset = Unsafe.As<byte, uint>(ref packet.Payload.Payload[8]);
    }

    /// <summary>
    /// Reads the 32-bit file or directory offset from the FTP payload header (bytes 8–11).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <returns>The offset value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ReadOffset(this FileTransferProtocolPacket packet)
    {
        return Unsafe.As<byte, uint>(ref packet.Payload.Payload[8]);
    }

    #region Data section

    /// <summary>
    /// Copies raw bytes into the FTP payload data section (starting at byte 12) and updates the header <c>size</c> field.
    /// </summary>
    /// <param name="packet">Target <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="data">Source bytes to copy (at most <see cref="MaxDataSize"/> bytes).</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteData(this FileTransferProtocolPacket packet, in ReadOnlySpan<byte> data)
    {
        data.CopyTo(packet.Payload.Payload.AsSpan(12));
        packet.WriteSize((byte)data.Length);
    }

    /// <summary>
    /// Writes a single byte into the FTP payload data section (byte 12) and sets the header <c>size</c> to <c>1</c>.
    /// </summary>
    /// <param name="packet">Target <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="firstByte">Byte value to write (for example, a <see cref="NackError"/> code).</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteDataAsByte(this FileTransferProtocolPacket packet, in byte firstByte)
    {
        packet.Payload.Payload[12] = firstByte;
        packet.WriteSize(sizeof(byte));
    }

    /// <summary>
    /// Writes a 32-bit signed integer into the FTP payload data section (bytes 12–15) and sets the header <c>size</c> to <c>4</c>.
    /// </summary>
    /// <param name="packet">Target <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="data">32-bit signed integer value to write.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteDataAsInt(this FileTransferProtocolPacket packet, in int data)
    {
        var byteArr = new ReadOnlySpan<byte>(BitConverter.GetBytes(data));
        byteArr.CopyTo(packet.Payload.Payload.AsSpan(12));
        packet.WriteSize(sizeof(int));
    }

    /// <summary>
    /// Writes two bytes into the FTP payload data section (bytes 12–13) and sets the header <c>size</c> to <c>2</c>
    /// (for example, <see cref="NackError.FailErrno"/> and its filesystem error code).
    /// </summary>
    /// <param name="packet">Target <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="firstByte">First data byte.</param>
    /// <param name="secondByte">Second data byte.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteDataAsTwoByte(this FileTransferProtocolPacket packet, in byte firstByte, in byte secondByte)
    {
        packet.Payload.Payload[12] = firstByte;
        packet.Payload.Payload[12] = secondByte;
        packet.WriteSize(sizeof(byte) * 2);
    }

    /// <summary>
    /// Returns a read-only span covering the FTP payload data section (starting at byte 12) sized by the header <c>size</c> field.
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="data">When this method returns, contains a span over the packet's data bytes.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReadData(this FileTransferProtocolPacket packet, out ReadOnlySpan<byte> data)
    {
        var size = packet.ReadSize();
        data = packet.Payload.Payload.AsSpan(12, size);
    }

    /// <summary>
    /// Copies the FTP payload data section into an <see cref="IBufferWriter{T}"/> and advances it by the number of bytes read.
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="data">Destination buffer writer.</param>
    /// <returns>Number of bytes copied from the packet.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadData(this FileTransferProtocolPacket packet, IBufferWriter<byte> data)
    {
        var size = packet.ReadSize();
        var buffer = data.GetSpan(size);
        packet.Payload.Payload.AsSpan(12, size).CopyTo(buffer);
        data.Advance(size);
        return size;
    }

    /// <summary>
    /// Copies the FTP payload data section into the specified <see cref="Memory{T}"/> buffer.
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="data">Destination memory buffer (must be at least <see cref="ReadSize(FileTransferProtocolPacket)"/> bytes long).</param>
    /// <returns>Number of bytes copied from the packet.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadData(this FileTransferProtocolPacket packet, Memory<byte> data)
    {
        var size = packet.ReadSize();
        packet.Payload.Payload.AsSpan(12, size).CopyTo(data.Span);
        return size;
    }

    /// <summary>
    /// Reads the first byte of the FTP payload data section (byte 12, typically a <see cref="NackError"/> code).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <returns>The byte at payload offset 12.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadDataFirstByte(this FileTransferProtocolPacket packet)
    {
        return packet.Payload.Payload[12];
    }

    /// <summary>
    /// Reads the second byte of the FTP payload data section (byte 13, typically the filesystem error code for <see cref="NackError.FailErrno"/>).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <returns>The byte at payload offset 13.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadDataSecondByte(this FileTransferProtocolPacket packet)
    {
        return packet.Payload.Payload[13];
    }


    /// <summary>
    /// Decodes the FTP payload data section as a string using <see cref="FtpEncoding"/>.
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <returns>The decoded string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string ReadDataAsString(this FileTransferProtocolPacket packet)
    {
        var size = packet.ReadSize();
        return FtpEncoding.GetString(new ReadOnlySpan<byte>(packet.Payload.Payload, 12, size));
    }

    /// <summary>
    /// Decodes the FTP payload data section into a <see cref="Memory{T}"/> character buffer using <see cref="FtpEncoding"/>.
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="buffer">Destination character buffer.</param>
    /// <returns>Number of characters written to <paramref name="buffer"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadDataAsString(this FileTransferProtocolPacket packet, Memory<char> buffer)
    {
        var size = packet.ReadSize();
        return (byte)FtpEncoding.GetChars(new ReadOnlySpan<byte>(packet.Payload.Payload, 12, size), buffer.Span);
    }

    /// <summary>
    /// Reads a 32-bit signed integer from the FTP payload data section (starting at byte 12, bounded by the header <c>size</c> field).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <returns>The decoded 32-bit signed integer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ReadDataAsInt(this FileTransferProtocolPacket packet)
    {
        var size = packet.ReadSize();
        ReadOnlySpan<byte> byteArr = packet.Payload.Payload.AsSpan(12, size);
        return BitConverter.ToInt32(byteArr);
    }

    /// <summary>
    /// Decodes the FTP payload data section into a <see cref="Span{T}"/> character buffer using <see cref="FtpEncoding"/>.
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="buffer">Destination character span.</param>
    /// <returns>Number of characters written to <paramref name="buffer"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadDataAsString(this FileTransferProtocolPacket packet, Span<char> buffer)
    {
        var size = packet.ReadSize();
        return (byte)FtpEncoding.GetChars(new ReadOnlySpan<byte>(packet.Payload.Payload, 12, size), buffer);
    }

    /// <summary>
    /// Decodes the FTP payload data section into an <see cref="IBufferWriter{T}"/> of characters using <see cref="FtpEncoding"/>.
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="data">Destination character buffer writer.</param>
    /// <returns>Number of characters written to <paramref name="data"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadDataAsString(this FileTransferProtocolPacket packet, IBufferWriter<char> data)
    {
        var size = packet.ReadSize();
        var span = new ReadOnlySpan<byte>(packet.Payload.Payload, 12, size);
        return (byte)FtpEncoding.GetChars(span, data);
    }

    /// <summary>
    /// Encodes a character span with <see cref="FtpEncoding"/>, writes the resulting bytes into the FTP payload data section (starting at byte 12),
    /// and updates the header <c>size</c> field.
    /// </summary>
    /// <param name="packet">Target <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="value">Characters to encode and write (at most <see cref="MaxDataSize"/> encoded bytes).</param>
    public static void WriteDataAsString(this FileTransferProtocolPacket packet, ReadOnlySpan<char> value)
    {
        var byteSize = FtpEncoding.GetByteCount(value);
        var pathArray = ArrayPool<byte>.Shared.Rent(byteSize);
        try
        {
            FtpEncoding.GetBytes(value, pathArray);
            var pathSpan = new ReadOnlySpan<byte>(pathArray, 0, byteSize);
            packet.WriteData(pathSpan);
            packet.WriteSize((byte)byteSize);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(pathArray);
        }
    }

    /// <summary>
    /// Writes a 32-bit unsigned integer into the FTP payload data section (bytes 12–15) and sets the header <c>size</c> to <c>4</c>.
    /// </summary>
    /// <param name="packet">Target <see cref="FileTransferProtocolPacket"/>.</param>
    /// <param name="value">32-bit unsigned integer value to write (for example, a file size or CRC32 checksum).</param>
    public static void WriteDataAsUint(this FileTransferProtocolPacket packet, uint value)
    {
        MemoryMarshal.Write(new Span<byte>(packet.Payload.Payload, 12, 4), value);
        packet.WriteSize(sizeof(uint));
    }

    /// <summary>
    /// Reads a 32-bit unsigned integer from the first four bytes of the FTP payload data section (bytes 12–15).
    /// </summary>
    /// <param name="packet">Source <see cref="FileTransferProtocolPacket"/>.</param>
    /// <returns>The 32-bit unsigned integer stored at payload offset 12.</returns>
    public static uint ReadDataAsUint(this FileTransferProtocolPacket packet)
    {
        return MemoryMarshal.Read<uint>(new ReadOnlySpan<byte>(packet.Payload.Payload, 12, 4));
    }

    #endregion


    /// <summary>
    /// Returns a human-readable error message corresponding to the specified <see cref="NackError"/> code.
    /// </summary>
    /// <param name="errorCode">MAVLink FTP NAK error code.</param>
    /// <returns>Description string for <paramref name="errorCode"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="errorCode"/> is not a defined <see cref="NackError"/> value.</exception>
    public static string GetErrorMessage(NackError errorCode)
    {
        return errorCode switch
        {
            NackError.None => "No error occurred.",
            NackError.Fail => "An unknown failure occurred.",
            NackError.FailErrno =>
                "The command failed, and an error number is sent back in PayloadHeader.data[1]. This is a file-system error number understood by the server's operating system.",
            NackError.InvalidDataSize => "The payload size is invalid.",
            NackError.InvalidSession => "The session is not currently open.",
            NackError.NoSessionsAvailable => "All available sessions are already in use.",
            NackError.EOF => "The offset is past the end of the file for ListDirectory and ReadFile commands.",
            NackError.UnknownCommand => "The command or opcode is unknown.",
            NackError.FileExists => "The file or directory already exists.",
            NackError.FileProtected => "The file or directory is write-protected.",
            NackError.FileNotFound => "The file or directory could not be found.",
            _ => throw new ArgumentOutOfRangeException(nameof(errorCode), errorCode, null)
        };
    }
    
    #region ServerFactory

    /// <summary>
    /// Registers <see cref="FtpServer"/> (<see cref="IFtpServer"/>) on the server device builder using
    /// <see cref="MavlinkFtpServerConfig"/> loaded from the device configuration.
    /// </summary>
    /// <param name="builder">Server device builder.</param>
    /// <returns>The same <paramref name="builder"/> instance for chaining.</returns>
    public static IServerDeviceBuilder RegisterFtp(this IServerDeviceBuilder builder)
    {
        builder.Register<IFtpServer>((identity, context,config) => new FtpServer(identity, config.Get<MavlinkFtpServerConfig>(), context));
        return builder;
    }
   
    /// <summary>
    /// Registers <see cref="FtpServer"/> (<see cref="IFtpServer"/>) on the server device builder with the specified configuration.
    /// </summary>
    /// <param name="builder">Server device builder.</param>
    /// <param name="config">FTP server configuration.</param>
    /// <returns>The same <paramref name="builder"/> instance for chaining.</returns>
    public static IServerDeviceBuilder RegisterFtp(this IServerDeviceBuilder builder, MavlinkFtpServerConfig config)
    {
        builder
            .Register<IFtpServer>((identity, context,_) =>  new FtpServer(identity,config,context));
        return builder;
    }
    
    /// <summary>
    /// Registers <see cref="FtpServerEx"/> (<see cref="IFtpServerEx"/>) on top of <see cref="IFtpServer"/> using
    /// <see cref="MavlinkFtpServerExConfig"/> loaded from the device configuration.
    /// </summary>
    /// <param name="builder">Server device builder.</param>
    /// <param name="fileSystem">Optional filesystem abstraction; defaults to the host OS filesystem when <see langword="null"/>.</param>
    /// <returns>The same <paramref name="builder"/> instance for chaining.</returns>
    public static IServerDeviceBuilder RegisterFtpEx(this IServerDeviceBuilder builder, IFileSystem? fileSystem = null)
    {
        builder
            .Register<IFtpServerEx, IFtpServer>((_, _, config, @base) => new FtpServerEx(@base, config.Get<MavlinkFtpServerExConfig>(), fileSystem));
        return builder;
    }
    
    /// <summary>
    /// Registers <see cref="FtpServerEx"/> (<see cref="IFtpServerEx"/>) on top of <see cref="IFtpServer"/> with the specified configuration.
    /// </summary>
    /// <param name="builder">Server device builder.</param>
    /// <param name="config">Extended FTP server configuration.</param>
    /// <param name="fileSystem">Optional filesystem abstraction; defaults to the host OS filesystem when <see langword="null"/>.</param>
    /// <returns>The same <paramref name="builder"/> instance for chaining.</returns>
    public static IServerDeviceBuilder RegisterFtpEx(this IServerDeviceBuilder builder, MavlinkFtpServerExConfig config, IFileSystem? fileSystem = null)
    {
        builder
            .Register<IFtpServerEx, IFtpServer>((_, _, _, @base) => new FtpServerEx(@base, config, fileSystem));
        return builder;
    }

    /// <summary>
    /// Resolves the registered <see cref="IFtpServer"/> service from the server device.
    /// </summary>
    /// <param name="factory">Server device instance.</param>
    /// <returns>The registered <see cref="IFtpServer"/> instance.</returns>
    public static IFtpServer GetFtp(this IServerDevice factory) 
        => factory.Get<IFtpServer>();

    /// <summary>
    /// Resolves the registered <see cref="IFtpServerEx"/> service from the server device.
    /// </summary>
    /// <param name="factory">Server device instance.</param>
    /// <returns>The registered <see cref="IFtpServerEx"/> instance.</returns>
    public static IFtpServerEx GetFtpEx(this IServerDevice factory) 
        => factory.Get<IFtpServerEx>();

    #endregion
}

/// <summary>
/// Enum representing various Opcodes used in the communication protocol.
/// </summary>
public enum FtpOpcode : byte
{
    /// <summary>
    /// None - Ignored, always ACKed.
    /// </summary>
    None = 0,

    /// <summary>
    /// TerminateSession - Terminates open Read session.
    /// Closes the file associated with the session and frees the session ID for re-use.
    /// </summary>
    TerminateSession = 1,

    /// <summary>
    /// ResetSessions - Terminates all open read sessions.
    /// Clears all state held by the drone (server); closes all open files, etc.
    /// Sends an ACK reply with no data.
    /// </summary>
    ResetSessions = 2,

    /// <summary>
    /// ListDirectory - Lists directory entry information (files, folders, etc.) in the specified path, starting from a specified entry index (offset).
    /// Response is an ACK packet with one or more entries on success, otherwise a NAK packet with an error code.
    /// Completion is indicated by a NACK with EOF in response to a requested index (offset) beyond the list of entries.
    /// The directory is closed after the operation, leaving no state on the server.
    /// </summary>
    ListDirectory = 3,

    /// <summary>
    /// OpenFileRO - Opens the file at the specified path for reading, returns the session ID.
    /// The path is stored in the payload data, and the drone opens the file (path) and allocates a session number.
    /// On success, an ACK packet contains the allocated session ID and the file size; on failure, a NAK packet contains error information.
    /// The file remains open after the operation and must eventually be closed by Reset or Terminate.
    /// </summary>
    OpenFileRO = 4,

    /// <summary>
    /// ReadFile - Reads a specified number of bytes from the file associated with a session.
    /// Seeks to the specified offset in the file and reads the specified number of bytes.
    /// Sends an ACK packet with the result buffer on success, otherwise a NAK packet with an error code.
    /// For short reads or reads beyond the end of the file, the size field in the ACK packet will indicate the actual number of bytes read.
    /// </summary>
    ReadFile = 5,

    /// <summary>
    /// CreateFile - Creates a file at the specified path for writing and returns the session ID.
    /// All parent directories must exist. If the file already exists, it is truncated.
    /// On success, an ACK packet contains the session ID; on failure, a NAK packet contains error information (e.g., FileExists).
    /// </summary>
    CreateFile = 6,

    /// <summary>
    /// WriteFile - Writes a specified number of bytes to the file associated with a session.
    /// Sends an ACK reply with no data on success, otherwise a NAK packet with an error code.
    /// </summary>
    WriteFile = 7,

    /// <summary>
    /// RemoveFile - Removes the file at the specified path.
    /// Sends an ACK reply with no data on success, otherwise a NAK packet with error information on failure.
    /// </summary>
    RemoveFile = 8,

    /// <summary>
    /// CreateDirectory - Creates a directory at the specified path.
    /// Sends an ACK reply with no data on success, otherwise a NAK packet with an error code.
    /// </summary>
    CreateDirectory = 9,

    /// <summary>
    /// RemoveDirectory - Removes a directory at the specified path.
    /// The directory must be empty.
    /// Sends an ACK reply with no data on success, otherwise a NAK packet with an error code.
    /// </summary>
    RemoveDirectory = 10,

    /// <summary>
    /// OpenFileWO - Opens the file at the specified path for writing, returns the session ID.
    /// The file is created if it does not exist.
    /// On success, an ACK packet contains the session ID; on failure, a NAK packet contains error information.
    /// The file remains open after the operation and must eventually be closed by Reset or Terminate.
    /// </summary>
    OpenFileWO = 11,

    /// <summary>
    /// TruncateFile - Truncates the file at the specified path to a given length.
    /// Sends an ACK reply with no data on success, otherwise a NAK packet with an error code.
    /// </summary>
    TruncateFile = 12,

    /// <summary>
    /// Rename - Renames the file from the specified source path to the destination path.
    /// Sends an ACK reply with no data on success, otherwise a NAK packet with an error code (e.g., if the source path does not exist).
    /// </summary>
    Rename = 13,

    /// <summary>
    /// CalcFileCRC32 - Calculates the CRC32 checksum for the file at the specified path.
    /// Sends an ACK reply with the checksum on success, otherwise a NAK packet with an error code.
    /// </summary>
    CalcFileCRC32 = 14,

    /// <summary>
    /// BurstReadFile - Burst-reads parts of a file.
    /// Messages in the burst are streamed (without ACK) until the burst is complete, as indicated by the burst_complete field set to 1.
    /// Dropped parts of the burst can be fetched using ReadFile.
    /// </summary>
    BurstReadFile = 15,

    /// <summary>
    /// Ack response
    /// </summary>
    Ack = 128,

    /// <summary>
    /// Nak response
    /// </summary>
    Nak = 129,
}

/// <summary>
/// Enum representing various error codes for the protocol.
/// NAK responses must include one of the errors codes listed below in the payload data[0] field.
/// An appropriate error code must be used if one is defined. If no appropriate error code exists, the Drone (server) may respond with Fail or FailErrno.
/// If the error code is FailErrno, then data[1] must additionally contain an error number. This error number is a file-system specific error code (understood by the server).
/// The payload size field must be set to either 1 or 2, depending on whether or not FailErrno is specified.
/// </summary>
public enum NackError : ushort
{
    /// <summary>
    /// None - No error occurred.
    /// </summary>
    None = 0,

    /// <summary>
    /// Fail - An unknown failure occurred.
    /// </summary>
    Fail = 1,

    /// <summary>
    /// FailErrno - The command failed, and an error number is sent back in PayloadHeader.data[1].
    /// This is a file-system error number understood by the server's operating system.
    /// </summary>
    FailErrno = 2,

    /// <summary>
    /// InvalidDataSize - The payload size is invalid.
    /// </summary>
    InvalidDataSize = 3,

    /// <summary>
    /// InvalidSession - The session is not currently open.
    /// </summary>
    InvalidSession = 4,

    /// <summary>
    /// NoSessionsAvailable - All available sessions are already in use.
    /// </summary>
    NoSessionsAvailable = 5,

    /// <summary>
    /// EOF - The offset is past the end of the file for ListDirectory and ReadFile commands.
    /// </summary>
    EOF = 6,

    /// <summary>
    /// UnknownCommand - The command or opcode is unknown.
    /// </summary>
    UnknownCommand = 7,

    /// <summary>
    /// FileExists - The file or directory already exists.
    /// </summary>
    FileExists = 8,

    /// <summary>
    /// FileProtected - The file or directory is write-protected.
    /// </summary>
    FileProtected = 9,

    /// <summary>
    /// FileNotFound - The file or directory could not be found.
    /// </summary>
    FileNotFound = 10
}