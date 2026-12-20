using DemaConsulting.DocDown.Core;

namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     Fuzz target for the raster header reader: runs <see cref="ImageDimensions.TryRead"/> on arbitrary bytes.
/// </summary>
/// <remarks>
///     The reader is documented to throw only for a null array, to return positive dimensions when it succeeds, and to
///     leave both dimensions zero when it does not. Any exception, a non-positive dimension on success, or a non-zero
///     dimension on failure is a defect: a caller records the dimensions as provenance and compares them with the
///     caller's size limit.
/// </remarks>
internal static class ImageDimensionsTarget
{
    /// <summary>
    ///     Runs the target.
    /// </summary>
    /// <param name="data">The bytes of the image file.</param>
    /// <exception cref="FuzzCrashException">Thrown when the reader broke its documented contract.</exception>
    internal static void Run(ReadOnlySpan<byte> data)
    {
        var read = ImageDimensions.TryRead(data.ToArray(), out var width, out var height);

        if (read && (width <= 0 || height <= 0))
        {
            throw new FuzzCrashException($"ImageDimensions.TryRead succeeded with a non-positive size {width} x {height}");
        }

        if (!read && (width != 0 || height != 0))
        {
            throw new FuzzCrashException($"ImageDimensions.TryRead failed but reported the size {width} x {height} instead of zero");
        }
    }
}
