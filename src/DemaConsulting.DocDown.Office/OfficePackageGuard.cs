using System.Globalization;
using System.IO.Compression;
using System.IO.Packaging;
using System.Text;
using System.Xml;

namespace DemaConsulting.DocDown.Office;

/// <summary>
///     Measures an Office package before the Open XML SDK loads it, and sets aside what the SDK
///     cannot read safely.
/// </summary>
/// <remarks>
///     <para>
///         The Open XML SDK builds its document object model by recursion, one stack frame per level
///         of element nesting. A part that nests deeply enough exhausts the thread's stack, and a
///         stack overflow cannot be caught in .NET: it ends the whole process, not just the
///         extraction. The only defense is to refuse such a part before the SDK sees it. This unit
///         therefore streams every XML part through an <see cref="XmlReader"/>, which reads
///         iteratively and never builds a tree, and measures the deepest element nesting.
///     </para>
///     <para>
///         A part nested beyond <see cref="MaxElementDepth"/> is handled by its role. When it is the
///         package's main part (the document, workbook, or presentation part), nothing useful can be
///         read without it, so the package is refused with an <see cref="InvalidDataException"/> that
///         Core turns into an unreadable result. Any other part (a header, a worksheet, a slide) is
///         replaced, in a rewritten copy of the package, by an empty root element of the same name,
///         and one note reports how many parts of which roles were set aside. Notes name parts by
///         role and never by part name, because part names are text an author controls.
///     </para>
///     <para>
///         In the same pass it removes every internal relationship whose target part the package
///         does not contain. The SDK fails the whole relationship map of the part that declares such a
///         relationship on first access, so one dangling item in a damaged file would otherwise cost
///         the whole document; once it is removed, the item is simply absent and is skipped like any
///         undeclared reference, and one note reports how many relationships were removed.
///     </para>
///     <para>
///         Finally, when reading has already failed, <see cref="ContainsDtd"/> tells a reader whether a
///         document type declaration is the reason, so the reader can explain DocDown's deliberate DTD
///         refusal instead of passing on the parser's advice to enable DTD processing.
///     </para>
///     <para>
///         A package that needs no change is returned byte-for-byte, so ordinary documents read
///         exactly as before. A package this unit cannot open or measure is also returned unchanged,
///         so the SDK reports its own error as it always has. Stateless and thread-safe.
///     </para>
/// </remarks>
internal static class OfficePackageGuard
{
    /// <summary>The deepest element nesting, counting the root as level 1, that a part may have and still be read.</summary>
    /// <remarks>
    ///     <para>
    ///         Measured against the Open XML SDK the readers use: loading a part overflowed a 1 MB thread
    ///         stack at about 1,450 levels and a 512 KB stack at about 750 levels. 256 leaves a margin of
    ///         more than five times on a 1 MB stack and nearly three times on 512 KB, the smallest
    ///         default secondary-thread stack among the supported platforms, with room left for
    ///         DocDown's own recursive walks over tables and revisions.
    ///     </para>
    ///     <para>
    ///         Ordinary documents nest far less: the deepest seen across a corpus of real Office files was
    ///         24 levels, so the limit is more than ten times real-document depth. A Word table nested in a
    ///         table adds three levels, so the limit still admits about 80 levels of nested tables. The
    ///         limit also bounds the SDK's super-linear processing time on very deep trees.
    ///     </para>
    /// </remarks>
    internal const int MaxElementDepth = 256;

#pragma warning disable S5332 // Relationship types are fixed identifiers defined by ECMA-376, never fetched over the network
    /// <summary>The transitional package relationship type that marks the main part of a document.</summary>
    private const string TransitionalOfficeDocumentRelationship =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";

    /// <summary>The Strict Open XML package relationship type that marks the main part of a document.</summary>
    private const string StrictOfficeDocumentRelationship =
        "http://purl.oclc.org/ooxml/officeDocument/relationships/officeDocument";
#pragma warning restore S5332

    /// <summary>The role named in a note for a part whose content type is not in <see cref="PartRoles"/>.</summary>
    private const string OtherRole = "other";

    /// <summary>
    ///     The roles a note names for a set-aside part, matched by the end of its content type, in the
    ///     order the note lists them.
    /// </summary>
    /// <remarks>
    ///     The content type is fixed by the Open Packaging Conventions grammar rather than chosen by an
    ///     author, so a fixed table keyed on it is the safe way to tell a reader what was lost without
    ///     repeating anything the document controls. The suffix after the vocabulary name covers the
    ///     transitional and the Strict content types alike.
    /// </remarks>
    private static readonly (string ContentTypeSuffix, string Role)[] PartRoles =
    [
        ("wordprocessingml.header+xml", "header"),
        ("wordprocessingml.footer+xml", "footer"),
        ("wordprocessingml.footnotes+xml", "footnotes"),
        ("wordprocessingml.endnotes+xml", "endnotes"),
        ("wordprocessingml.comments+xml", "comments"),
        ("wordprocessingml.styles+xml", "styles"),
        ("wordprocessingml.numbering+xml", "numbering"),
        ("spreadsheetml.worksheet+xml", "worksheet"),
        ("spreadsheetml.sharedStrings+xml", "shared strings"),
        ("spreadsheetml.comments+xml", "comments"),
        ("presentationml.slide+xml", "slide"),
        ("presentationml.notesSlide+xml", "notes slide"),
        ("presentationml.slideLayout+xml", "slide layout"),
        ("presentationml.slideMaster+xml", "slide master"),
        ("presentationml.comments+xml", "comments"),
        (".chart+xml", "chart"),
        (".drawing+xml", "drawing")
    ];

    /// <summary>
    ///     Reads a whole document stream into memory, from its first byte.
    /// </summary>
    /// <param name="stream">The document stream. Must not be null and must be readable.</param>
    /// <returns>The document bytes.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stream"/> is <see langword="null"/>.</exception>
    /// <remarks>
    ///     A seekable stream is read from its start, matching the package reader, which addresses a Zip
    ///     container by absolute position whatever the stream's current position. The buffer is what
    ///     <see cref="Prepare"/> measures and, when needed, rewrites. Side effect: reads the stream to its end.
    /// </remarks>
    public static byte[] ReadAllBytes(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (stream.CanSeek)
        {
            stream.Position = 0;
        }

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>
    ///     Surveys a package and returns the bytes the Open XML SDK may safely open, with any notes
    ///     about what was set aside.
    /// </summary>
    /// <param name="package">The package bytes. Must not be null.</param>
    /// <param name="documentNoun">
    ///     The plain noun for the document in messages: <c>document</c>, <c>workbook</c>, or
    ///     <c>presentation</c>. Must not be null or blank.
    /// </param>
    /// <returns>
    ///     The prepared package: the original bytes with no notes when nothing needs setting aside,
    ///     otherwise a rewritten copy whose too-deep secondary parts are empty and whose relationships
    ///     to missing parts are removed, with one note for each of the two kinds of change.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="package"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="documentNoun"/> is blank.</exception>
    /// <exception cref="InvalidDataException">
    ///     Thrown when the main part nests deeper than <see cref="MaxElementDepth"/>, or when a too-deep
    ///     secondary part cannot be set aside. Core reports either as an unreadable document with the
    ///     message as its explanation; the caller should let it propagate.
    /// </exception>
    /// <remarks>
    ///     <para>
    ///         A relationship to a part the package does not contain is removed because the Open XML SDK
    ///         fails the whole relationship map of the part that declares it on first access, so one
    ///         dangling item would otherwise cost the entire document. Once the relationship is gone,
    ///         any reference to its id is an undeclared id, which every reader already skips.
    ///     </para>
    ///     <para>
    ///         Pure apart from allocation: the input array is never modified. A package that cannot be
    ///         opened or surveyed is returned unchanged so the SDK raises its usual error, and so is a
    ///         package whose only change, the removal of dangling relationships, cannot be written.
    ///         Thread-safe.
    ///     </para>
    /// </remarks>
    public static PreparedPackage Prepare(byte[] package, string documentNoun)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentNoun);

        // Survey the package read-only; a package that cannot even be opened is left to the SDK
        var survey = Survey(package);
        if (survey.MainPartTooDeep)
        {
            throw new InvalidDataException(
                $"The {documentNoun}'s main part nests its XML more than {FormatLimit()} levels deep, beyond what "
                + $"DocDown reads safely, so the {documentNoun} cannot be read.");
        }

        if (survey.DeepParts.Count == 0 && survey.DanglingRelationships.Count == 0)
        {
            return new PreparedPackage(package, []);
        }

        // Empty each too-deep secondary part and remove each dangling relationship in one rewrite
        byte[] rewritten;
        try
        {
            rewritten = Rewrite(package, survey.DeepParts, survey.DanglingRelationships);
        }
#pragma warning disable CA1031 // A rewrite fault either refuses the package or restores the SDK's own behavior; neither hides it
        catch (Exception exception)
#pragma warning restore CA1031
        {
            // A too-deep part may never reach the SDK, so a failed rewrite refuses the package
            if (survey.DeepParts.Count > 0)
            {
                throw new InvalidDataException(
                    $"The {documentNoun} nests its XML more than {FormatLimit()} levels deep in a part DocDown could "
                    + $"not set aside, beyond what DocDown reads safely, so the {documentNoun} cannot be read.",
                    exception);
            }

            // Only dangling relationships: hand on the original, so the SDK reports them as it always has
            return new PreparedPackage(package, []);
        }

        var notes = new List<string>();
        if (survey.DeepParts.Count > 0)
        {
            notes.Add(DescribeSetAsideParts(survey.DeepParts));
        }

        if (survey.DanglingRelationships.Count > 0)
        {
            notes.Add(DescribeDanglingRelationships(survey.DanglingRelationships.Count));
        }

        return new PreparedPackage(rewritten, notes);
    }

    /// <summary>
    ///     Decides whether any XML entry of a package carries a document type declaration (DTD).
    /// </summary>
    /// <param name="package">The package bytes. Must not be null.</param>
    /// <returns>
    ///     <see langword="true"/> when at least one <c>.xml</c> or <c>.rels</c> entry of the Zip
    ///     container declares a DTD before its root element; <see langword="false"/> otherwise,
    ///     including when the bytes are not a readable Zip container.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="package"/> is <see langword="null"/>.</exception>
    /// <remarks>
    ///     <para>
    ///         DocDown refuses every DTD, because a DTD can define entities that read other files or
    ///         expand without limit; the Open XML SDK and <c>System.IO.Packaging</c> enforce that by
    ///         prohibiting DTDs while parsing. Their error, though, explains how to enable DTD
    ///         processing, which misleads a reader. A reader calls this only once reading has already
    ///         failed, to tell whether a DTD is the reason, so the explanation can say so plainly. It
    ///         changes no outcome: a document with a DTD was unreadable before and still is.
    ///     </para>
    ///     <para>
    ///         The Zip container is read directly, so <c>[Content_Types].xml</c> and the relationship
    ///         entries are covered as well as the parts. Each entry is read only up to its root element:
    ///         first with DTDs prohibited, and, only when that fails, again with the DTD skipped
    ///         unparsed. A DTD is present exactly when the second read reaches the root and the first
    ///         did not; no DTD is ever processed. Pure apart from allocation; thread-safe.
    ///     </para>
    /// </remarks>
    public static bool ContainsDtd(byte[] package)
    {
        ArgumentNullException.ThrowIfNull(package);

        try
        {
            using var stream = new MemoryStream(package, writable: false);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            foreach (var entry in archive.Entries)
            {
                if ((entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                        || entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
                    && EntryDeclaresDtd(entry))
                {
                    return true;
                }
            }
        }
#pragma warning disable CA1031 // A container that cannot be read carries no identifiable DTD; the original fault stands
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }

        return false;
    }

    /// <summary>
    ///     Composes the explanation for a document refused because it carries a DTD.
    /// </summary>
    /// <param name="documentNoun">The plain noun for the document: <c>document</c>, <c>workbook</c>, or <c>presentation</c>.</param>
    /// <returns>
    ///     The sentence "The {noun} contains a DTD (a document type declaration). DocDown refuses DTDs for
    ///     safety, because they can define entities that read other files or expand without limit, so it
    ///     does not read this {noun}."
    /// </returns>
    /// <remarks>Names no part, because part names are text the document controls. Pure.</remarks>
    public static string DtdRefusalMessage(string documentNoun) =>
        $"The {documentNoun} contains a DTD (a document type declaration). DocDown refuses DTDs for safety, because "
        + $"they can define entities that read other files or expand without limit, so it does not read this {documentNoun}.";

    /// <summary>
    ///     Decides whether one Zip entry declares a DTD before its root element.
    /// </summary>
    /// <param name="entry">The entry to inspect.</param>
    /// <returns><see langword="true"/> when the entry's root is reachable only by skipping a DTD.</returns>
    /// <remarks>Side effect: decompresses the start of the entry, twice at most.</remarks>
    private static bool EntryDeclaresDtd(ZipArchiveEntry entry) =>
        !ReachesRootElement(entry, DtdProcessing.Prohibit) && ReachesRootElement(entry, DtdProcessing.Ignore);

    /// <summary>
    ///     Reads one Zip entry up to its root element under the given DTD handling.
    /// </summary>
    /// <param name="entry">The entry to read.</param>
    /// <param name="dtdProcessing">Whether a DTD is prohibited or skipped; never parsed.</param>
    /// <returns>
    ///     <see langword="true"/> when the root element was reached; <see langword="false"/> when the entry
    ///     ended first or was not well-formed before it.
    /// </returns>
    /// <remarks>No resolver is set, so nothing outside the entry is ever read. Side effect: decompresses the entry's start.</remarks>
    private static bool ReachesRootElement(ZipArchiveEntry entry, DtdProcessing dtdProcessing)
    {
        try
        {
            using var stream = entry.Open();
            using var reader = XmlReader.Create(
                stream, new XmlReaderSettings { DtdProcessing = dtdProcessing, XmlResolver = null });
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    return true;
                }
            }

            return false;
        }
        catch (XmlException)
        {
            return false;
        }
    }
    /// <summary>
    ///     Measures whether an XML stream nests its elements deeper than <see cref="MaxElementDepth"/>.
    /// </summary>
    /// <param name="xml">The XML stream to measure. Must not be null; it is read but not closed.</param>
    /// <param name="root">
    ///     The name of the stream's root element, or <see langword="null"/> when the stream ended or
    ///     failed before one was read.
    /// </param>
    /// <returns>
    ///     <see langword="true"/> as soon as an element beyond the limit is met; <see langword="false"/>
    ///     when the stream ends within the limit or is not well-formed before reaching it.
    /// </returns>
    /// <remarks>
    ///     <para>
    ///         Streams with an <see cref="XmlReader"/>, which keeps only the current element path, so the
    ///         measurement itself cannot exhaust the stack or build a tree, and it stops at the first
    ///         element past the limit rather than reading the rest of the part.
    ///     </para>
    ///     <para>
    ///         A document type declaration is skipped rather than refused, so that measuring never
    ///         changes how a document with a DTD is treated: the SDK refuses those itself. A part that
    ///         is not well-formed before the limit is reported as within it, because the SDK parses
    ///         parts in the same order and fails at the same point, before it could reach any deeper
    ///         nesting. Side effect: reads from <paramref name="xml"/>.
    ///     </para>
    /// </remarks>
    internal static bool ExceedsDepthLimit(Stream xml, out XmlQualifiedRoot? root)
    {
        ArgumentNullException.ThrowIfNull(xml);
        root = null;

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            CloseInput = false
        };

        try
        {
            using var reader = XmlReader.Create(xml, settings);
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                // The first element is the root, whose name a blank replacement keeps
                root ??= new XmlQualifiedRoot(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                if (reader.Depth + 1 > MaxElementDepth)
                {
                    return true;
                }
            }
        }
        catch (XmlException)
        {
            // Not well-formed before the limit: the SDK fails at the same point, before any deeper nesting
            return false;
        }

        return false;
    }

    /// <summary>
    ///     Opens a package read-only, lists its XML parts that nest beyond the limit, and lists its
    ///     relationships that point to parts the package does not contain.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <returns>
    ///     What the rewrite must change: whether the main part is too deep, the too-deep parts other
    ///     than the main part, and the dangling relationships, each in package order; empty when there
    ///     is nothing to change or the package cannot be opened.
    /// </returns>
    /// <remarks>
    ///     Every part whose content type names XML is measured (which includes VML and every Open XML
    ///     vocabulary), not only those a reader is known to load, so no audit of the SDK's access
    ///     points can miss one; a binary part among them fails the measurement at its first byte.
    ///     Relationship parts are not measured: the package reader parses them itself with a streaming
    ///     reader. A fault while opening the package or listing its parts leaves the package to the
    ///     SDK, which opens and lists it the same way and meets the same fault. A fault in one part,
    ///     or in one part's relationships, never stops the others being surveyed (see
    ///     <see cref="MeasurePart"/> and <see cref="CollectDanglingRelationships"/>), so a damaged
    ///     secondary part cannot hide a deep main part. Pure.
    /// </remarks>
    private static PackageSurvey Survey(byte[] package)
    {
        var deepParts = new List<DeepPart>();
        var dangling = new List<DanglingRelationship>();

        try
        {
            using var stream = new MemoryStream(package, writable: false);
            using var opened = Package.Open(stream, FileMode.Open, FileAccess.Read);
            var mainPartUri = FindMainPartUri(opened);

            // The package's own relationships, which name the main part and the document properties
            CollectDanglingRelationships(opened, null, opened.GetRelationships, dangling);

            foreach (var part in opened.GetParts())
            {
                if (PackUriHelper.IsRelationshipPartUri(part.Uri))
                {
                    continue;
                }

                CollectDanglingRelationships(opened, part.Uri, part.GetRelationships, dangling);

                if (!part.ContentType.Contains("xml", StringComparison.OrdinalIgnoreCase)
                    || !MeasurePart(part, out var root) || root is null)
                {
                    continue;
                }

                if (mainPartUri is not null && PackUriHelper.ComparePartUri(part.Uri, mainPartUri) == 0)
                {
                    return new PackageSurvey(true, [], []);
                }

                deepParts.Add(new DeepPart(part.Uri, RoleOf(part.ContentType), root));
            }
        }
#pragma warning disable CA1031 // A package the guard cannot open or survey is left to the SDK, which reports the same fault
        catch (Exception)
#pragma warning restore CA1031
        {
            return new PackageSurvey(false, [], []);
        }

        return new PackageSurvey(false, deepParts, dangling);
    }

    /// <summary>
    ///     Adds to a list every relationship of one source whose internal target is not a part of the package.
    /// </summary>
    /// <param name="package">The opened package, used to resolve and look up each target.</param>
    /// <param name="source">The URI of the part that owns the relationships, or <see langword="null"/> for the package itself.</param>
    /// <param name="relationships">Lists the source's relationships; called once.</param>
    /// <param name="dangling">The list to add each dangling relationship to.</param>
    /// <remarks>
    ///     An external relationship is never a part of the package, so it is left alone. A target that
    ///     does not resolve to a part name is also left alone, so the SDK keeps its own behavior for it.
    ///     A source whose relationships cannot be read is skipped as a whole and left to the SDK, which
    ///     reads them the same way. Side effect: appends to <paramref name="dangling"/>.
    /// </remarks>
    private static void CollectDanglingRelationships(
        Package package, Uri? source, Func<PackageRelationshipCollection> relationships, List<DanglingRelationship> dangling)
    {
        try
        {
            foreach (var relationship in relationships())
            {
                if (relationship.TargetMode != TargetMode.Internal || TargetExists(package, source, relationship))
                {
                    continue;
                }

                dangling.Add(new DanglingRelationship(source, relationship.Id));
            }
        }
#pragma warning disable CA1031 // Unreadable relationships are left to the SDK, which reads and reports them the same way
        catch (Exception)
#pragma warning restore CA1031
        {
            // Nothing is removed for a source whose relationships cannot be read
        }
    }

    /// <summary>
    ///     Decides whether an internal relationship's target is a part of the package.
    /// </summary>
    /// <param name="package">The opened package.</param>
    /// <param name="source">The URI of the owning part, or <see langword="null"/> for the package itself.</param>
    /// <param name="relationship">The internal relationship.</param>
    /// <returns>
    ///     <see langword="false"/> only when the target resolves to a part name the package does not
    ///     contain; <see langword="true"/> when it exists or does not resolve to a part name at all.
    /// </returns>
    /// <remarks>Pure over the opened package.</remarks>
    private static bool TargetExists(Package package, Uri? source, PackageRelationship relationship)
    {
        try
        {
            var target = PackUriHelper.ResolvePartUri(source ?? new Uri("/", UriKind.Relative), relationship.TargetUri);
            return package.PartExists(target);
        }
        catch (ArgumentException)
        {
            // Not a part name: not something this unit removes
            return true;
        }
    }
    /// <summary>
    ///     Measures one part, treating a part whose content cannot be read as within the limit.
    /// </summary>
    /// <param name="part">The part to measure.</param>
    /// <param name="root">The part's root element name, or <see langword="null"/> when none was read.</param>
    /// <returns><see langword="true"/> when the part nests beyond <see cref="MaxElementDepth"/>.</returns>
    /// <remarks>
    ///     A part whose stream cannot be opened or decompressed is left to the SDK: the SDK reads the
    ///     same bytes in the same order, so it fails at the same point, before it could reach any
    ///     nesting the measurement did not see. Side effect: reads the part's stream.
    /// </remarks>
    private static bool MeasurePart(PackagePart part, out XmlQualifiedRoot? root)
    {
        root = null;
        try
        {
            using var partStream = part.GetStream(FileMode.Open, FileAccess.Read);
            return ExceedsDepthLimit(partStream, out root);
        }
#pragma warning disable CA1031 // An unreadable part is left to the SDK, which meets the same fault before any deeper nesting
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }

    /// <summary>
    ///     Finds the URI of the package's main part from its package-level relationships.
    /// </summary>
    /// <param name="package">The opened package.</param>
    /// <returns>The main part's URI, or <see langword="null"/> when the package declares none.</returns>
    /// <remarks>
    ///     The main part is the target of the <c>officeDocument</c> package relationship, in either the
    ///     transitional or the Strict namespace. A target that does not resolve to a part name yields
    ///     <see langword="null"/>, so a too-deep part is then set aside like any other rather than
    ///     refused; either way it never reaches the SDK. Pure over the opened package.
    /// </remarks>
    private static Uri? FindMainPartUri(Package package)
    {
        var relationship = package.GetRelationshipsByType(TransitionalOfficeDocumentRelationship)
            .Concat(package.GetRelationshipsByType(StrictOfficeDocumentRelationship))
            .FirstOrDefault(candidate => candidate.TargetMode == TargetMode.Internal);
        if (relationship is null)
        {
            return null;
        }

        try
        {
            return PackUriHelper.ResolvePartUri(new Uri("/", UriKind.Relative), relationship.TargetUri);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    ///     Writes a copy of the package in which each too-deep part holds only an empty root element and
    ///     each dangling relationship is removed.
    /// </summary>
    /// <param name="package">The original package bytes.</param>
    /// <param name="deepParts">The parts to replace.</param>
    /// <param name="dangling">The relationships to remove.</param>
    /// <returns>The rewritten package bytes.</returns>
    /// <remarks>
    ///     The empty root keeps the original root's prefix, local name, and namespace, so the SDK
    ///     still recognizes the part's type and simply finds nothing in it, which every reader already
    ///     handles as an empty header, sheet, or slide. A removed relationship leaves any reference to
    ///     its id undeclared, which every reader already skips. Exceptions propagate to
    ///     <see cref="Prepare"/>, which decides what a failed rewrite means. Pure apart from allocation.
    /// </remarks>
    private static byte[] Rewrite(
        byte[] package, IReadOnlyList<DeepPart> deepParts, IReadOnlyList<DanglingRelationship> dangling)
    {
        using var stream = new MemoryStream();
        stream.Write(package);
        stream.Position = 0;

        using (var writable = Package.Open(stream, FileMode.Open, FileAccess.ReadWrite))
        {
            foreach (var deepPart in deepParts)
            {
                var part = writable.GetPart(deepPart.Uri);
                using var partStream = part.GetStream(FileMode.Create, FileAccess.Write);
                using var writer = XmlWriter.Create(partStream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
                writer.WriteStartDocument(standalone: true);
                writer.WriteStartElement(deepPart.Root.Prefix, deepPart.Root.LocalName, deepPart.Root.NamespaceUri);
                writer.WriteEndElement();
                writer.WriteEndDocument();
            }

            foreach (var relationship in dangling)
            {
                if (relationship.Source is null)
                {
                    writable.DeleteRelationship(relationship.Id);
                }
                else
                {
                    writable.GetPart(relationship.Source).DeleteRelationship(relationship.Id);
                }
            }
        }

        return stream.ToArray();
    }

    /// <summary>
    ///     Names the role of a part from its content type.
    /// </summary>
    /// <param name="contentType">The part's content type.</param>
    /// <returns>The role from <see cref="PartRoles"/>, or <see cref="OtherRole"/> when none matches.</returns>
    /// <remarks>Pure.</remarks>
    private static string RoleOf(string contentType)
    {
        foreach (var (suffix, role) in PartRoles)
        {
            if (contentType.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return role;
            }
        }

        return OtherRole;
    }

    /// <summary>
    ///     Composes the one note that reports every part set aside for nesting too deeply.
    /// </summary>
    /// <param name="deepParts">The set-aside parts; at least one.</param>
    /// <returns>
    ///     A sentence such as "2 header parts and 1 other part were not read because their XML nests
    ///     more than 256 levels deep, beyond what DocDown reads safely."
    /// </returns>
    /// <remarks>
    ///     Roles are listed in the fixed order of <see cref="PartRoles"/>, with other parts last, so the
    ///     note is deterministic whatever the package order. Pure.
    /// </remarks>
    private static string DescribeSetAsideParts(IReadOnlyList<DeepPart> deepParts)
    {
        // Count the parts of each role, in the table's order with other parts last
        var order = PartRoles.Select(entry => entry.Role).Append(OtherRole).Distinct().ToList();
        var groups = deepParts
            .GroupBy(part => part.Role)
            .OrderBy(group => order.IndexOf(group.Key))
            .Select(group => DescribeCount(group.Count(), group.Key))
            .ToList();

        var subject = groups.Count switch
        {
            1 => groups[0],
            2 => $"{groups[0]} and {groups[1]}",
            _ => $"{string.Join(", ", groups.Take(groups.Count - 1))}, and {groups[^1]}"
        };

        var single = deepParts.Count == 1;
        return $"{subject} {(single ? "was" : "were")} not read because {(single ? "its" : "their")} XML nests more "
            + $"than {FormatLimit()} levels deep, beyond what DocDown reads safely.";
    }

    /// <summary>
    ///     Composes the one note that reports every relationship removed because its part is missing.
    /// </summary>
    /// <param name="count">The number of removed relationships; at least one.</param>
    /// <returns>
    ///     A sentence such as "1 relationship in the package points to a part that is missing, so that
    ///     item was skipped."
    /// </returns>
    /// <remarks>
    ///     Names neither the missing parts nor the relationship types, because both are text the
    ///     document controls. Pure.
    /// </remarks>
    private static string DescribeDanglingRelationships(int count) =>
        count == 1
            ? "1 relationship in the package points to a part that is missing, so that item was skipped."
            : $"{count.ToString(CultureInfo.InvariantCulture)} relationships in the package point to parts that are "
                + "missing, so those items were skipped.";

    /// <summary>
    ///     Formats a count of parts of one role, such as "1 header part" or "3 slide parts".
    /// </summary>
    /// <param name="count">The number of parts; at least one.</param>
    /// <param name="role">The role name.</param>
    /// <returns>The counted phrase.</returns>
    /// <remarks>Pure.</remarks>
    private static string DescribeCount(int count, string role) =>
        $"{count.ToString(CultureInfo.InvariantCulture)} {role} {(count == 1 ? "part" : "parts")}";

    /// <summary>
    ///     Formats the depth limit for a message.
    /// </summary>
    /// <returns>The limit as invariant digits.</returns>
    /// <remarks>Pure.</remarks>
    private static string FormatLimit() => MaxElementDepth.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    ///     One too-deep part to set aside: where it is, what role it plays, and its root element's name.
    /// </summary>
    /// <param name="Uri">The part's URI within the package.</param>
    /// <param name="Role">The role a note names it by.</param>
    /// <param name="Root">The root element's name, kept by the empty replacement.</param>
    /// <remarks>Immutable and thread-safe.</remarks>
    private sealed record DeepPart(Uri Uri, string Role, XmlQualifiedRoot Root);

    /// <summary>
    ///     One relationship to remove because its internal target is not a part of the package.
    /// </summary>
    /// <param name="Source">The URI of the part that owns it, or <see langword="null"/> for the package itself.</param>
    /// <param name="Id">The relationship id within its source.</param>
    /// <remarks>Immutable and thread-safe.</remarks>
    private sealed record DanglingRelationship(Uri? Source, string Id);

    /// <summary>
    ///     What a survey found the rewrite must change.
    /// </summary>
    /// <param name="MainPartTooDeep">Whether the main part nests beyond the limit, which refuses the package.</param>
    /// <param name="DeepParts">The too-deep parts other than the main part.</param>
    /// <param name="DanglingRelationships">The relationships whose internal target is missing.</param>
    /// <remarks>Immutable apart from the lists, which only the survey fills. Thread-safe once returned.</remarks>
    private sealed record PackageSurvey(
        bool MainPartTooDeep, IReadOnlyList<DeepPart> DeepParts, IReadOnlyList<DanglingRelationship> DanglingRelationships);
}

/// <summary>
///     The qualified name of a part's root element: its prefix, local name, and namespace.
/// </summary>
/// <param name="Prefix">The namespace prefix as written, or empty for the default namespace.</param>
/// <param name="LocalName">The element's local name.</param>
/// <param name="NamespaceUri">The element's namespace URI, or empty when it has none.</param>
/// <remarks>
///     Keeping all three lets an empty replacement part declare the same root the SDK expects for the
///     part's type. Immutable and thread-safe.
/// </remarks>
internal sealed record XmlQualifiedRoot(string Prefix, string LocalName, string NamespaceUri);

/// <summary>
///     A package ready for the Open XML SDK, with the notes describing anything set aside to make it so.
/// </summary>
/// <param name="Bytes">
///     The bytes to open: the original package when nothing needed setting aside, otherwise the
///     rewritten copy.
/// </param>
/// <param name="Notes">
///     Plain-language notes for the extraction, one per kind of part set aside; empty when the
///     package was returned unchanged. A reader carries them on its model so the emitter reports them.
/// </param>
/// <remarks>Immutable apart from the byte array, which callers must not modify. Thread-safe.</remarks>
internal sealed record PreparedPackage(byte[] Bytes, IReadOnlyList<string> Notes)
{
    /// <summary>
    ///     Opens a read-only stream over the prepared bytes for the SDK.
    /// </summary>
    /// <returns>A new, seekable, read-only stream positioned at the start; the caller disposes it.</returns>
    /// <remarks>Allocates a stream over the existing array without copying it.</remarks>
    public MemoryStream OpenRead() => new(Bytes, writable: false);
}
