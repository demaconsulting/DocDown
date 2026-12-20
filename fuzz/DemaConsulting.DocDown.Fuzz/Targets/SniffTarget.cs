using DemaConsulting.DocDown.Core;

namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     Fuzz target for format detection: runs <see cref="FormatSniffer.Detect"/> on arbitrary bytes, with and without
///     a file name.
/// </summary>
/// <remarks>
///     <para>
///         When the input contains a NUL byte, the bytes before the first NUL (decoded as UTF-8) are the file name and
///         the bytes after it are the content; otherwise the whole input is the content and no file name is given. One
///         input format therefore reaches both the extension path (a recognized name short-circuits detection) and the
///         content-signature path (an unrecognized or missing name reads the leading bytes).
///     </para>
///     <para>
///         <see cref="FormatSniffer.Detect"/> is documented never to throw for malformed content and to restore the
///         stream position, so any exception, a missing detection, or a moved stream is a defect. The stream is
///         positioned in the middle of the content first, so a restore to zero instead of to the original position is
///         caught too.
///     </para>
/// </remarks>
internal static class SniffTarget
{
    /// <summary>
    ///     Runs the target.
    /// </summary>
    /// <param name="data">The input: an optional file name and a NUL byte, then the content.</param>
    /// <exception cref="FuzzCrashException">Thrown when the detection broke its documented contract.</exception>
    internal static void Run(ReadOnlySpan<byte> data)
    {
        // Split the input into the optional file name and the content
        var separator = data.IndexOf((byte)0);
        var fileName = separator >= 0 ? TargetSupport.Decode(data[..separator]) : null;
        var content = separator >= 0 ? data[(separator + 1)..] : data;

        // Detect from a seekable stream left in the middle of the content, as a caller may leave it
        using var stream = new MemoryStream(content.ToArray(), writable: false);
        var position = stream.Length / 2;
        stream.Position = position;
        var detection = FormatSniffer.Detect(stream, fileName);

        // The documented contract: a detection is always returned and the position is restored
        if (detection?.Format is null)
        {
            throw new FuzzCrashException("FormatSniffer.Detect returned no detection or no format");
        }

        if (stream.Position != position)
        {
            throw new FuzzCrashException($"FormatSniffer.Detect moved the stream from {position} to {stream.Position}");
        }
    }
}
