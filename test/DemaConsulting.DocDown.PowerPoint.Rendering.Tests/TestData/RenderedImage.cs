using DemaConsulting.CanvasNet.Canvas;
using DemaConsulting.CanvasNet.Codecs;

namespace DemaConsulting.DocDown.PowerPoint.Rendering.Tests.TestData;

/// <summary>
///     Reads the pixels of a rendered slide so a test can assert what the slide shows, not merely
///     that a PNG was written.
/// </summary>
/// <remarks>
///     Decodes through CanvasNet's PNG codec, which the package under test already depends on, so no
///     further image library is introduced. The questions asked are deliberately coarse — how many
///     pixels are a given color, and how tall the colored columns are — because exact pixel values
///     depend on antialiasing that may change between rasterizer releases, whereas what a slide
///     visibly shows does not. All members are static and pure.
/// </remarks>
public static class RenderedImage
{
    /// <summary>The smallest spread between a pixel's strongest and weakest channel that counts as colored.</summary>
    /// <remarks>Black text, gray axes and grid lines, and the white background all fall below it.</remarks>
    private const int ChromaticSpread = 60;

    /// <summary>
    ///     Counts the pixels of a PNG that satisfy a condition.
    /// </summary>
    /// <param name="png">The PNG bytes to decode.</param>
    /// <param name="matches">The condition a pixel must satisfy, given its red, green, and blue.</param>
    /// <returns>The number of matching pixels.</returns>
    public static int CountPixels(byte[] png, Func<byte, byte, byte, bool> matches)
    {
        ArgumentNullException.ThrowIfNull(png);
        ArgumentNullException.ThrowIfNull(matches);

        using var surface = PngCodec.Load(new MemoryStream(png));
        var count = 0;
        for (var y = 0; y < surface.Height; y++)
        {
            for (var x = 0; x < surface.Width; x++)
            {
                var pixel = surface[x, y];
                count += matches(pixel.R, pixel.G, pixel.B) ? 1 : 0;
            }
        }

        return count;
    }

    /// <summary>
    ///     Tests whether a pixel is strongly blue: the color the fixtures' SVG is filled with.
    /// </summary>
    /// <param name="red">The red channel.</param>
    /// <param name="green">The green channel.</param>
    /// <param name="blue">The blue channel.</param>
    /// <returns><see langword="true"/> for a strongly blue pixel.</returns>
    public static bool IsBlue(byte red, byte green, byte blue) => blue > 200 && red < 60 && green < 60;

    /// <summary>
    ///     Tests whether a pixel is strongly red: the color the fixtures' raster fallback is filled with,
    ///     which must not appear where the picture's SVG is drawn instead.
    /// </summary>
    /// <param name="red">The red channel.</param>
    /// <param name="green">The green channel.</param>
    /// <param name="blue">The blue channel.</param>
    /// <returns><see langword="true"/> for a strongly red pixel.</returns>
    public static bool IsRed(byte red, byte green, byte blue) => red > 200 && green < 60 && blue < 60;

    /// <summary>
    ///     Tests whether a pixel is colored rather than white, gray, or black.
    /// </summary>
    /// <param name="red">The red channel.</param>
    /// <param name="green">The green channel.</param>
    /// <param name="blue">The blue channel.</param>
    /// <returns><see langword="true"/> when the channels differ by at least the chromatic spread.</returns>
    public static bool IsColored(byte red, byte green, byte blue) =>
        Math.Max(red, Math.Max(green, blue)) - Math.Min(red, Math.Min(green, blue)) >= ChromaticSpread;

    /// <summary>
    ///     Measures the vertical colored bars of a PNG, left to right.
    /// </summary>
    /// <param name="png">The PNG bytes to decode.</param>
    /// <returns>The height in pixels of each bar, in left-to-right order.</returns>
    /// <remarks>
    ///     A bar is a run of adjacent pixel columns each holding colored pixels; its height is the
    ///     most colored pixels any of its columns holds. A chart's columns are the only colored shapes
    ///     on the fixture's chart slide, so the result is the chart's bars as drawn.
    /// </remarks>
    public static IReadOnlyList<int> MeasureColoredBars(byte[] png)
    {
        ArgumentNullException.ThrowIfNull(png);

        using var surface = PngCodec.Load(new MemoryStream(png));
        var bars = new List<int>();
        var current = 0;
        for (var x = 0; x < surface.Width; x++)
        {
            var colored = CountColoredInColumn(surface, x);
            if (colored > 0)
            {
                current = Math.Max(current, colored);
                continue;
            }

            if (current > 0)
            {
                bars.Add(current);
                current = 0;
            }
        }

        if (current > 0)
        {
            bars.Add(current);
        }

        return bars;
    }

    /// <summary>
    ///     Counts the colored pixels in one column of a surface.
    /// </summary>
    /// <param name="surface">The decoded surface.</param>
    /// <param name="x">The column.</param>
    /// <returns>The number of colored pixels in the column.</returns>
    private static int CountColoredInColumn(Surface surface, int x)
    {
        var count = 0;
        for (var y = 0; y < surface.Height; y++)
        {
            var pixel = surface[x, y];
            count += IsColored(pixel.R, pixel.G, pixel.B) ? 1 : 0;
        }

        return count;
    }
}
