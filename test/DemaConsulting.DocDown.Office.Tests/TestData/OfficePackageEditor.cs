using System.IO.Compression;
using System.IO.Packaging;
using System.Text;

namespace DemaConsulting.DocDown.Office.Tests.TestData;

/// <summary>
///     Builds the deeply nested XML and the package edits the containment fixtures of every Office
///     format need.
/// </summary>
/// <remarks>
///     <para>
///         The Open XML SDK serializes a part it holds as a DOM by recursion, so a fixture that nests
///         deeply cannot be built through the SDK's typed model without risking the very stack
///         exhaustion it exists to test. These helpers therefore produce nesting as plain text and put
///         it into a package as raw bytes, either through <c>OpenXmlPart.FeedData</c> in a fixture
///         builder or by replacing a finished part here through <c>System.IO.Packaging</c>.
///     </para>
///     <para>
///         The nesting uses an element in a namespace no Office vocabulary knows, so the content is
///         plainly synthetic and carries no meaning a reader could act on. All members are static and
///         pure apart from their allocations, and are safe for concurrent use.
///     </para>
/// </remarks>
internal static class OfficePackageEditor
{
    /// <summary>The namespace of the synthetic nesting element.</summary>
    private const string NestingNamespace = "urn:docdown:test:nesting";

    /// <summary>
    ///     Builds a run of nested synthetic elements.
    /// </summary>
    /// <param name="levels">The number of nested elements; at least one.</param>
    /// <returns>
    ///     The XML text of <paramref name="levels"/> nested <c>d:n</c> elements, the outermost declaring
    ///     the namespace, so the text adds exactly that many levels wherever it is placed.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="levels"/> is below one.</exception>
    public static string Nested(int levels)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(levels, 1);
        var builder = new StringBuilder(levels * 12);
        builder.Append("<d:n xmlns:d=\"").Append(NestingNamespace).Append("\">");
        for (var level = 1; level < levels; level++)
        {
            builder.Append("<d:n>");
        }

        for (var level = 0; level < levels; level++)
        {
            builder.Append("</d:n>");
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Replaces the content of the first part of a content type with the given XML.
    /// </summary>
    /// <param name="package">The package bytes; not modified.</param>
    /// <param name="contentType">The exact content type of the part to replace.</param>
    /// <param name="xml">The new part content, written as UTF-8.</param>
    /// <returns>The bytes of the edited copy.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the package has no part of that content type.</exception>
    /// <remarks>
    ///     Parts are ordered by URI so the choice is deterministic. Used for parts a builder always
    ///     serializes from a DOM, such as a workbook or presentation part, and for a Visio page.
    /// </remarks>
    public static byte[] ReplaceFirstPart(byte[] package, string contentType, string xml)
    {
        using var stream = new MemoryStream();
        stream.Write(package);
        stream.Position = 0;
        using (var opened = Package.Open(stream, FileMode.Open, FileAccess.ReadWrite))
        {
            var part = opened.GetParts()
                .Where(candidate => string.Equals(candidate.ContentType, contentType, StringComparison.Ordinal))
                .OrderBy(candidate => candidate.Uri.OriginalString, StringComparer.Ordinal)
                .FirstOrDefault()
                ?? throw new InvalidOperationException($"The package has no part of content type {contentType}.");
            using var partStream = part.GetStream(FileMode.Create, FileAccess.Write);
            partStream.Write(Encoding.UTF8.GetBytes(xml));
        }

        return stream.ToArray();
    }

    /// <summary>
    ///     Adds a relationship to the first part of a content type, pointing wherever the caller says.
    /// </summary>
    /// <param name="package">The package bytes; not modified.</param>
    /// <param name="sourceContentType">The exact content type of the part that owns the relationship.</param>
    /// <param name="target">The relationship target, relative to the source part or absolute when external.</param>
    /// <param name="relationshipType">The relationship type URI.</param>
    /// <param name="targetMode">Whether the target is a part of the package or an external resource.</param>
    /// <returns>The bytes of the edited copy.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the package has no part of that content type.</exception>
    /// <remarks>
    ///     Used to declare a relationship to a part the package does not contain, as damaged real-world
    ///     files do, without adding the part. Parts are ordered by URI so the choice is deterministic.
    /// </remarks>
    public static byte[] AddRelationship(
        byte[] package, string sourceContentType, string target, string relationshipType, TargetMode targetMode)
    {
        using var stream = new MemoryStream();
        stream.Write(package);
        stream.Position = 0;
        using (var opened = Package.Open(stream, FileMode.Open, FileAccess.ReadWrite))
        {
            var part = opened.GetParts()
                .Where(candidate => string.Equals(candidate.ContentType, sourceContentType, StringComparison.Ordinal))
                .OrderBy(candidate => candidate.Uri.OriginalString, StringComparer.Ordinal)
                .FirstOrDefault()
                ?? throw new InvalidOperationException($"The package has no part of content type {sourceContentType}.");
            part.CreateRelationship(
                new Uri(target, targetMode == TargetMode.External ? UriKind.Absolute : UriKind.Relative),
                targetMode,
                relationshipType);
        }

        return stream.ToArray();
    }

    /// <summary>
    ///     Adds a part to a package, related from the first part of a content type.
    /// </summary>
    /// <param name="package">The package bytes; not modified.</param>
    /// <param name="sourceContentType">The exact content type of the part that relates to the new part.</param>
    /// <param name="partUri">The new part's URI, such as <c>/word/webSettings.xml</c>.</param>
    /// <param name="contentType">The new part's content type.</param>
    /// <param name="relationshipType">The type of the relationship from the source part.</param>
    /// <param name="xml">The new part's content, written as UTF-8 without being parsed.</param>
    /// <returns>The bytes of the edited copy.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the package has no part of the source content type.</exception>
    /// <remarks>
    ///     Writes the content as raw bytes, so a part can carry markup the SDK would refuse to write,
    ///     such as a DTD, exactly as a crafted file would. Parts are ordered by URI so the choice is deterministic.
    /// </remarks>
    public static byte[] AddPart(
        byte[] package, string sourceContentType, string partUri, string contentType, string relationshipType, string xml)
    {
        using var stream = new MemoryStream();
        stream.Write(package);
        stream.Position = 0;
        using (var opened = Package.Open(stream, FileMode.Open, FileAccess.ReadWrite))
        {
            var source = opened.GetParts()
                .Where(candidate => string.Equals(candidate.ContentType, sourceContentType, StringComparison.Ordinal))
                .OrderBy(candidate => candidate.Uri.OriginalString, StringComparer.Ordinal)
                .FirstOrDefault()
                ?? throw new InvalidOperationException($"The package has no part of content type {sourceContentType}.");
            var part = opened.CreatePart(new Uri(partUri, UriKind.Relative), contentType, CompressionOption.Normal);
            using (var partStream = part.GetStream(FileMode.Create, FileAccess.Write))
            {
                partStream.Write(Encoding.UTF8.GetBytes(xml));
            }

            source.CreateRelationship(part.Uri, TargetMode.Internal, relationshipType);
        }

        return stream.ToArray();
    }

    /// <summary>
    ///     Wraps XML text in a stream for <c>OpenXmlPart.FeedData</c>.
    /// </summary>
    /// <param name="xml">The part content.</param>
    /// <returns>A new read-only stream over the UTF-8 bytes; the caller disposes it.</returns>
    public static MemoryStream AsStream(string xml) => new(Encoding.UTF8.GetBytes(xml), writable: false);

    /// <summary>
    ///     The text an entity in <see cref="WithDtd"/>'s declaration expands to, which must never reach any output.
    /// </summary>
    /// <remarks>Distinctive enough that finding it anywhere in an output folder can only mean the entity was expanded.</remarks>
    public const string EntityExpansionText = "ExpandedEntityMarkerQz7";

    /// <summary>The reference to the entity <see cref="WithDtd"/> declares, for use in element text.</summary>
    public const string EntityReference = "&marker;";

    /// <summary>
    ///     Inserts a document type declaration (DTD) defining one internal entity into XML text.
    /// </summary>
    /// <param name="xml">The XML text, with or without an XML declaration.</param>
    /// <returns>
    ///     The text with <c>&lt;!DOCTYPE doc [&lt;!ENTITY marker "..."&gt;]&gt;</c> placed after the XML
    ///     declaration, or at the start when there is none.
    /// </returns>
    /// <remarks>
    ///     The entity expands to <see cref="EntityExpansionText"/>, so a test can prove the DTD was never
    ///     processed by finding that text nowhere in the output. A DTD's name need not match the root for
    ///     the XML to be well-formed. Pure.
    /// </remarks>
    public static string WithDtd(string xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var declaration = $"<!DOCTYPE doc [<!ENTITY marker \"{EntityExpansionText}\">]>";
        if (!xml.StartsWith("<?xml", StringComparison.Ordinal))
        {
            return declaration + xml;
        }

        var end = xml.IndexOf("?>", StringComparison.Ordinal) + 2;
        return xml[..end] + declaration + xml[end..];
    }

    /// <summary>
    ///     Rewrites one entry of a package's Zip container, whatever kind of entry it is.
    /// </summary>
    /// <param name="package">The package bytes; not modified.</param>
    /// <param name="entryName">The exact Zip entry name, such as <c>_rels/.rels</c> or <c>[Content_Types].xml</c>.</param>
    /// <param name="transform">Turns the entry's current UTF-8 text into its new text.</param>
    /// <returns>The bytes of the edited copy.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the package has no such entry.</exception>
    /// <remarks>
    ///     Works on the Zip container directly, so it reaches the content types and relationship entries,
    ///     which are not parts and which the package API rewrites itself.
    /// </remarks>
    public static byte[] TransformEntry(byte[] package, string entryName, Func<string, string> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        var found = false;
        var edited = RewriteEntries(package, (entry, writer) =>
        {
            if (!string.Equals(entry.FullName, entryName, StringComparison.Ordinal))
            {
                return false;
            }

            found = true;
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            writer.Write(Encoding.UTF8.GetBytes(transform(reader.ReadToEnd())));
            return true;
        });

        return found ? edited : throw new InvalidOperationException($"The package has no entry named {entryName}.");
    }

    /// <summary>
    ///     Replaces the content of the first part of a content type by streaming it from a writer, for
    ///     parts too large to hold as a string.
    /// </summary>
    /// <param name="package">The package bytes; not modified.</param>
    /// <param name="contentType">The exact content type of the part to replace.</param>
    /// <param name="write">Writes the new part content to the stream it is given.</param>
    /// <returns>The bytes of the edited copy.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the package has no part of that content type.</exception>
    /// <remarks>
    ///     The part is found through the package API and replaced at the Zip level, compressed as it is
    ///     written, so hundreds of megabytes of repetitive XML become a file of a few hundred kilobytes
    ///     without ever being held in memory. Parts are ordered by URI so the choice is deterministic.
    /// </remarks>
    public static byte[] StreamFirstPart(byte[] package, string contentType, Action<Stream> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        string entryName;
        using (var stream = new MemoryStream(package, writable: false))
        using (var opened = Package.Open(stream, FileMode.Open, FileAccess.Read))
        {
            var part = opened.GetParts()
                .Where(candidate => string.Equals(candidate.ContentType, contentType, StringComparison.Ordinal))
                .OrderBy(candidate => candidate.Uri.OriginalString, StringComparer.Ordinal)
                .FirstOrDefault()
                ?? throw new InvalidOperationException($"The package has no part of content type {contentType}.");
            entryName = part.Uri.OriginalString.TrimStart('/');
        }

        return RewriteEntries(package, (entry, writer) =>
        {
            if (!string.Equals(entry.FullName, entryName, StringComparison.Ordinal))
            {
                return false;
            }

            write(writer);
            return true;
        });
    }

    /// <summary>
    ///     Writes repeated XML to a stream until it holds more than a given number of bytes.
    /// </summary>
    /// <param name="stream">The stream to write to.</param>
    /// <param name="header">The XML before the repeated element, such as the root's start tag.</param>
    /// <param name="repeated">The XML written over and over.</param>
    /// <param name="footer">The XML after the repeated element, such as the root's end tag.</param>
    /// <param name="minimumBytes">The size the repeated XML must exceed.</param>
    /// <remarks>Writes in blocks of about 64 KiB, so the cost is in the compression, not the calls.</remarks>
    public static void WriteRepeated(Stream stream, string header, string repeated, string footer, long minimumBytes)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var unit = Encoding.UTF8.GetBytes(repeated);
        var block = new byte[unit.Length * Math.Max(1, 65536 / unit.Length)];
        for (var offset = 0; offset < block.Length; offset += unit.Length)
        {
            unit.CopyTo(block, offset);
        }

        stream.Write(Encoding.UTF8.GetBytes(header));
        for (long written = 0; written <= minimumBytes; written += block.Length)
        {
            stream.Write(block);
        }

        stream.Write(Encoding.UTF8.GetBytes(footer));
    }

    /// <summary>
    ///     Copies a package's Zip container entry by entry, letting a callback write chosen entries afresh.
    /// </summary>
    /// <param name="package">The package bytes; not modified.</param>
    /// <param name="replace">
    ///     Given each source entry and the stream for its copy: writes the copy and returns
    ///     <see langword="true"/>, or returns <see langword="false"/> to have the entry copied unchanged.
    /// </param>
    /// <returns>The bytes of the copy.</returns>
    private static byte[] RewriteEntries(byte[] package, Func<ZipArchiveEntry, Stream, bool> replace)
    {
        using var output = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(package, writable: false), ZipArchiveMode.Read))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var writer = target.CreateEntry(entry.FullName, CompressionLevel.Optimal).Open();
                if (replace(entry, writer))
                {
                    continue;
                }

                using var reader = entry.Open();
                reader.CopyTo(writer);
            }
        }

        return output.ToArray();
    }
}
