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
    ///     Wraps XML text in a stream for <c>OpenXmlPart.FeedData</c>.
    /// </summary>
    /// <param name="xml">The part content.</param>
    /// <returns>A new read-only stream over the UTF-8 bytes; the caller disposes it.</returns>
    public static MemoryStream AsStream(string xml) => new(Encoding.UTF8.GetBytes(xml), writable: false);
}
