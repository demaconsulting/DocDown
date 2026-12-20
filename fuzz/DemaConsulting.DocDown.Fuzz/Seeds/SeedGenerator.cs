using System.Text;

namespace DemaConsulting.DocDown.Fuzz.Seeds;

/// <summary>
///     Generates the seed corpora: small, valid inputs that give the fuzzer a start inside every code path.
/// </summary>
/// <remarks>
///     <para>
///         A seed is written as <c>{folder}/{target}/{name}.seed</c>. The extension is deliberate: the seeds are
///         binary or hostile-looking by design and must not be picked up by the spell checker, the YAML linter, the
///         Markdown linter, or the review tracking, which select files by extension.
///     </para>
///     <para>
///         Every seed is small and contains no secret. The seeds of the small targets are literals; the document seeds
///         are built by the fixture builders of the test projects (<see cref="DocumentSeeds"/>), so they are valid for
///         the library versions in use. Side effect: writes files.
///     </para>
/// </remarks>
internal static class SeedGenerator
{
    /// <summary>
    ///     Writes every seed of every target under a folder, replacing the generated seeds that are already there.
    /// </summary>
    /// <param name="folder">The corpus folder; a subfolder is created for each target.</param>
    /// <returns>The number of seed files written.</returns>
    internal static int Generate(string folder)
    {
        var seeds = SniffSeeds().Concat(ImageSeeds()).Concat(CliSeeds()).Concat(DocumentSeeds.All()).ToList();

        // Replace the generated seeds of every target, so a renamed or removed seed does not linger. Seeds that
        // were added by hand are kept: regressions (regression-*.seed) and the inputs that the fuzz campaign found
        // interesting (found-*.seed).
        foreach (var targetFolder in seeds.Select(seed => Path.Join(folder, seed.Target)).Distinct())
        {
            Directory.CreateDirectory(targetFolder);
            Directory.EnumerateFiles(targetFolder, "*.seed")
                .Where(path => !IsKeptSeed(Path.GetFileName(path)))
                .ToList()
                .ForEach(File.Delete);
        }

        seeds.ForEach(seed => File.WriteAllBytes(Path.Join(folder, seed.Target, seed.Name + ".seed"), seed.Data));
        return seeds.Count;
    }

    /// <summary>
    ///     Tells whether a seed file was added by hand and must survive the regeneration of the generated seeds.
    /// </summary>
    /// <param name="fileName">The file name of the seed.</param>
    /// <returns>True for a regression seed and for a seed that the fuzz campaign found.</returns>
    private static bool IsKeptSeed(string fileName) =>
        fileName.StartsWith("regression-", StringComparison.Ordinal) ||
        fileName.StartsWith("found-", StringComparison.Ordinal);

    /// <summary>
    ///     A seed: the target it belongs to, its file name without extension, and its bytes.
    /// </summary>
    /// <param name="Target">The name of the target.</param>
    /// <param name="Name">The file name without the extension.</param>
    /// <param name="Data">The bytes of the seed.</param>
    internal readonly record struct Seed(string Target, string Name, byte[] Data);

    /// <summary>
    ///     Creates a seed from text.
    /// </summary>
    /// <param name="target">The name of the target.</param>
    /// <param name="name">The file name without the extension.</param>
    /// <param name="text">The text, written as UTF-8 without a byte order mark.</param>
    /// <returns>The seed.</returns>
    internal static Seed FromText(string target, string name, string text) =>
        new(target, name, new UTF8Encoding(false).GetBytes(text));

    /// <summary>
    ///     Creates the seeds of the format-detection target: content signatures, with and without a file name.
    /// </summary>
    /// <returns>The seeds; a name precedes the content, separated by a NUL character.</returns>
    private static IEnumerable<Seed> SniffSeeds()
    {
        yield return FromText("sniff", "pdf-header", "%PDF-1.7\n%\u00e2\u00e3\u00cf\u00d3\n1 0 obj\n<< >>\nendobj\n");
        yield return FromText("sniff", "html-doctype", "<!DOCTYPE html>\n<html><head><title>t</title></head><body>b</body></html>\n");
        yield return FromText("sniff", "html-tag", "  \n<html lang=\"en\"><body>text</body></html>");
        yield return new Seed("sniff", "zip-header", [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00, 0x08, 0x00]);
        yield return FromText("sniff", "plain-text", "Just some plain text with no signature.\n");
        yield return FromText("sniff", "named-docx", "report.docx\0PK\u0003\u0004");
        yield return FromText("sniff", "named-upper-html", "page.HTML\0<p>x</p>");
        yield return FromText("sniff", "named-unknown", "report\0%PDF-1.4\n");
        yield return FromText("sniff", "named-multi-dot", "archive.tar.vsdx\0data");
        yield return new Seed("sniff", "bom-html", [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("<!doctype html><title>x</title>")]);
    }

    /// <summary>
    ///     Creates the seeds of the raster header target: one minimal header of each recognized format, and
    ///     truncated variants.
    /// </summary>
    /// <returns>The seeds.</returns>
    private static IEnumerable<Seed> ImageSeeds()
    {
        byte[] png =
        [
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
            0x00, 0x00, 0x00, 0x10, 0x00, 0x00, 0x00, 0x08, 0x08, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
        ];
        byte[] jpeg =
        [
            0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01,
            0x00, 0x01, 0x00, 0x00, 0xFF, 0xC0, 0x00, 0x11, 0x08, 0x00, 0x10, 0x00, 0x20, 0x03, 0x01, 0x22,
            0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01, 0xFF, 0xD9
        ];
        byte[] progressive =
        [
            0xFF, 0xD8, 0xFF, 0xD0, 0xFF, 0xC2, 0x00, 0x0B, 0x08, 0x01, 0x00, 0x02, 0x00, 0x01, 0x01, 0x11,
            0x00, 0xFF, 0xD9
        ];
        byte[] gif87 = [0x47, 0x49, 0x46, 0x38, 0x37, 0x61, 0x0A, 0x00, 0x05, 0x00, 0x00, 0x00, 0x00];
        byte[] gif89 = [0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 0x01, 0x01, 0x02, 0x02, 0x80, 0x00, 0x00];
        var bmp = new byte[54];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        bmp[14] = 40;
        bmp[18] = 3;
        bmp[22] = 0xFE;
        bmp[23] = 0xFF;
        bmp[24] = 0xFF;
        bmp[25] = 0xFF;

        yield return new Seed("image-dimensions", "png", png);
        yield return new Seed("image-dimensions", "jpeg-baseline", jpeg);
        yield return new Seed("image-dimensions", "jpeg-progressive", progressive);
        yield return new Seed("image-dimensions", "gif87a", gif87);
        yield return new Seed("image-dimensions", "gif89a", gif89);
        yield return new Seed("image-dimensions", "bmp-top-down", bmp);
        yield return new Seed("image-dimensions", "png-truncated", png[..20]);
        yield return new Seed("image-dimensions", "jpeg-truncated", jpeg[..24]);
        yield return new Seed("image-dimensions", "svg", Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"4\" height=\"4\"/>"));
    }

    /// <summary>
    ///     Creates the seeds of the command-line target: argument lists, one argument per line.
    /// </summary>
    /// <returns>The seeds.</returns>
    private static IEnumerable<Seed> CliSeeds()
    {
        yield return FromText("cli", "extract", "--input\nreport.pdf\n--scratch\nout");
        yield return FromText("cli", "pages", "--input\ndeck.pptx\n--scratch\nout\n--pages\n--dpi\n72\n--page-range\n1-3");
        yield return FromText("cli", "images", "--input\nmemo.docx\n--scratch\nout\n--no-images\n--max-image-dim\n2048\n--max-image-bytes\n1048576");
        yield return FromText("cli", "overwrite", "--input\nbudget.xlsx\n--scratch\nout\n--overwrite\nclean\n--accept-changes\n--no-pages");
        yield return FromText("cli", "log-and-results", "--silent\n--log\nlogs/run.log\n--validate\n--results\nresults.trx\n--depth\n2");
        yield return FromText("cli", "help", "--help");
        yield return FromText("cli", "version", "-v");
        yield return FromText("cli", "list-backends", "--list-backends\n--silent");
        yield return FromText("cli", "bad-range", "--page-range\n3-1");
        yield return FromText("cli", "bad-dpi", "--dpi\n35000");
        yield return FromText("cli", "missing-value", "--input\n--scratch");
        yield return FromText("cli", "unknown", "--unknown-option\r\n--input\r\nx.pdf\r\n");
    }
}
