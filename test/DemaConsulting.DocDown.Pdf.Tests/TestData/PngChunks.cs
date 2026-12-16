using System.Buffers.Binary;
using System.Text;

namespace DemaConsulting.DocDown.Pdf.Tests.TestData;

/// <summary>
///     Reads the chunk structure of a PNG file, so a test can compare the image data a written PNG
///     carries with the compressed data the source PDF stored.
/// </summary>
/// <remarks>
///     A deliberately small reader of the PNG container only: it walks the length-type-data-CRC
///     chunks after the eight-byte signature and never inflates or interprets the image data, because
///     the point of the comparison is the compressed bytes themselves. Static, pure, and safe for
///     concurrent use.
/// </remarks>
public static class PngChunks
{
    /// <summary>The eight-byte signature every PNG file starts with.</summary>
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    ///     Lists the chunk types of a PNG file in file order.
    /// </summary>
    /// <param name="png">The PNG file bytes. Must not be null.</param>
    /// <returns>The four-letter chunk types, such as <c>IHDR</c>, <c>IDAT</c>, and <c>IEND</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="png"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidDataException">Thrown when the bytes are not a well-formed PNG chunk sequence.</exception>
    /// <remarks>Pure apart from the allocation.</remarks>
    public static IReadOnlyList<string> Types(byte[] png) => [.. Walk(png).Select(chunk => chunk.Type)];

    /// <summary>
    ///     Concatenates the data of every <c>IDAT</c> chunk of a PNG file.
    /// </summary>
    /// <param name="png">The PNG file bytes. Must not be null.</param>
    /// <returns>The PNG's compressed image data stream, exactly as the file stores it.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="png"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidDataException">Thrown when the bytes are not a well-formed PNG chunk sequence.</exception>
    /// <remarks>
    ///     A PNG may split its image data across several <c>IDAT</c> chunks; their concatenation is
    ///     the one zlib stream the format defines, so that is what is returned. Pure apart from the
    ///     allocation.
    /// </remarks>
    public static byte[] ImageData(byte[] png) =>
        [.. Walk(png).Where(chunk => chunk.Type == "IDAT").SelectMany(chunk => chunk.Data)];

    /// <summary>
    ///     Walks the chunks of a PNG file.
    /// </summary>
    /// <param name="png">The PNG file bytes. Must not be null.</param>
    /// <returns>Each chunk's type and data, in file order, through <c>IEND</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="png"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidDataException">Thrown when the signature is missing or a chunk overruns the file.</exception>
    /// <remarks>
    ///     Checks only the container framing, not the CRCs: a test that needs the bytes to be a valid
    ///     image decodes them with a real codec as well. Pure apart from the allocation.
    /// </remarks>
    private static List<(string Type, byte[] Data)> Walk(byte[] png)
    {
        ArgumentNullException.ThrowIfNull(png);
        if (png.Length < Signature.Length || !png.AsSpan(0, Signature.Length).SequenceEqual(Signature))
        {
            throw new InvalidDataException("The bytes do not start with the PNG signature.");
        }

        var chunks = new List<(string Type, byte[] Data)>();
        var offset = Signature.Length;
        while (offset + 12 <= png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset, 4));
            if (length < 0 || offset + 12L + length > png.Length)
            {
                throw new InvalidDataException("A PNG chunk overruns the file.");
            }

            var type = Encoding.ASCII.GetString(png, offset + 4, 4);
            chunks.Add((type, png.AsSpan(offset + 8, length).ToArray()));
            offset += 12 + length;
            if (type == "IEND")
            {
                return chunks;
            }
        }

        throw new InvalidDataException("The PNG has no IEND chunk.");
    }
}
