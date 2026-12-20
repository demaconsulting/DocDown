using System.Buffers.Binary;

namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     Recomputes the CRC-32 of the stored (uncompressed) entries of a zip package, so a mutation of an entry's bytes
///     reaches the parser of the entry instead of stopping at the checksum.
/// </summary>
/// <remarks>
///     <para>
///         The seeds of the Office targets are packages re-packed with stored entries, so their XML is visible to the
///         mutations and the dictionaries. A zip reader that validates the CRC-32 of an entry rejects almost every such
///         mutation as a damaged entry, and the fuzzer would then explore the checksum check instead of the Open XML
///         and Visio parsers. The Office targets therefore repair the checksums of the input before writing it, the way
///         a fuzzer for any format protected by a checksum normalizes its input. A damaged checksum itself is the zip
///         library's concern and is not fuzzed.
///     </para>
///     <para>
///         The repair is best effort and never throws, whatever the input: it walks the central directory, and for
///         each entry stored with method 0 whose local header and data lie inside the input and whose sizes agree,
///         writes the CRC-32 of the data into the central directory entry and the local header. Every offset and
///         length read from the input is bounded against the input before it is used. Anything it cannot follow (an
///         input shorter than the end record, no end record, a header or data range outside the input, a truncated or
///         ZIP64 entry, a deflated entry) is left as it is. Pure and thread-safe; the input is not modified.
///     </para>
/// </remarks>
internal static class ZipCrcRepair
{
    /// <summary>The signature of the end of central directory record.</summary>
    private const uint EndOfCentralDirectorySignature = 0x06054B50;

    /// <summary>The signature of a central directory file header.</summary>
    private const uint CentralHeaderSignature = 0x02014B50;

    /// <summary>The signature of a local file header.</summary>
    private const uint LocalHeaderSignature = 0x04034B50;

    /// <summary>The fixed length of the end of central directory record, without its comment.</summary>
    private const int EndOfCentralDirectoryLength = 22;

    /// <summary>The longest comment the end of central directory record can carry.</summary>
    private const int MaxCommentLength = ushort.MaxValue;

    /// <summary>The fixed length of a central directory file header, without its variable fields.</summary>
    private const int CentralHeaderLength = 46;

    /// <summary>The fixed length of a local file header, without its variable fields.</summary>
    private const int LocalHeaderLength = 30;

    /// <summary>The size value that marks a ZIP64 entry, whose real sizes are in an extra field.</summary>
    private const uint Zip64Marker = uint.MaxValue;

    /// <summary>The CRC-32 lookup table for the reflected polynomial 0xEDB88320 used by zip.</summary>
    private static readonly uint[] Table = BuildTable();

    /// <summary>
    ///     Returns a copy of a zip package with the CRC-32 of every repairable stored entry recomputed.
    /// </summary>
    /// <param name="data">The bytes of the package; any bytes are accepted.</param>
    /// <returns>A copy of <paramref name="data"/>, with the checksums of its stored entries recomputed where possible.</returns>
    internal static byte[] Repair(ReadOnlySpan<byte> data)
    {
        // An input shorter than the end record cannot be a package; it is returned before any offset is computed
        var bytes = data.ToArray();
        if (bytes.Length < EndOfCentralDirectoryLength)
        {
            return bytes;
        }

        var end = FindEndOfCentralDirectory(bytes);
        if (end < 0)
        {
            return bytes;
        }

        // Walk the central directory and repair each stored entry it describes; every header is bounded against the
        // input before it is read, and the walk stops at the first header that is not wholly inside the input
        var entries = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(end + 10));
        long position = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(end + 16));
        for (var entry = 0; entry < entries; entry++)
        {
            if (!Fits(bytes, position, CentralHeaderLength)
                || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)position)) != CentralHeaderSignature)
            {
                break;
            }

            var header = (int)position;
            RepairEntry(bytes, header);
            position = header + (long)CentralHeaderLength
                       + BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(header + 28))
                       + BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(header + 30))
                       + BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(header + 32));
        }

        return bytes;
    }

    /// <summary>
    ///     Computes the CRC-32 of bytes as zip defines it.
    /// </summary>
    /// <param name="data">The bytes.</param>
    /// <returns>The CRC-32.</returns>
    internal static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        foreach (var value in data)
        {
            crc = Table[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        return ~crc;
    }

    /// <summary>
    ///     Repairs the checksum of the entry a central directory header describes, when it is stored and inside the input.
    /// </summary>
    /// <param name="bytes">The bytes of the package, repaired in place.</param>
    /// <param name="header">The offset of the central directory header, whose fixed part lies inside the input.</param>
    private static void RepairEntry(byte[] bytes, int header)
    {
        var method = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(header + 10));
        var compressed = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(header + 20));
        var uncompressed = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(header + 24));
        long local = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(header + 42));
        if (method != 0 || compressed != uncompressed || compressed == Zip64Marker
            || !Fits(bytes, local, LocalHeaderLength)
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)local)) != LocalHeaderSignature)
        {
            return;
        }

        // The data follows the local header and its own name and extra field, and must lie wholly inside the input
        var start = local + LocalHeaderLength
                    + BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan((int)local + 26))
                    + BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan((int)local + 28));
        if (!Fits(bytes, start, compressed))
        {
            return;
        }

        var crc = Crc32(bytes.AsSpan((int)start, (int)compressed));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(header + 16), crc);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan((int)local + 14), crc);
    }

    /// <summary>
    ///     Finds the end of central directory record, searching back from the end over the longest possible comment.
    /// </summary>
    /// <param name="bytes">The bytes of the package.</param>
    /// <returns>The offset of the record, or -1 when there is none.</returns>
    /// <remarks>The caller guarantees the input is at least as long as the record, so every candidate offset is valid.</remarks>
    private static int FindEndOfCentralDirectory(byte[] bytes)
    {

        var lowest = Math.Max(0, bytes.Length - EndOfCentralDirectoryLength - MaxCommentLength);
        for (var offset = bytes.Length - EndOfCentralDirectoryLength; offset >= lowest; offset--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset)) == EndOfCentralDirectorySignature)
            {
                return offset;
            }
        }

        return -1;
    }

    /// <summary>
    ///     Determines whether a range of bytes, given by an offset and a length read from the input, lies wholly
    ///     inside the input.
    /// </summary>
    /// <param name="bytes">The bytes of the package.</param>
    /// <param name="offset">The start of the range; any value, including a negative one.</param>
    /// <param name="length">The length of the range.</param>
    /// <returns>True when the whole range lies inside <paramref name="bytes"/>.</returns>
    private static bool Fits(byte[] bytes, long offset, long length) =>
        offset >= 0 && length >= 0 && offset + length <= bytes.Length;

    /// <summary>
    ///     Builds the CRC-32 lookup table.
    /// </summary>
    /// <returns>The 256 table entries.</returns>
    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint index = 0; index < table.Length; index++)
        {
            var value = index;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320 ^ (value >> 1) : value >> 1;
            }

            table[index] = value;
        }

        return table;
    }
}
