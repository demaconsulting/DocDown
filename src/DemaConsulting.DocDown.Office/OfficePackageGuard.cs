using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.IO.Packaging;
using System.Text;
using System.Xml;

namespace DemaConsulting.DocDown.Office;

/// <summary>
///     Inspects an Office package before anything parses its XML, refuses what DocDown never reads,
///     and sets aside what the Open XML SDK cannot read safely.
/// </summary>
/// <remarks>
///     <para>
///         The first pass reads the Zip container directly, entry by entry, before
///         <c>System.IO.Packaging</c> or the Open XML SDK parses any of it, after refusing a container
///         that declares more than <see cref="MaxPackageEntries"/> entries or whose central directory,
///         measured from the layout, is larger than <see cref="MaxCentralDirectoryBytes"/>. An entry is XML when its
///         content says so (after an optional byte order mark and whitespace it starts with
///         <c>&lt;</c>), whatever its name or content type, so the content types entry, every
///         relationship entry, the document properties, and parts no reader loads are all covered.
///         Any XML entry that declares a document type declaration (DTD) refuses the whole package
///         with <see cref="DtdRefusalMessage"/>, because a DTD can define entities that read other
///         files or expand without limit. The prolog is read for at most <see cref="MaxPrologBytes"/>,
///         and an entry still undecided there (whitespace, comments, or declarations running on past
///         the bound) fails closed: it refuses the package with <see cref="UndecidedPrologMessage"/>
///         rather than being taken for non-XML. The same pass counts each XML entry's decompressed size
///         against <see cref="MaxPartXmlBytes"/> and the package's against
///         <see cref="MaxPackageXmlBytes"/>, so a small file cannot stand for gigabytes of XML.
///     </para>
///     <para>
///         The Open XML SDK builds its document object model by recursion, one stack frame per level
///         of element nesting. A part that nests deeply enough exhausts the thread's stack, and a
///         stack overflow cannot be caught in .NET: it ends the whole process, not just the
///         extraction. The second pass therefore streams every part the first pass classified as XML
///         through an <see cref="XmlReader"/>, which reads iteratively and never builds a tree, and
///         measures the deepest element nesting.
///     </para>
///     <para>
///         A part nested beyond <see cref="MaxElementDepth"/>, or larger than
///         <see cref="MaxPartXmlBytes"/>, is handled by its role. When it is the package's main part
///         (the document, workbook, or presentation part), nothing useful can be read without it, so
///         the package is refused with an <see cref="InvalidDataException"/> that Core turns into an
///         unreadable result; an oversized worksheet is refused the same way (see
///         <see cref="MaxPartXmlBytes"/>). Any other part (a header, a comments part, a slide) is
///         replaced, in a rewritten copy of the package, by an empty root element of the same name
///         (read within <see cref="MaxRootProbeBytes"/>; a root that cannot be read refuses the
///         package), and one note per reason reports how many parts of which roles were set aside. Notes name
///         parts by role and never by part name, because part names are text an author controls.
///     </para>
///     <para>
///         In the same pass it removes every internal relationship whose target part the package
///         does not contain. The SDK fails the whole relationship map of the part that declares such a
///         relationship on first access, so one dangling item in a damaged file would otherwise cost
///         the whole document; once it is removed, the item is simply absent and is skipped like any
///         undeclared reference, and one note reports how many relationships were removed.
///     </para>
///     <para>
///         The Visio reader, which uses neither the SDK nor a recursive loader, needs only the DTD
///         refusal (with the entry-count bound and the prolog bound that keep it safe), and calls
///         <see cref="ThrowIfDtd"/> for it. A package that needs no change is
///         returned byte-for-byte, so ordinary documents read exactly as before. A package this unit
///         cannot open or measure is also returned unchanged, so the SDK reports its own error as it
///         always has. Stateless and thread-safe.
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

    /// <summary>The most decompressed bytes one XML entry of a package may hold and still be read: 256 MiB.</summary>
    /// <remarks>
    ///     <para>
    ///         Tied to the Excel reader's text budget of 16,000,000 characters (the same budget the PDF
    ///         backend applies to one document's text): 256 MiB is sixteen bytes of XML for every
    ///         character of that budget, which covers three-byte UTF-8 text and the markup Excel wraps
    ///         around each short cell value (a cell reference, a style, and a type). A worksheet larger
    ///         than that holds more than the reader could take within its text budget in all but
    ///         contrived layouts, so refusing it loses nothing the reader would have extracted. Real
    ///         parts are far smaller: a slide, header, or chart is kilobytes, and a large real worksheet
    ///         tens of megabytes.
    ///     </para>
    ///     <para>
    ///         The cap bounds the XML the Open XML SDK materializes for one part, which a crafted file
    ///         can otherwise inflate a thousandfold through compression: about 250 KB of repeated cells
    ///         decompress to 256 MiB. It does not make the SDK's memory proportional to the cap's text;
    ///         the SDK's object model of a part is several times the part's size. An oversized
    ///         worksheet refuses the whole workbook, like an oversized main part, rather than being set
    ///         aside, because a worksheet's sheet data is the workbook's content: read as empty, it
    ///         would show a complete-looking workbook whose note on cells left out understates the loss.
    ///         Any other oversized part is set aside with a note. The same cap applies to Word and
    ///         PowerPoint packages, so the guard treats every SDK-based format alike.
    ///     </para>
    /// </remarks>
    internal const long MaxPartXmlBytes = 256L * 1024 * 1024;

    /// <summary>The most decompressed bytes all the XML entries of one package may hold together: 1 GiB.</summary>
    /// <remarks>
    ///     Four times <see cref="MaxPartXmlBytes"/>: room for a main part at the per-part cap alongside
    ///     its shared strings, styles, and further sheets, while bounding the XML the SDK may hold at
    ///     once, because the SDK keeps every part it has loaded in memory until the package is closed.
    ///     Every XML entry counts, up to the per-part cap plus one byte, including those that will be
    ///     set aside, so the first pass itself never decompresses more than this plus one part. A
    ///     package over it is refused, because no single part can be named as the cause. Binary entries
    ///     (images, embedded files) do not count: none of them is parsed as XML. A rewrite that sets a part
    ///     aside counts them against <see cref="MaxRewriteBytes"/>, because it decompresses them.
    /// </remarks>
    internal const long MaxPackageXmlBytes = 1024L * 1024 * 1024;

    /// <summary>
    ///     The most decompressed bytes the entries a set-aside rewrite keeps may hold together, binary
    ///     entries included: <see cref="MaxPackageXmlBytes"/>, 1 GiB.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Setting a part aside copies the package with every other entry decompressed and compressed
    ///         again, images and embedded files as well as XML, so a small package with one deep part and
    ///         one highly compressible binary entry could otherwise force gigabytes of work and a copy as
    ///         large in memory. The sizes the kept entries declare are summed before anything is written,
    ///         and the bytes actually decompressed are counted while streaming, because a declared size
    ///         can lie; either over the budget refuses the document.
    ///     </para>
    ///     <para>
    ///         The package budget is reused because it already bounds what DocDown lets one package
    ///         decompress to for the SDK, and the rewrite's copy, held in one in-memory buffer, must stay
    ///         well within the 2 GiB a single .NET array can hold. Real documents that need a part set
    ///         aside are damaged or crafted, and real documents' media are far below a gigabyte, so the
    ///         budget refuses nothing a reader would have extracted. A package that needs no rewrite is
    ///         not affected: its binary entries are never decompressed by the guard.
    ///     </para>
    /// </remarks>
    internal const long MaxRewriteBytes = MaxPackageXmlBytes;

    /// <summary>The most decompressed bytes the first pass reads from an entry to decide what it is: 1 MiB.</summary>
    /// <remarks>
    ///     <para>
    ///         Before its first element an XML entry holds only whitespace, the XML declaration,
    ///         processing instructions, comments, and perhaps a document type declaration. Office writes a
    ///         declaration of under a hundred bytes and nothing else, so a real prolog is far below this
    ///         bound; the bound exists for an entry that is crafted to keep the scan undecided, with
    ///         megabytes of leading whitespace or a comment that never ends.
    ///     </para>
    ///     <para>
    ///         An entry still undecided at the bound fails closed: it refuses the whole package (see
    ///         <see cref="UndecidedPrologMessage"/>). It is not treated as non-XML, which would let it
    ///         escape both size caps and the depth measurement, and it is not read further looking for a
    ///         document type declaration, which would make the bound meaningless. A part that starts with
    ///         that much padding is not one any Office application writes, so refusing it loses nothing
    ///         a reader would have extracted.
    ///     </para>
    /// </remarks>
    internal const int MaxPrologBytes = 1024 * 1024;

    /// <summary>
    ///     The most decompressed bytes read from an oversized secondary part to find the name of its root
    ///     element: <see cref="MaxPrologBytes"/> plus 64 KiB.
    /// </summary>
    /// <remarks>
    ///     The first pass has already refused any entry whose first element does not begin within
    ///     <see cref="MaxPrologBytes"/>, so this bound leaves 64 KiB for the root's start tag, many times
    ///     the namespace declarations a real root carries. A root that cannot be read within it (a start
    ///     tag longer than that, or anything else that stops the probe) refuses the package, because an
    ///     oversized part must never reach the Open XML SDK and cannot be set aside without its root's
    ///     name.
    /// </remarks>
    internal const int MaxRootProbeBytes = MaxPrologBytes + (64 * 1024);

    /// <summary>The most Zip entries a package may list and still be read: 100,000.</summary>
    /// <remarks>
    ///     <para>
    ///         Every entry costs the scan a little work however small it is (a central directory record
    ///         to read, a name to normalize, a stream to open), so without a bound a small file listing
    ///         millions of tiny entries could drive unbounded work and memory while staying under every
    ///         byte cap. The count is checked from the central directory before any entry is opened, and
    ///         a package over it is refused.
    ///     </para>
    ///     <para>
    ///         Real packages list far fewer: an ordinary document has tens of entries, and a workbook
    ///         with thousands of sheets, or a presentation with thousands of slides and their media, a
    ///         few thousand to some tens of thousands once every relationship entry is counted. 100,000
    ///         is above the 65,535 entries a Zip container can list at all without the Zip64 extension,
    ///         so no package an ordinary Zip writer produces is refused, while the work a crafted one can
    ///         force stays bounded.
    ///     </para>
    /// </remarks>
    internal const int MaxPackageEntries = 100_000;

    /// <summary>
    ///     The most decompressed bytes the first pass reads, across every entry of a package, before each
    ///     entry's first element or DTD is reached: 128 MiB.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <see cref="MaxPrologBytes"/> bounds one entry's prolog, but a package can list up to
    ///         <see cref="MaxPackageEntries"/> entries, each with a prolog of almost that bound, which would
    ///         make the scan decompress tens of gigabytes while every single entry stays within its own
    ///         bound. This budget bounds the total instead: every byte read from an entry before the scan
    ///         has decided what it is counts against it, and a package that uses it up is refused (see
    ///         <see cref="PrologBudgetMessage"/>), because its remaining entries cannot be shown to be free
    ///         of a DTD.
    ///     </para>
    ///     <para>
    ///         The first read of each entry is only <see cref="PrologFirstReadBytes"/> long, and an Office
    ///         prolog is under a hundred bytes, so an ordinary entry is decided within that read: even
    ///         <see cref="MaxPackageEntries"/> ordinary entries use under 50 MiB of the budget, and no real
    ///         package is refused by it.
    ///     </para>
    /// </remarks>
    internal const long MaxPackagePrologBytes = 128L * 1024 * 1024;

    /// <summary>The largest central directory, in bytes, a package may hold and still be read: 64 MiB.</summary>
    /// <remarks>
    ///     <para>
    ///         Listing a Zip container's entries reads its whole central directory into memory, one record
    ///         per entry, before any count can be checked on the list. The count and the size of the
    ///         directory are therefore checked first, from the end-of-central-directory records alone. A
    ///         central directory record is 46 bytes plus the entry's name and extra fields, so
    ///         <see cref="MaxPackageEntries"/> entries with ordinary names take a few megabytes; 64 MiB
    ///         leaves room for long names while refusing a directory crafted to be read into memory for
    ///         nothing.
    ///     </para>
    ///     <para>
    ///         The size field those records declare is not what bounds the read: the Zip reader ignores it
    ///         and reads records from the directory's offset for as long as they follow one another. The
    ///         size checked against this cap is therefore taken from the layout, as the distance from the
    ///         directory's offset to the end record that follows the directory, and a package whose
    ///         declared offset and size do not fit before that record is refused as well, whatever size it
    ///         declares (see <see cref="TryReadDeclaredDirectory"/>).
    ///     </para>
    /// </remarks>
    internal const long MaxCentralDirectoryBytes = 64L * 1024 * 1024;

    /// <summary>The number of decompressed bytes the first read of each entry takes: 512.</summary>
    /// <remarks>
    ///     Enough for an XML declaration and the start of the first element of any Office part, so an
    ///     ordinary entry is decided in one small read and costs <see cref="MaxPackagePrologBytes"/> at
    ///     most this much; an entry still undecided after it is read on in <see cref="ReadBufferLength"/>
    ///     blocks, each counted against the budget.
    /// </remarks>
    private const int PrologFirstReadBytes = 512;

    /// <summary>The bytes an entry's first read must take, when the entry holds them, to decide its text encoding.</summary>
    /// <remarks>A UTF-32 byte order mark, the longest pattern <see cref="DetectEncoding"/> tells apart, is four bytes.</remarks>
    private const int EncodingProbeBytes = 4;

    /// <summary>The signature of the end-of-central-directory record, read as a little-endian integer.</summary>
    private const uint EndOfCentralDirectorySignature = 0x06054b50;

    /// <summary>The signature of a central-directory file header, which the central directory starts with (Zip specification 4.3.12).</summary>
    private const uint CentralDirectoryHeaderSignature = 0x02014b50;

    /// <summary>The offset, in the end-of-central-directory record, of its 16-bit comment length (Zip specification 4.3.16).</summary>
    private const int EndOfCentralDirectoryCommentLengthOffset = 20;

    /// <summary>The signature of the Zip64 end-of-central-directory locator.</summary>
    private const uint Zip64LocatorSignature = 0x07064b50;

    /// <summary>The signature of the Zip64 end-of-central-directory record.</summary>
    private const uint Zip64EndOfCentralDirectorySignature = 0x06064b50;

    /// <summary>The fixed length of the end-of-central-directory record, before its comment.</summary>
    private const int EndOfCentralDirectoryLength = 22;

    /// <summary>The length of the Zip64 end-of-central-directory locator, which precedes the record above.</summary>
    private const int Zip64LocatorLength = 20;

    /// <summary>The fixed length of the Zip64 end-of-central-directory record, before its extensible data.</summary>
    private const int Zip64EndOfCentralDirectoryLength = 56;

    /// <summary>The longest comment an end-of-central-directory record can carry, which bounds the backward search for it.</summary>
    private const int MaxZipCommentLength = ushort.MaxValue;

    /// <summary>The offset, in the end-of-central-directory record, of its 16-bit total entry count (Zip specification 4.3.16).</summary>
    private const int EndOfCentralDirectoryEntryCountOffset = 10;

    /// <summary>The offset, in the end-of-central-directory record, of its 32-bit central-directory size (Zip specification 4.3.16).</summary>
    private const int EndOfCentralDirectorySizeOffset = 12;

    /// <summary>The offset, in the end-of-central-directory record, of its 32-bit central-directory offset (Zip specification 4.3.16).</summary>
    private const int EndOfCentralDirectoryStartOffset = 16;

    /// <summary>The offset, in the Zip64 locator, of the 64-bit position of the Zip64 record (Zip specification 4.3.15).</summary>
    private const int Zip64LocatorRecordPositionOffset = 8;

    /// <summary>The offset, in the Zip64 end-of-central-directory record, of its 64-bit total entry count (Zip specification 4.3.14).</summary>
    private const int Zip64EntryCountOffset = 32;

    /// <summary>The offset, in the Zip64 end-of-central-directory record, of its 64-bit central-directory size (Zip specification 4.3.14).</summary>
    private const int Zip64SizeOffset = 40;

    /// <summary>The offset, in the Zip64 end-of-central-directory record, of its 64-bit central-directory offset (Zip specification 4.3.14).</summary>
    private const int Zip64StartOffset = 48;

    /// <summary>
    ///     The capacity, in bytes, a set-aside rewrite's buffer starts at before it grows: 64 KiB, or the
    ///     original package's length when that is smaller.
    /// </summary>
    /// <remarks>
    ///     The rewrite's buffer grows only as entries are written into it, and every kept entry's bytes
    ///     are counted against the rewrite budget (<see cref="MaxRewriteBytes"/>) before they are written,
    ///     so a rewrite refused for its budget, or one that replaces a large part with an empty one, never
    ///     holds a buffer as large as the original package. 64 KiB holds a small document's copy outright.
    /// </remarks>
    private const int InitialRewriteCapacity = 64 * 1024;

    /// <summary>
    ///     The fixed allowance, in bytes, by which a kept entry's compressed data may exceed the
    ///     decompressed size it declares before the declaration is taken to be false.
    /// </summary>
    /// <remarks>
    ///     A stored entry's compressed data is exactly its content, and Deflate (and Deflate64) expand
    ///     incompressible data by about 5 bytes in every 16 to 64 KiB block plus a few bytes in all, so
    ///     an honest entry's compressed size never exceeds its declared size by more than a thousandth
    ///     of it plus this allowance (see <see cref="IsDeclaredLengthPlausible"/>). The allowance is many
    ///     times the fixed overhead of any method .NET reads.
    /// </remarks>
    private const long CompressionOverheadAllowance = 1024;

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

    /// <summary>The role of a worksheet part, which an oversized part refuses rather than sets aside.</summary>
    private const string WorksheetRole = "worksheet";

    /// <summary>The Zip entry that maps parts to content types; the package reader parses it on opening.</summary>
    private const string ContentTypesEntry = "[Content_Types].xml";

    /// <summary>The number of bytes read from an entry at a time.</summary>
    /// <remarks>Large enough that counting a part's size costs little per call; the scan rents one buffer of it for all its entries.</remarks>
    private const int ReadBufferLength = 16 * 1024;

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
        ("spreadsheetml.worksheet+xml", WorksheetRole),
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

    /// <summary>UTF-8 without a byte order mark, decoding invalid bytes to a replacement character.</summary>
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <summary>Little-endian UTF-16, decoding invalid bytes to a replacement character.</summary>
    private static readonly Encoding Utf16LittleEndian = new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: false);

    /// <summary>Big-endian UTF-16, decoding invalid bytes to a replacement character.</summary>
    private static readonly Encoding Utf16BigEndian = new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: false);

    /// <summary>Little-endian UTF-32, decoding invalid bytes to a replacement character.</summary>
    private static readonly Encoding Utf32LittleEndian = new UTF32Encoding(bigEndian: false, byteOrderMark: false, throwOnInvalidCharacters: false);

    /// <summary>Big-endian UTF-32, decoding invalid bytes to a replacement character.</summary>
    private static readonly Encoding Utf32BigEndian = new UTF32Encoding(bigEndian: true, byteOrderMark: false, throwOnInvalidCharacters: false);

    /// <summary>
    ///     The most characters any encoding the scan detects can decode from one read of
    ///     <see cref="ReadBufferLength"/> bytes, which sizes the scan's one character buffer.
    /// </summary>
    private static readonly int MaxCharactersPerRead =
        new[] { Utf8, Utf16LittleEndian, Utf16BigEndian, Utf32LittleEndian, Utf32BigEndian }
            .Max(encoding => encoding.GetMaxCharCount(ReadBufferLength));

    /// <summary>
    ///     What the first characters of an entry say it is.
    /// </summary>
    private enum EntryKind
    {
        /// <summary>Not XML: empty, or its first character after whitespace is not <c>&lt;</c>.</summary>
        NotXml,

        /// <summary>XML with no document type declaration before its first element.</summary>
        Xml,

        /// <summary>XML that declares a document type declaration (DTD) before its first element.</summary>
        XmlWithDtd,

        /// <summary>
        ///     Still undecided after <see cref="MaxPrologBytes"/>: whitespace, comments, or declarations
        ///     ran on past the bound without reaching a first element or a DTD.
        /// </summary>
        Undecided,

        /// <summary>
        ///     Still undecided when the prologs of the package's entries together had used up
        ///     <see cref="MaxPackagePrologBytes"/>.
        /// </summary>
        PrologBudgetExhausted
    }

    /// <summary>
    ///     Why a part was set aside.
    /// </summary>
    private enum SetAsideReason
    {
        /// <summary>The part nests its elements deeper than <see cref="MaxElementDepth"/>.</summary>
        Depth,

        /// <summary>The part decompresses to more than the per-part cap.</summary>
        Size
    }

    /// <summary>
    ///     Reads a whole document stream into memory, from its first byte, reusing the stream's own
    ///     buffer when it already holds the whole document.
    /// </summary>
    /// <param name="stream">The document stream. Must not be null and must be readable.</param>
    /// <returns>
    ///     The document bytes: the stream's own backing array when the stream is a read-only
    ///     <see cref="MemoryStream"/> that exposes its buffer and spans all of it; otherwise a new array.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stream"/> is <see langword="null"/>.</exception>
    /// <remarks>
    ///     <para>
    ///         A seekable stream is read from its start, matching the package reader, which addresses a Zip
    ///         container by absolute position whatever the stream's current position. The buffer is what
    ///         <see cref="Prepare(byte[], string)"/> and <see cref="ThrowIfDtd"/> inspect and, when needed,
    ///         rewrite into a buffer of their own; neither ever writes to it.
    ///     </para>
    ///     <para>
    ///         The extractors already buffer the source into an array and hand the reader a read-only,
    ///         publicly visible <see cref="MemoryStream"/> over it, so the array is reused rather than
    ///         copied, and only one full copy of the package is alive while it is read. A writable stream
    ///         is always copied, so a later write by the caller cannot change what is being read. Side
    ///         effect: reads the stream to its end, or not at all when its buffer is reused.
    ///     </para>
    /// </remarks>
    public static byte[] ReadAllBytes(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        // A read-only memory stream over a whole array already holds the document: reuse it
        if (stream is MemoryStream { CanWrite: false } memory
            && memory.TryGetBuffer(out var segment)
            && segment.Array is { } array
            && segment.Offset == 0
            && segment.Count == array.Length)
        {
            return array;
        }

        if (stream.CanSeek)
        {
            stream.Position = 0;
        }

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>
    ///     Inspects a package and returns the bytes the Open XML SDK may safely open, with any notes
    ///     about what was set aside.
    /// </summary>
    /// <param name="package">The package bytes. Must not be null.</param>
    /// <param name="documentNoun">
    ///     The plain noun for the document in messages: <c>document</c>, <c>workbook</c>, or
    ///     <c>presentation</c>. Must not be null or blank.
    /// </param>
    /// <returns>
    ///     The prepared package: the original bytes with no notes when nothing needs setting aside,
    ///     otherwise a rewritten copy whose too-deep or oversized secondary parts are empty and whose
    ///     relationships to missing parts are removed, with one note for each kind of change.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="package"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="documentNoun"/> is blank.</exception>
    /// <exception cref="InvalidDataException">
    ///     Thrown when any XML entry declares a DTD (the message is <see cref="DtdRefusalMessage"/>), when
    ///     an entry's first element does not begin within <see cref="MaxPrologBytes"/> (the message is
    ///     <see cref="UndecidedPrologMessage"/>), when the container declares or lists more than
    ///     <see cref="MaxPackageEntries"/> entries, when its central directory, measured from the layout, is
    ///     larger than <see cref="MaxCentralDirectoryBytes"/> or does not fit before the record that follows
    ///     it, when the prologs of its entries together run past <see cref="MaxPackagePrologBytes"/> (the
    ///     message is <see cref="PrologBudgetMessage"/>), when the package's XML exceeds
    ///     <see cref="MaxPackageXmlBytes"/>, when the main part, a worksheet, the content types entry, or a
    ///     relationship entry exceeds <see cref="MaxPartXmlBytes"/>, when the main part nests deeper than
    ///     <see cref="MaxElementDepth"/>, when an oversized secondary part's root element cannot be read
    ///     within <see cref="MaxRootProbeBytes"/>, when setting a part aside would decompress more than
    ///     <see cref="MaxRewriteBytes"/> of the entries kept, or when a part that must be set aside cannot
    ///     be. Core reports each as an unreadable document with the message as its explanation; the caller
    ///     should let it propagate.
    /// </exception>
    /// <remarks>
    ///     The production path; uses <see cref="MaxPartXmlBytes"/>, <see cref="MaxPackageXmlBytes"/>, and
    ///     <see cref="MaxRewriteBytes"/>. See <see cref="Prepare(byte[], string, long, long, long)"/>.
    /// </remarks>
    public static PreparedPackage Prepare(byte[] package, string documentNoun) =>
        Prepare(package, documentNoun, MaxPartXmlBytes, MaxPackageXmlBytes, MaxRewriteBytes);

    /// <summary>
    ///     Inspects a package within the supplied size caps, with the production rewrite budget, and
    ///     returns the bytes the Open XML SDK may safely open, with any notes about what was set aside.
    /// </summary>
    /// <param name="package">The package bytes. Must not be null.</param>
    /// <param name="documentNoun">The plain noun for the document in messages. Must not be null or blank.</param>
    /// <param name="maxPartXmlBytes">The most decompressed bytes one XML entry may hold; at least 1.</param>
    /// <param name="maxPackageXmlBytes">The most decompressed bytes all XML entries may hold together; at least 1.</param>
    /// <returns>The prepared package, as for <see cref="Prepare(byte[], string)"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="package"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="documentNoun"/> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when either cap is less than 1.</exception>
    /// <exception cref="InvalidDataException">As for <see cref="Prepare(byte[], string)"/>, against the supplied caps.</exception>
    /// <remarks>
    ///     For unit tests of the size caps; uses <see cref="MaxRewriteBytes"/>. See
    ///     <see cref="Prepare(byte[], string, long, long, long)"/>.
    /// </remarks>
    internal static PreparedPackage Prepare(byte[] package, string documentNoun, long maxPartXmlBytes, long maxPackageXmlBytes) =>
        Prepare(package, documentNoun, maxPartXmlBytes, maxPackageXmlBytes, MaxRewriteBytes);

    /// <summary>
    ///     Inspects a package within the supplied size caps and returns the bytes the Open XML SDK may
    ///     safely open, with any notes about what was set aside.
    /// </summary>
    /// <param name="package">The package bytes. Must not be null.</param>
    /// <param name="documentNoun">The plain noun for the document in messages. Must not be null or blank.</param>
    /// <param name="maxPartXmlBytes">The most decompressed bytes one XML entry may hold; at least 1.</param>
    /// <param name="maxPackageXmlBytes">The most decompressed bytes all XML entries may hold together; at least 1.</param>
    /// <param name="maxRewriteBytes">
    ///     The most decompressed bytes the entries kept by a set-aside rewrite, binary entries included,
    ///     may hold together; at least 1.
    /// </param>
    /// <returns>The prepared package, as for <see cref="Prepare(byte[], string)"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="package"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="documentNoun"/> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when any cap is less than 1.</exception>
    /// <exception cref="InvalidDataException">As for <see cref="Prepare(byte[], string)"/>, against the supplied caps.</exception>
    /// <remarks>
    ///     <para>
    ///         The decisions are made in a fixed order, all before anything else parses the package: the
    ///         number of entries first, from the central directory before any entry is opened (see
    ///         <see cref="MaxPackageEntries"/>); then a
    ///         DTD in any XML entry, so the DTD explanation is given exactly when a DTD was found
    ///         and never for another fault (an entry whose prolog runs past <see cref="MaxPrologBytes"/>
    ///         is refused at the same point, because it cannot be shown to be free of one); then the
    ///         size caps; then nesting depth and dangling relationships. A relationship to a part the
    ///         package does not contain is removed because
    ///         the Open XML SDK fails the whole relationship map of the part that declares it on first
    ///         access, so one dangling item would otherwise cost the entire document.
    ///     </para>
    ///     <para>
    ///         A rewrite that sets a part aside is written into one growing buffer that starts at
    ///         <see cref="InitialRewriteCapacity"/> and grows only as kept entries, each counted against
    ///         <paramref name="maxRewriteBytes"/> before it is written, are copied into it, so it never
    ///         holds more than the budget allows and a large part replaced by an empty one costs no buffer
    ///         of its size; a rewrite that only removes dangling relationships starts at the original's
    ///         length, because it copies the original whole, so a package larger than
    ///         <paramref name="maxRewriteBytes"/> is refused before that copy is made. That
    ///         buffer itself, with the length written, is handed on without a trimmed copy; removing
    ///         dangling relationships edits the same buffer in place. The guard keeps no reference to the
    ///         original once the rewrite is written, so apart from the caller's own array only the
    ///         rewritten copy stays alive. A rewrite that would decompress more than
    ///         <paramref name="maxRewriteBytes"/> refuses the package (see <see cref="MaxRewriteBytes"/>).
    ///     </para>
    ///     <para>
    ///         This overload exists so unit tests can prove the caps with small packages. Pure apart from
    ///         allocation: the input array is never modified. A package that cannot be opened or
    ///         surveyed is returned unchanged so the SDK raises its usual error, and so is a package
    ///         whose only change, the removal of dangling relationships, cannot be written.
    ///         Thread-safe.
    ///     </para>
    /// </remarks>
    internal static PreparedPackage Prepare(
        byte[] package, string documentNoun, long maxPartXmlBytes, long maxPackageXmlBytes, long maxRewriteBytes) =>
        Prepare(package, documentNoun, maxPartXmlBytes, maxPackageXmlBytes, maxRewriteBytes, ScanLimits.Default);

    /// <summary>
    ///     Inspects a package within the supplied size caps, rewrite budget, and scan limits, and returns the
    ///     bytes the Open XML SDK may safely open, with any notes about what was set aside.
    /// </summary>
    /// <param name="package">The package bytes. Must not be null.</param>
    /// <param name="documentNoun">The plain noun for the document in messages. Must not be null or blank.</param>
    /// <param name="maxPartXmlBytes">The most decompressed bytes one XML entry may hold; at least 1.</param>
    /// <param name="maxPackageXmlBytes">The most decompressed bytes all XML entries may hold together; at least 1.</param>
    /// <param name="maxRewriteBytes">The rewrite budget, as for <see cref="Prepare(byte[], string, long, long, long)"/>; at least 1.</param>
    /// <param name="limits">The prolog budget and central-directory cap of the entry scan; each at least 1.</param>
    /// <returns>The prepared package, as for <see cref="Prepare(byte[], string)"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="package"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="documentNoun"/> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when any cap or limit is less than 1.</exception>
    /// <exception cref="InvalidDataException">
    ///     As for <see cref="Prepare(byte[], string)"/>, against the supplied caps; also when the prologs of the
    ///     package's entries use up <see cref="ScanLimits.PrologBudgetBytes"/> (the message is
    ///     <see cref="PrologBudgetMessage"/>), when the end-of-central-directory records declare more than
    ///     <see cref="MaxPackageEntries"/> entries, a central directory whose extent from the layout is larger
    ///     than <see cref="ScanLimits.CentralDirectoryCapBytes"/>, or a central directory that does not fit
    ///     before the record that follows it, and when a rewrite that only removes dangling
    ///     relationships would copy a package larger than <paramref name="maxRewriteBytes"/>.
    /// </exception>
    /// <remarks>
    ///     The implementation of every <c>Prepare</c> overload, described there; this one exists so unit tests
    ///     can prove the scan limits with small packages. Pure apart from allocation; thread-safe.
    /// </remarks>
    internal static PreparedPackage Prepare(
        byte[] package, string documentNoun, long maxPartXmlBytes, long maxPackageXmlBytes, long maxRewriteBytes, ScanLimits limits)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentNoun);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPartXmlBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPackageXmlBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRewriteBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limits.PrologBudgetBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limits.CentralDirectoryCapBytes, 1);

        // Inspect every Zip entry before anything parses one: a DTD or an oversized package is refused outright
        var scan = ScanEntries(package, maxPartXmlBytes, maxPackageXmlBytes, measureSizes: true, limits);
        ThrowIfScanRefuses(scan, documentNoun, maxPartXmlBytes, maxPackageXmlBytes, limits);

        // Survey the package read-only; a package that cannot even be opened is left to the SDK
        var survey = Survey(package, scan);
        ThrowIfSurveyRefuses(survey, documentNoun, maxPartXmlBytes);

        if (survey.SetAsideParts.Count == 0 && survey.DanglingRelationships.Count == 0)
        {
            return new PreparedPackage(package, package.Length, []);
        }

        // A rewrite that only removes relationships copies the whole package, so the package itself must fit the budget
        if (survey.SetAsideParts.Count == 0 && package.LongLength > maxRewriteBytes)
        {
            throw new InvalidDataException(DescribeRelationshipRewriteOverBudget(documentNoun, maxRewriteBytes));
        }

        // Empty each set-aside part, then remove each dangling relationship, all in one growing buffer; a
        // set-aside rewrite starts small and grows only with the bytes its budget admits, while a rewrite
        // that only removes relationships copies the original whole, so it starts at the original's size
        var capacity = survey.SetAsideParts.Count > 0 ? Math.Min(package.Length, InitialRewriteCapacity) : package.Length;
        using var working = new MemoryStream(capacity);
        var withinBudget = true;
        try
        {
            if (survey.SetAsideParts.Count > 0)
            {
                withinBudget = BlankParts(package, survey.SetAsideParts, maxRewriteBytes, working);
            }
            else
            {
                working.Write(package);
            }

            if (withinBudget && survey.DanglingRelationships.Count > 0)
            {
                RemoveRelationships(working, survey.DanglingRelationships);
            }
        }
#pragma warning disable CA1031 // A rewrite fault either refuses the package or restores the SDK's own behavior; neither hides it
        catch (Exception exception)
#pragma warning restore CA1031
        {
            // A part that must be set aside may never reach the SDK, so a failed rewrite refuses the package
            if (survey.SetAsideParts.Count > 0)
            {
                throw new InvalidDataException(DescribeFailedSetAside(survey.SetAsideParts, documentNoun, maxPartXmlBytes), exception);
            }

            // Only dangling relationships: hand on the original, so the SDK reports them as it always has
            return new PreparedPackage(package, package.Length, []);
        }

        // A rewrite that would decompress more than the budget refuses the package rather than hand on a part it must keep away
        if (!withinBudget)
        {
            throw new InvalidDataException(DescribeRewriteOverBudget(documentNoun, maxRewriteBytes));
        }

        var notes = new List<string>();
        foreach (var reason in new[] { SetAsideReason.Depth, SetAsideReason.Size })
        {
            var parts = survey.SetAsideParts.Where(part => part.Reason == reason).ToList();
            if (parts.Count > 0)
            {
                notes.Add(DescribeSetAsideParts(parts, reason, maxPartXmlBytes));
            }
        }

        if (survey.DanglingRelationships.Count > 0)
        {
            notes.Add(DescribeDanglingRelationships(survey.DanglingRelationships.Count));
        }

        // Hand the reader the working buffer itself, never a trimmed copy of it
        return new PreparedPackage(working.GetBuffer(), checked((int)working.Length), notes);
    }

    /// <summary>
    ///     Refuses a package any of whose XML entries declares a document type declaration (DTD), or
    ///     any of whose entries cannot be shown within <see cref="MaxPrologBytes"/> to be free of one.
    /// </summary>
    /// <param name="package">The package bytes. Must not be null.</param>
    /// <param name="documentNoun">The plain noun for the document in the message, such as <c>drawing</c>. Must not be null or blank.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="package"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="documentNoun"/> is blank.</exception>
    /// <exception cref="InvalidDataException">
    ///     Thrown, with <see cref="DtdRefusalMessage"/> as its message, when an XML entry declares a DTD,
    ///     or with <see cref="UndecidedPrologMessage"/> when an entry's first element does not begin
    ///     within <see cref="MaxPrologBytes"/>, or with <see cref="PrologBudgetMessage"/> when the prologs of all
    ///     its entries together run past <see cref="MaxPackagePrologBytes"/>; also when the container lists, or
    ///     its end-of-central-directory records declare, more than <see cref="MaxPackageEntries"/> entries, or
    ///     when its central directory, measured from the layout, is larger than
    ///     <see cref="MaxCentralDirectoryBytes"/> or does not fit before the record that follows it.
    /// </exception>
    /// <remarks>
    ///     For a reader that needs the DTD refusal without the rest of <see cref="Prepare(byte[], string)"/>:
    ///     the Visio reader, whose loaders are iterative, so nesting cannot exhaust the stack. Call it
    ///     before anything parses the package, so the refusal is decided up front. An entry the scan
    ///     cannot decide fails closed here exactly as it does in <see cref="Prepare(byte[], string)"/>. Pure.
    /// </remarks>
    public static void ThrowIfDtd(byte[] package, string documentNoun) => ThrowIfDtdWithin(package, documentNoun, ScanLimits.Default);

    /// <summary>
    ///     Refuses a package as <see cref="ThrowIfDtd(byte[], string)"/> does, within the supplied scan limits.
    /// </summary>
    /// <param name="package">The package bytes. Must not be null.</param>
    /// <param name="documentNoun">The plain noun for the document in the message. Must not be null or blank.</param>
    /// <param name="limits">The prolog budget and central-directory cap of the entry scan; each at least 1.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="package"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="documentNoun"/> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when either limit is less than 1.</exception>
    /// <exception cref="InvalidDataException">
    ///     As for <see cref="ThrowIfDtd(byte[], string)"/>; also with <see cref="PrologBudgetMessage"/> when the
    ///     prologs use up <see cref="ScanLimits.PrologBudgetBytes"/>, and when the central directory, measured
    ///     from the layout, exceeds <see cref="ScanLimits.CentralDirectoryCapBytes"/>.
    /// </exception>
    /// <remarks>Exists so unit tests can prove the scan limits with small packages. Pure.</remarks>
    internal static void ThrowIfDtdWithin(byte[] package, string documentNoun, ScanLimits limits)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentNoun);
        ArgumentOutOfRangeException.ThrowIfLessThan(limits.PrologBudgetBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limits.CentralDirectoryCapBytes, 1);
        var scan = ScanEntries(package, MaxPartXmlBytes, MaxPackageXmlBytes, measureSizes: false, limits);
        ThrowIfScanRefuses(scan, documentNoun, MaxPartXmlBytes, MaxPackageXmlBytes, limits);
    }

    /// <summary>
    ///     Decides whether any XML entry of a package carries a document type declaration (DTD).
    /// </summary>
    /// <param name="package">The package bytes. Must not be null.</param>
    /// <returns>
    ///     <see langword="true"/> when at least one entry of the Zip container is XML by its content and
    ///     declares a DTD before its first element; <see langword="false"/> otherwise, including when
    ///     the bytes are not a readable Zip container.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="package"/> is <see langword="null"/>.</exception>
    /// <remarks>
    ///     <para>
    ///         DocDown refuses every DTD, because a DTD can define entities that read other files or
    ///         expand without limit. The Zip container is read directly, so <c>[Content_Types].xml</c>,
    ///         the relationship entries, and parts no reader ever loads are covered as well as the parts
    ///         the readers use. Whether an entry is XML is decided by its content, never its name or
    ///         content type: after an optional UTF-8, UTF-16, or UTF-32 byte order mark (or the
    ///         byte pattern of a UTF-16 or UTF-32 <c>&lt;</c> without one) and whitespace, an XML entry
    ///         starts with <c>&lt;</c>.
    ///     </para>
    ///     <para>
    ///         Each XML entry's prolog is read as characters, skipping the XML declaration, processing
    ///         instructions, comments, and whitespace, up to its first element; a <c>&lt;!DOCTYPE</c>
    ///         met on the way is a DTD. No XML parser runs, so no DTD is ever processed, and an entity
    ///         the DTD defines can never expand. A prolog is read for at most
    ///         <see cref="MaxPrologBytes"/>; an entry still undecided there is not reported by this
    ///         method, but <see cref="ThrowIfDtd"/> and <see cref="Prepare(byte[], string)"/> refuse it.
    ///         Pure apart from allocation; thread-safe.
    ///     </para>
    /// </remarks>
    public static bool ContainsDtd(byte[] package)
    {
        ArgumentNullException.ThrowIfNull(package);
        return ScanEntries(package, MaxPartXmlBytes, MaxPackageXmlBytes, measureSizes: false, ScanLimits.Default).Finding
            == EntryScanFinding.Dtd;
    }

    /// <summary>
    ///     Composes the explanation for a document refused because it carries a DTD.
    /// </summary>
    /// <param name="documentNoun">
    ///     The plain noun for the document: <c>document</c>, <c>workbook</c>, <c>presentation</c>, or <c>drawing</c>.
    /// </param>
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
    ///     Composes the explanation for a document refused because a part's first element does not begin
    ///     within <see cref="MaxPrologBytes"/>.
    /// </summary>
    /// <param name="documentNoun">
    ///     The plain noun for the document: <c>document</c>, <c>workbook</c>, <c>presentation</c>, or <c>drawing</c>.
    /// </param>
    /// <returns>
    ///     The sentence "The {noun} has a part that starts with more than 1 MiB of whitespace, comments, or
    ///     declarations before its first element, so DocDown cannot confirm safely that it declares no DTD
    ///     and does not read this {noun}."
    /// </returns>
    /// <remarks>Names no part, because part names are text the document controls. Pure.</remarks>
    public static string UndecidedPrologMessage(string documentNoun) =>
        $"The {documentNoun} has a part that starts with more than {FormatBytes(MaxPrologBytes)} of whitespace, comments, "
        + $"or declarations before its first element, so DocDown cannot confirm safely that it declares no DTD "
        + $"and does not read this {documentNoun}.";

    /// <summary>
    ///     Composes the explanation for a document refused because the prologs of its parts together run
    ///     past the prolog budget.
    /// </summary>
    /// <param name="documentNoun">
    ///     The plain noun for the document: <c>document</c>, <c>workbook</c>, <c>presentation</c>, or <c>drawing</c>.
    /// </param>
    /// <param name="maxPackagePrologBytes">The prolog budget, named in the explanation; at least 1.</param>
    /// <returns>
    ///     A sentence such as "Reaching the first elements of the {noun}'s parts takes more than 128 MiB of
    ///     reading in total, so DocDown cannot confirm safely that it declares no DTD and does not read this
    ///     {noun}."
    /// </returns>
    /// <remarks>
    ///     Says what was charged, the bytes read before each part was decided, rather than calling it all
    ///     padding: the first read of every part counts in full even when the part is decided within it.
    ///     Names no part, because part names are text the document controls. Pure.
    /// </remarks>
    internal static string PrologBudgetMessage(string documentNoun, long maxPackagePrologBytes) =>
        $"Reaching the first elements of the {documentNoun}'s parts takes more than {FormatBytes(maxPackagePrologBytes)} "
        + $"of reading in total, so DocDown cannot confirm safely that it declares no DTD and does not read this "
        + $"{documentNoun}.";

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
    ///         DTDs are prohibited and no resolver is set. A package reaches this measurement only after
    ///         <see cref="ContainsDtd"/> has found no DTD, so a DTD here means the stream is not one of
    ///         the package's XML entries as written; it ends the measurement like any other fault. A part
    ///         that is not well-formed before the limit is reported as within it, because the SDK parses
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
            DtdProcessing = DtdProcessing.Prohibit,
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
    ///     Reads every entry of the Zip container, deciding which are XML, whether any declares a DTD,
    ///     and how large each XML entry decompresses.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <param name="maxPartXmlBytes">The per-entry cap; an XML entry is read no further than one byte past it.</param>
    /// <param name="maxPackageXmlBytes">The cap on all XML entries together; the scan stops once it is passed.</param>
    /// <param name="measureSizes">
    ///     Whether to read each XML entry to its end (or one byte past the cap) to count its size, or to
    ///     stop at its first element, which is all a DTD check needs.
    /// </param>
    /// <param name="limits">The prolog budget across all entries and the cap on the central directory's extent.</param>
    /// <returns>
    ///     What the scan found, with the normalized name of every entry that is XML by its content and
    ///     the name of every entry keyed by its normalized form; empty when the bytes are not a readable
    ///     Zip container, so the package reader reports that fault itself.
    /// </returns>
    /// <remarks>
    ///     Stops at the first DTD, at the first entry still undecided after
    ///     <see cref="MaxPrologBytes"/>, and at the first entry still undecided once the prologs read so far
    ///     have used up the prolog budget, all of which fail closed. Before the entries are even listed, the
    ///     end-of-central-directory records are read (see <see cref="TryReadDeclaredDirectory"/>): a
    ///     container declaring more than <see cref="MaxPackageEntries"/> entries, a central directory whose
    ///     extent, measured from the layout, is larger than the cap, or a declared directory that does not fit
    ///     before the record that follows it (no end-of-central-directory record found validates), is refused
    ///     without the directory being read into memory. A
    ///     container that declares fewer entries than its directory holds is bounded by the Zip reader
    ///     itself: .NET's <see cref="ZipArchive"/> stops listing and throws as soon as it has read one entry
    ///     more than declared, so it never lists more than the declared count plus one, and the scan leaves
    ///     the container to the package reader, which fails on it the same way. The count of the listed
    ///     entries is checked again as a backstop before any entry is opened. An entry with
    ///     neither compressed nor decompressed bytes is skipped without being opened, because there is
    ///     nothing in it for any reader to parse. One pair of scratch buffers, rented once, serves every
    ///     entry, so the scan's allocations do not grow with the number of entries. An entry that cannot
    ///     be decompressed contributes what was read before the fault: the package reader meets the same
    ///     fault at the same point, before it could parse anything further. Pure apart from allocation.
    /// </remarks>
    private static EntryScan ScanEntries(
        byte[] package, long maxPartXmlBytes, long maxPackageXmlBytes, bool measureSizes, ScanLimits limits)
    {
        var oversized = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var xmlEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entryNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var structureOversized = false;
        long total = 0;
        var prologBudget = limits.PrologBudgetBytes;

        // What the end-of-central-directory records declare refuses the package before the directory is listed
        if (TryReadDeclaredDirectory(package, out var declaredEntries, out var directoryBytes, out var layoutConsistent))
        {
            if (declaredEntries > MaxPackageEntries)
            {
                return new EntryScan(EntryScanFinding.TooManyEntries, oversized, xmlEntries, entryNames);
            }

            if (!layoutConsistent)
            {
                return new EntryScan(EntryScanFinding.CentralDirectoryMisplaced, oversized, xmlEntries, entryNames);
            }

            if (directoryBytes > limits.CentralDirectoryCapBytes)
            {
                return new EntryScan(EntryScanFinding.CentralDirectoryOversized, oversized, xmlEntries, entryNames);
            }
        }

        // One pair of scratch buffers serves every entry of the scan, so many entries cost no allocation each
        var buffer = ArrayPool<byte>.Shared.Rent(ReadBufferLength);
        var characters = ArrayPool<char>.Shared.Rent(MaxCharactersPerRead);
        try
        {
            using var stream = new MemoryStream(package, writable: false);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

            // Backstop: an absurd number of listed entries refuses the package before any of them is opened
            if (archive.Entries.Count > MaxPackageEntries)
            {
                return new EntryScan(EntryScanFinding.TooManyEntries, oversized, xmlEntries, entryNames);
            }

            foreach (var entry in archive.Entries)
            {
                entryNames.TryAdd(NormalizePartName(entry.FullName), entry.FullName);

                // An entry with no data at all, compressed or not, holds nothing to read in any runtime
                if (entry.Length == 0 && entry.CompressedLength == 0)
                {
                    continue;
                }

                var (kind, bytes) = InspectEntry(entry, maxPartXmlBytes, measureSizes, buffer, characters, ref prologBudget);
                switch (kind)
                {
                    case EntryKind.XmlWithDtd:
                        return new EntryScan(EntryScanFinding.Dtd, oversized, xmlEntries, entryNames);
                    case EntryKind.Undecided:
                        return new EntryScan(EntryScanFinding.UndecidedProlog, oversized, xmlEntries, entryNames);
                    case EntryKind.PrologBudgetExhausted:
                        return new EntryScan(EntryScanFinding.PrologBudgetExhausted, oversized, xmlEntries, entryNames);
                    case EntryKind.NotXml:
                        continue;
                    default:
                        xmlEntries.Add(NormalizePartName(entry.FullName));
                        break;
                }

                if (!measureSizes)
                {
                    continue;
                }

                // Count every XML entry, oversized ones at one byte past the cap, so the scan itself stays bounded
                total += bytes;
                if (total > maxPackageXmlBytes)
                {
                    return new EntryScan(EntryScanFinding.PackageOversized, oversized, xmlEntries, entryNames);
                }

                if (bytes > maxPartXmlBytes)
                {
                    if (IsPackageStructureEntry(entry.FullName))
                    {
                        structureOversized = true;
                    }
                    else
                    {
                        oversized.Add(NormalizePartName(entry.FullName));
                    }
                }
            }
        }
#pragma warning disable CA1031 // A container that cannot be read is left to the package reader, which reports the same fault
        catch (Exception)
#pragma warning restore CA1031
        {
            return new EntryScan(EntryScanFinding.None, new HashSet<string>(), new HashSet<string>(), new Dictionary<string, string>());
        }
        finally
        {
            ArrayPool<char>.Shared.Return(characters);
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return new EntryScan(
            structureOversized ? EntryScanFinding.StructureOversized : EntryScanFinding.None, oversized, xmlEntries, entryNames);
    }

    /// <summary>
    ///     Throws the refusal the entry scan calls for, if any.
    /// </summary>
    /// <param name="scan">The entry scan.</param>
    /// <param name="documentNoun">The plain noun for the document.</param>
    /// <param name="maxPartXmlBytes">The per-entry cap, for the message.</param>
    /// <param name="maxPackageXmlBytes">The package cap, for the message.</param>
    /// <param name="limits">The scan limits, for the messages.</param>
    /// <exception cref="InvalidDataException">
    ///     Thrown when a DTD was found, an entry's prolog was undecided at <see cref="MaxPrologBytes"/>,
    ///     the prologs used up the prolog budget, the package is oversized, a structure entry is, the
    ///     container lists or declares more than <see cref="MaxPackageEntries"/> entries, its central directory,
    ///     measured from the layout, is beyond the cap, or its declared directory does not fit before the
    ///     record that follows it.
    /// </exception>
    /// <remarks>Each scan records at most one finding, and a DTD is recorded the moment it is met, so its explanation is given whenever one was found. Pure.</remarks>
    private static void ThrowIfScanRefuses(
        EntryScan scan, string documentNoun, long maxPartXmlBytes, long maxPackageXmlBytes, ScanLimits limits)
    {
        switch (scan.Finding)
        {
            case EntryScanFinding.Dtd:
                throw new InvalidDataException(DtdRefusalMessage(documentNoun));
            case EntryScanFinding.UndecidedProlog:
                throw new InvalidDataException(UndecidedPrologMessage(documentNoun));
            case EntryScanFinding.PackageOversized:
                throw new InvalidDataException(
                    $"The {documentNoun}'s XML decompresses to more than {FormatBytes(maxPackageXmlBytes)} in total, beyond "
                    + $"what DocDown reads safely, so the {documentNoun} cannot be read.");
            case EntryScanFinding.StructureOversized:
                throw new InvalidDataException(
                    $"The {documentNoun}'s package structure (its content types or relationships) decompresses to more than "
                    + $"{FormatBytes(maxPartXmlBytes)} of XML, beyond what DocDown reads safely, so the {documentNoun} cannot be read.");
            case EntryScanFinding.TooManyEntries:
                throw new InvalidDataException(
                    $"The {documentNoun}'s package declares more than "
                    + $"{MaxPackageEntries.ToString("N0", CultureInfo.InvariantCulture)} entries, beyond what DocDown reads "
                    + $"safely, so the {documentNoun} cannot be read.");
            case EntryScanFinding.PrologBudgetExhausted:
                throw new InvalidDataException(PrologBudgetMessage(documentNoun, limits.PrologBudgetBytes));
            case EntryScanFinding.CentralDirectoryOversized:
                throw new InvalidDataException(
                    $"The {documentNoun}'s package has a list of entries (its central directory) larger than "
                    + $"{FormatBytes(limits.CentralDirectoryCapBytes)}, beyond what DocDown reads safely, so the "
                    + $"{documentNoun} cannot be read.");
            case EntryScanFinding.CentralDirectoryMisplaced:
                throw new InvalidDataException(
                    $"The {documentNoun}'s package declares a list of entries (its central directory) that does not fit "
                    + $"before the record that ends it, so DocDown cannot confirm safely how large that list is and does "
                    + $"not read this {documentNoun}.");
            default:
                return;
        }
    }

    /// <summary>
    ///     Throws the refusal the package survey calls for, if any.
    /// </summary>
    /// <param name="survey">The package survey.</param>
    /// <param name="documentNoun">The plain noun for the document.</param>
    /// <param name="maxPartXmlBytes">The per-entry cap, for the message.</param>
    /// <exception cref="InvalidDataException">
    ///     Thrown when the main part is too deep or oversized, a worksheet is oversized, or an oversized
    ///     part's root element cannot be read within <see cref="MaxRootProbeBytes"/>.
    /// </exception>
    /// <remarks>Pure.</remarks>
    private static void ThrowIfSurveyRefuses(PackageSurvey survey, string documentNoun, long maxPartXmlBytes)
    {
        switch (survey.Refusal)
        {
            case SurveyRefusal.OversizedPartRootUnreadable:
                throw new InvalidDataException(
                    $"The {documentNoun} has a part whose XML decompresses to more than {FormatBytes(maxPartXmlBytes)} and "
                    + $"whose root element DocDown cannot read within its first {FormatBytes(MaxRootProbeBytes)}, so DocDown "
                    + $"can neither set the part aside nor read it safely, and the {documentNoun} cannot be read.");
            case SurveyRefusal.MainPartTooDeep:
                throw new InvalidDataException(
                    $"The {documentNoun}'s main part nests its XML more than {FormatLimit()} levels deep, beyond what "
                    + $"DocDown reads safely, so the {documentNoun} cannot be read.");
            case SurveyRefusal.MainPartOversized:
                throw new InvalidDataException(
                    $"The {documentNoun}'s main part decompresses to more than {FormatBytes(maxPartXmlBytes)} of XML, "
                    + $"beyond what DocDown reads safely, so the {documentNoun} cannot be read.");
            case SurveyRefusal.WorksheetOversized:
                throw new InvalidDataException(
                    $"A worksheet of the {documentNoun} decompresses to more than {FormatBytes(maxPartXmlBytes)} of XML, "
                    + $"beyond what DocDown reads safely, so the {documentNoun} cannot be read.");
            default:
                return;
        }
    }

    /// <summary>
    ///     Reads one Zip entry far enough to tell whether it is XML and declares a DTD, and when asked,
    ///     to count its decompressed size.
    /// </summary>
    /// <param name="entry">The entry to read.</param>
    /// <param name="maxPartXmlBytes">The per-entry cap; reading stops one byte past it.</param>
    /// <param name="measureSize">Whether to read an XML entry on to its end, or the cap, to count its size.</param>
    /// <param name="buffer">The scan's scratch buffer for decompressed bytes; at least <see cref="ReadBufferLength"/> long.</param>
    /// <param name="characters">The scan's scratch buffer for decoded characters; at least <see cref="MaxCharactersPerRead"/> long.</param>
    /// <param name="prologBudget">
    ///     The prolog bytes the scan may still read across all entries; every byte read before this entry is
    ///     decided is subtracted from it.
    /// </param>
    /// <returns>
    ///     What the entry is, and the decompressed bytes read from it: its full size when it is XML,
    ///     <paramref name="measureSize"/> is set, and it is within the cap; more than the cap when it is
    ///     larger; otherwise only what was read to decide. <see cref="EntryKind.Undecided"/> when the
    ///     first <see cref="MaxPrologBytes"/> did not decide it, and <see cref="EntryKind.PrologBudgetExhausted"/>
    ///     when <paramref name="prologBudget"/> ran out first.
    /// </returns>
    /// <remarks>
    ///     The first read takes at most <see cref="PrologFirstReadBytes"/>, which decides an ordinary entry, and
    ///     never more than <paramref name="prologBudget"/> still allows; when fewer than
    ///     <see cref="EncodingProbeBytes"/> remain, too few to tell the entry's encoding, the entry is reported
    ///     as over the budget without being read. An undecided entry is read on in blocks for at most
    ///     <see cref="MaxPrologBytes"/> in all, the last read cut short so the bound is exact, and never past what
    ///     <paramref name="prologBudget"/> still allows, so the total prolog work of a package is bounded however
    ///     many entries it lists. An entry still undecided there is reported as undecided rather than guessed at,
    ///     so the caller can fail closed. An entry that faults while decompressing is reported as far as
    ///     it was read: an XML verdict reached before the fault stands, otherwise the entry is not XML.
    ///     The scratch buffers belong to the caller and are reused from entry to entry; only the first
    ///     <see cref="ReadBufferLength"/> bytes of <paramref name="buffer"/> are used, so a larger rented
    ///     array reads no more at a time. Side effect: decompresses the entry and overwrites the buffers.
    /// </remarks>
    private static (EntryKind Kind, long Bytes) InspectEntry(
        ZipArchiveEntry entry, long maxPartXmlBytes, bool measureSize, byte[] buffer, char[] characters, ref long prologBudget)
    {
        var scanner = new PrologScanner();
        long bytes = 0;
        try
        {
            using var stream = entry.Open();
            var block = buffer.AsMemory(0, ReadBufferLength);

            // Decide the encoding from the first bytes, as an XML parser does, then read the prolog as characters;
            // the first read is small, because an ordinary prolog is decided within it, and never more than the
            // package's prologs may still read together
            if (prologBudget < EncodingProbeBytes)
            {
                return (EntryKind.PrologBudgetExhausted, bytes);
            }

            var firstLength = (int)Math.Min(PrologFirstReadBytes, prologBudget);
            var read = stream.ReadAtLeast(buffer.AsSpan(0, firstLength), EncodingProbeBytes, throwOnEndOfStream: false);
            bytes = read;
            prologBudget -= read;
            var (encoding, preamble) = DetectEncoding(buffer.AsSpan(0, read));
            var decoder = encoding.GetDecoder();
            var decided = Feed(scanner, decoder, buffer, preamble, read - preamble, characters);
            while (!decided && bytes < MaxPrologBytes)
            {
                // The package's prologs together may read no more than the budget
                if (prologBudget <= 0)
                {
                    return (EntryKind.PrologBudgetExhausted, bytes);
                }

                var length = (int)Math.Min(ReadBufferLength, Math.Min(MaxPrologBytes - bytes, prologBudget));
                if ((read = stream.Read(buffer, 0, length)) <= 0)
                {
                    break;
                }

                bytes += read;
                prologBudget -= read;
                decided = Feed(scanner, decoder, buffer, 0, read, characters);
            }

            // Still undecided at the bound: fail closed rather than guess the entry is not XML
            if (!decided && bytes >= MaxPrologBytes)
            {
                return (EntryKind.Undecided, bytes);
            }

            var kind = scanner.Verdict;
            if (kind != EntryKind.Xml || !measureSize)
            {
                return (kind, bytes);
            }

            // Count the rest of an XML entry, stopping one byte past the cap
            while (bytes <= maxPartXmlBytes && (read = stream.Read(block.Span)) > 0)
            {
                bytes += read;
            }

            return (kind, bytes);
        }
#pragma warning disable CA1031 // A damaged entry is left to the package reader, which meets the same fault at the same point
        catch (Exception)
#pragma warning restore CA1031
        {
            return (scanner.Verdict, bytes);
        }
    }

    /// <summary>
    ///     Decodes a block of bytes and hands the characters to the prolog scanner until it decides.
    /// </summary>
    /// <param name="scanner">The scanner for the entry.</param>
    /// <param name="decoder">The entry's decoder, which carries a partial character across blocks.</param>
    /// <param name="bytes">The block's buffer.</param>
    /// <param name="index">The first byte of the block to decode.</param>
    /// <param name="count">The number of bytes to decode.</param>
    /// <param name="characters">A buffer large enough for the block's characters.</param>
    /// <returns><see langword="true"/> once the scanner has decided what the entry is.</returns>
    /// <remarks>Side effect: advances the scanner and the decoder.</remarks>
    private static bool Feed(PrologScanner scanner, Decoder decoder, byte[] bytes, int index, int count, char[] characters)
    {
        var length = decoder.GetChars(bytes, index, count, characters, 0);
        for (var position = 0; position < length; position++)
        {
            if (scanner.Push(characters[position]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Decides an entry's text encoding from its first bytes, as an XML parser does.
    /// </summary>
    /// <param name="start">Up to the first four bytes of the entry.</param>
    /// <returns>The encoding to decode with, and the length of the byte order mark to skip.</returns>
    /// <remarks>
    ///     A UTF-8, UTF-16, or UTF-32 byte order mark names the encoding, as does the byte pattern of a
    ///     UTF-16 or UTF-32 <c>&lt;</c> without one. Anything else is read as UTF-8, which keeps the
    ///     ASCII markup of every ASCII-compatible encoding intact. Pure.
    /// </remarks>
    private static (Encoding Encoding, int Preamble) DetectEncoding(ReadOnlySpan<byte> start) => start switch
    {
        [0xEF, 0xBB, 0xBF, ..] => (Utf8, 3),
        [0x00, 0x00, 0xFE, 0xFF, ..] => (Utf32BigEndian, 4),
        [0xFF, 0xFE, 0x00, 0x00, ..] => (Utf32LittleEndian, 4),
        [0xFE, 0xFF, ..] => (Utf16BigEndian, 2),
        [0xFF, 0xFE, ..] => (Utf16LittleEndian, 2),
        [0x3C, 0x00, 0x00, 0x00, ..] => (Utf32LittleEndian, 0),
        [0x00, 0x00, 0x00, 0x3C, ..] => (Utf32BigEndian, 0),
        [0x3C, 0x00, ..] => (Utf16LittleEndian, 0),
        [0x00, 0x3C, ..] => (Utf16BigEndian, 0),
        _ => (Utf8, 0)
    };

    /// <summary>
    ///     Decides whether a Zip entry is part of the package's structure rather than a part.
    /// </summary>
    /// <param name="entryName">The entry's name in the Zip container.</param>
    /// <returns>
    ///     <see langword="true"/> for the content types entry and every relationship entry, which the
    ///     package reader parses itself and which cannot be set aside.
    /// </returns>
    /// <remarks>Pure.</remarks>
    private static bool IsPackageStructureEntry(string entryName) =>
        string.Equals(entryName, ContentTypesEntry, StringComparison.OrdinalIgnoreCase)
        || entryName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    ///     Normalizes a Zip entry name or a part URI to one comparable form.
    /// </summary>
    /// <param name="name">The entry name, or the part URI's original string.</param>
    /// <returns>The name without a leading slash and with escapes decoded.</returns>
    /// <remarks>
    ///     A part's URI is its Zip entry name with a leading slash, and either may be written escaped,
    ///     so both are reduced to the same form before they are compared, case-insensitively. Pure.
    /// </remarks>
    private static string NormalizePartName(string name) => Uri.UnescapeDataString(name.TrimStart('/'));

    /// <summary>
    ///     Opens a package read-only, lists the parts to set aside (too deep, or oversized by the entry
    ///     scan), and lists its relationships that point to parts the package does not contain.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <param name="scan">
    ///     The entry scan, naming the XML entries larger than the per-part cap, every entry that is XML by
    ///     its content, and every entry's name.
    /// </param>
    /// <returns>
    ///     What the rewrite must change, or the refusal the survey found: a too-deep or oversized main
    ///     part, an oversized worksheet, or an oversized part whose root cannot be read; empty when
    ///     there is nothing to change or the package cannot be opened.
    /// </returns>
    /// <remarks>
    ///     Every part the entry scan classified as XML by its content is measured, not only those a
    ///     reader is known to load, so no audit of the SDK's access points can miss one; the scan is the
    ///     single source of that classification, and it has already refused any entry it could not
    ///     classify within <see cref="MaxPrologBytes"/>. A part the scan never saw as an entry of its own
    ///     is measured too, so it fails closed.
    ///     Relationship parts are not measured: the package reader parses them itself with a streaming
    ///     reader, and the entry scan has already capped their size. An oversized secondary part is set
    ///     aside only when its root element can be read within <see cref="MaxRootProbeBytes"/>;
    ///     otherwise the survey refuses the package, because the part can neither be blanked nor be
    ///     handed to the SDK. A fault while opening the package
    ///     or listing its parts leaves the package to the SDK, which opens and lists it the same way and
    ///     meets the same fault. A fault in one part, or in one part's relationships, never stops the
    ///     others being surveyed (see <see cref="MeasurePart"/> and
    ///     <see cref="CollectDanglingRelationships"/>), so a damaged secondary part cannot hide a deep
    ///     main part. Pure.
    /// </remarks>
    private static PackageSurvey Survey(byte[] package, EntryScan scan)
    {
        var setAside = new List<SetAsidePart>();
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
                var isMainPart = mainPartUri is not null && PackUriHelper.ComparePartUri(part.Uri, mainPartUri) == 0;
                var role = RoleOf(part.ContentType);
                var name = NormalizePartName(part.Uri.OriginalString);
                var entryName = scan.EntryNames.GetValueOrDefault(name);

                // An oversized part is set aside by size, unless it is the main part or a worksheet
                if (scan.OversizedEntries.Contains(name))
                {
                    if (isMainPart)
                    {
                        return PackageSurvey.Refused(SurveyRefusal.MainPartOversized);
                    }

                    if (role == WorksheetRole)
                    {
                        return PackageSurvey.Refused(SurveyRefusal.WorksheetOversized);
                    }

                    if (ReadRoot(part) is not { } oversizedRoot)
                    {
                        return PackageSurvey.Refused(SurveyRefusal.OversizedPartRootUnreadable);
                    }

                    setAside.Add(new SetAsidePart(entryName, role, oversizedRoot, SetAsideReason.Size));
                    continue;
                }

                // Every part the entry scan classified as XML is measured; so is one it never saw, to fail closed
                var isXml = entryName is null || scan.XmlEntries.Contains(name);
                if (!isXml || !MeasurePart(part, out var root) || root is null)
                {
                    continue;
                }

                if (isMainPart)
                {
                    return PackageSurvey.Refused(SurveyRefusal.MainPartTooDeep);
                }

                setAside.Add(new SetAsidePart(entryName, role, root, SetAsideReason.Depth));
            }
        }
#pragma warning disable CA1031 // A package the guard cannot open or survey is left to the SDK, which reports the same fault
        catch (Exception)
#pragma warning restore CA1031
        {
            return new PackageSurvey(SurveyRefusal.None, [], []);
        }

        return new PackageSurvey(SurveyRefusal.None, setAside, dangling);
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
    ///     Measures one part the entry scan classified as XML, treating a part whose content cannot be
    ///     read as within the limit.
    /// </summary>
    /// <param name="part">The part to measure.</param>
    /// <param name="root">The part's root element name, or <see langword="null"/> when none was read.</param>
    /// <returns><see langword="true"/> when the part nests beyond <see cref="MaxElementDepth"/>.</returns>
    /// <remarks>
    ///     The caller decides from the entry scan's classification whether the part is XML, so leading
    ///     whitespace of any length up to <see cref="MaxPrologBytes"/> cannot hide a part from this
    ///     measurement. A part whose stream cannot be
    ///     opened or decompressed is left to the SDK: the SDK reads the same bytes in the same order, so
    ///     it fails at the same point, before it could reach any nesting the measurement did not see.
    ///     Side effect: reads the part's stream.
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
    ///     Reads the name of a part's root element without reading the rest of the part.
    /// </summary>
    /// <param name="part">The part to read.</param>
    /// <returns>
    ///     The root element's name, or <see langword="null"/> when no root element is read within the
    ///     first <see cref="MaxRootProbeBytes"/> of the part, or reading it fails for any reason.
    /// </returns>
    /// <remarks>
    ///     Used for an oversized part, whose empty replacement keeps its root's name. Only the first
    ///     <see cref="MaxRootProbeBytes"/> of the part are decompressed, into a buffer the probe then
    ///     parses, so neither a long comment before the root nor the part's size can make the probe
    ///     read more. DTDs are prohibited and no resolver is set. A <see langword="null"/> result refuses
    ///     the package (see <see cref="Survey"/>), so every way the probe can fail is a safe one. Side
    ///     effect: reads the start of the part's stream.
    /// </remarks>
    private static XmlQualifiedRoot? ReadRoot(PackagePart part)
    {
        try
        {
            // Decompress no more than the probe's bound, then parse only that
            var prefix = new byte[MaxRootProbeBytes];
            int length;
            using (var partStream = part.GetStream(FileMode.Open, FileAccess.Read))
            {
                length = partStream.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
            }

            using var probe = new MemoryStream(prefix, 0, length, writable: false);
            using var reader = XmlReader.Create(
                probe,
                new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    IgnoreComments = true,
                    IgnoreProcessingInstructions = true
                });
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    return new XmlQualifiedRoot(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                }
            }
        }
#pragma warning disable CA1031 // A root that cannot be read refuses the package, so any fault here fails closed
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }

        return null;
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
    ///     Writes, into <paramref name="output"/>, a copy of the package in which each set-aside part
    ///     holds only an empty root element, provided the entries it keeps decompress to no more than
    ///     <paramref name="maxRewriteBytes"/>.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <param name="setAside">The parts to replace; each must name its Zip entry.</param>
    /// <param name="maxRewriteBytes">
    ///     The most decompressed bytes the kept entries, binary entries included, may hold together.
    /// </param>
    /// <param name="output">The empty, expandable stream the copy is written to; left open.</param>
    /// <returns>
    ///     <see langword="true"/> when the copy was written within the budget; <see langword="false"/>
    ///     when the kept entries declare, or turn out while streaming to hold, more than
    ///     <paramref name="maxRewriteBytes"/>, in which case <paramref name="output"/> holds no usable copy.
    /// </returns>
    /// <exception cref="InvalidOperationException">Thrown when a set-aside part's Zip entry is not known.</exception>
    /// <exception cref="InvalidDataException">
    ///     Thrown when a kept entry's compressed data is larger than its declared size allows, or it
    ///     decompresses to more than it declares.
    /// </exception>
    /// <remarks>
    ///     <para>
    ///         The copy is written entry by entry at the Zip level, streaming every kept entry from the
    ///         original and writing each set-aside entry afresh, so a set-aside part is never
    ///         decompressed: the package reader's update mode would load a whole entry into memory
    ///         before replacing it, which is exactly what an oversized part must not cost.
    ///     </para>
    ///     <para>
    ///         Every kept entry is decompressed and compressed again, binary entries (images, embedded
    ///         files) included, so the rewrite's cost follows the decompressed size of what it keeps,
    ///         which a small, highly compressible entry can make enormous. The budget therefore bounds
    ///         it twice: the sizes the entries declare are summed before anything is written, and the
    ///         bytes actually decompressed are counted while streaming, because a declared size can lie.
    ///         How a runtime reads an entry whose declared size is false differs between .NET versions,
    ///         so the guard does not rely on it: an entry whose compressed data is larger than its
    ///         declared size allows (<see cref="IsDeclaredLengthPlausible"/>) fails the rewrite before
    ///         anything is written, and an entry whose bytes counted while streaming pass its declared
    ///         size fails it as soon as they do; a failed rewrite refuses the package. Entries are
    ///         compressed again at <see cref="CompressionLevel.Fastest"/>: the copy lives only in memory
    ///         for the SDK to read, so speed matters more than its size. One scratch buffer, rented once,
    ///         serves every entry.
    ///     </para>
    ///     <para>
    ///         The empty root keeps the original root's prefix, local name, and namespace, so the SDK
    ///         still recognizes the part's type and simply finds nothing in it, which every reader
    ///         already handles as an empty header, sheet, or slide. Exceptions propagate to
    ///         <see cref="Prepare(byte[], string, long, long, long)"/>, which decides what a failed
    ///         rewrite means. Side effect: writes to <paramref name="output"/>; otherwise pure apart from
    ///         allocation.
    ///     </para>
    /// </remarks>
    private static bool BlankParts(byte[] package, IReadOnlyList<SetAsidePart> setAside, long maxRewriteBytes, Stream output)
    {
        var blanks = new Dictionary<string, XmlQualifiedRoot>(StringComparer.Ordinal);
        foreach (var part in setAside)
        {
            blanks[part.EntryName ?? throw new InvalidOperationException("A set-aside part has no known Zip entry.")] = part.Root;
        }

        using var source = new ZipArchive(new MemoryStream(package, writable: false), ZipArchiveMode.Read);

        // Refuse up front when a kept entry's declared size cannot be true, or the kept entries already declare more than the budget
        var remaining = maxRewriteBytes;
        foreach (var entry in source.Entries.Where(entry => !blanks.ContainsKey(entry.FullName)))
        {
            if (!IsDeclaredLengthPlausible(entry))
            {
                throw new InvalidDataException("A kept Zip entry declares a decompressed size smaller than its compressed data.");
            }

            if (entry.Length > remaining)
            {
                return false;
            }

            remaining -= entry.Length;
        }

        // Stream the kept entries, counting the bytes actually decompressed against each declared size and the budget,
        // so neither depends on how the runtime reads an entry whose declared size is false
        remaining = maxRewriteBytes;
        var buffer = ArrayPool<byte>.Shared.Rent(ReadBufferLength);
        try
        {
            using var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
            foreach (var entry in source.Entries)
            {
                var copy = target.CreateEntry(entry.FullName, CompressionLevel.Fastest);
                copy.LastWriteTime = entry.LastWriteTime;
                using var writer = copy.Open();
                if (blanks.TryGetValue(entry.FullName, out var root))
                {
                    WriteEmptyRoot(writer, root);
                    continue;
                }

                using var reader = entry.Open();
                long entryBytes = 0;
                int read;
                while ((read = reader.Read(buffer, 0, ReadBufferLength)) > 0)
                {
                    entryBytes += read;
                    if (entryBytes > entry.Length)
                    {
                        throw new InvalidDataException("A kept Zip entry decompresses to more than the size it declares.");
                    }

                    if (read > remaining)
                    {
                        return false;
                    }

                    remaining -= read;
                    writer.Write(buffer, 0, read);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return true;
    }

    /// <summary>
    ///     Decides whether the decompressed size a Zip entry declares can be true, given the size of its
    ///     compressed data.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <returns>
    ///     <see langword="true"/> when its compressed size is at most its declared size, plus a
    ///     thousandth of it, plus <see cref="CompressionOverheadAllowance"/>; <see langword="false"/>
    ///     when its compressed data is larger than any honest entry of that declared size could take.
    /// </returns>
    /// <remarks>
    ///     <para>
    ///         Both sizes come from the container's own records, so the check gives the same answer on
    ///         every runtime. It is what keeps the rewrite's refusal of a false declaration independent of
    ///         the runtime: .NET runtimes differ in how they read a stored entry that declares less than
    ///         it holds (some read to its compressed length, some stop at the declared size, some fault),
    ///         but a stored entry's compressed data is its content, so a declaration far below it is
    ///         caught here on all of them before anything is decompressed.
    ///     </para>
    ///     <para>
    ///         A compressed entry that declares less than it decompresses to without being larger than
    ///         this bound is caught while streaming instead, by counting the bytes actually decompressed
    ///         against the declaration; a runtime that stops at the declared size hands on no more than
    ///         was declared and budgeted. Pure.
    ///     </para>
    /// </remarks>
    private static bool IsDeclaredLengthPlausible(ZipArchiveEntry entry) =>
        entry.CompressedLength <= entry.Length + (entry.Length / 1024) + CompressionOverheadAllowance;

    /// <summary>
    ///     Writes an XML document holding only an empty root element of the given name.
    /// </summary>
    /// <param name="stream">The stream to write to; left open.</param>
    /// <param name="root">The root element's prefix, local name, and namespace.</param>
    /// <remarks>UTF-8 without a byte order mark, declared standalone. Side effect: writes to <paramref name="stream"/>.</remarks>
    private static void WriteEmptyRoot(Stream stream, XmlQualifiedRoot root)
    {
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false });
        writer.WriteStartDocument(standalone: true);
        writer.WriteStartElement(root.Prefix, root.LocalName, root.NamespaceUri);
        writer.WriteEndElement();
        writer.WriteEndDocument();
    }

    /// <summary>
    ///     Removes each dangling relationship from the package held in <paramref name="working"/>, in place.
    /// </summary>
    /// <param name="working">
    ///     An expandable, writable stream holding the whole package; the package reader rewrites it in place.
    /// </param>
    /// <param name="dangling">The relationships to remove.</param>
    /// <remarks>
    ///     Uses the package reader's own relationship editing, which rewrites only the small relationship
    ///     entries it changes; entries it does not open are carried over in their compressed form. A
    ///     removed relationship leaves any reference to its id undeclared, which every reader already
    ///     skips. Editing the working stream in place, rather than a copy of it, keeps a single package
    ///     buffer alive. Exceptions propagate to <see cref="Prepare(byte[], string, long, long, long)"/>,
    ///     which decides what a failed rewrite means. Side effect: rewrites <paramref name="working"/>.
    /// </remarks>
    private static void RemoveRelationships(MemoryStream working, IReadOnlyList<DanglingRelationship> dangling)
    {
        working.Position = 0;
        using var writable = Package.Open(working, FileMode.Open, FileAccess.ReadWrite);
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
    ///     Composes the one note that reports every part set aside for one reason.
    /// </summary>
    /// <param name="parts">The parts set aside for <paramref name="reason"/>; at least one.</param>
    /// <param name="reason">Why they were set aside.</param>
    /// <param name="maxPartXmlBytes">The per-part cap, named when the reason is size.</param>
    /// <returns>
    ///     A sentence such as "2 header parts and 1 other part were not read because their XML nests
    ///     more than 256 levels deep, beyond what DocDown reads safely." or "1 comments part was not
    ///     read because its XML decompresses to more than 256 MiB, beyond what DocDown reads safely."
    /// </returns>
    /// <remarks>
    ///     Roles are listed in the fixed order of <see cref="PartRoles"/>, with other parts last, so the
    ///     note is deterministic whatever the package order. Pure.
    /// </remarks>
    private static string DescribeSetAsideParts(IReadOnlyList<SetAsidePart> parts, SetAsideReason reason, long maxPartXmlBytes)
    {
        // Count the parts of each role, in the table's order with other parts last
        var order = PartRoles.Select(entry => entry.Role).Append(OtherRole).Distinct().ToList();
        var groups = parts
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

        var single = parts.Count == 1;
        var cause = reason == SetAsideReason.Depth
            ? $"nests more than {FormatLimit()} levels deep"
            : $"decompresses to more than {FormatBytes(maxPartXmlBytes)}";
        return $"{subject} {(single ? "was" : "were")} not read because {(single ? "its" : "their")} XML {cause}, "
            + "beyond what DocDown reads safely.";
    }

    /// <summary>
    ///     Composes the explanation for a package refused because a part that must be set aside could not be.
    /// </summary>
    /// <param name="parts">The parts that were to be set aside; at least one.</param>
    /// <param name="documentNoun">The plain noun for the document.</param>
    /// <param name="maxPartXmlBytes">The per-part cap, named when no part was too deep.</param>
    /// <returns>The explanation, naming the nesting limit when any part was too deep, otherwise the size cap.</returns>
    /// <remarks>Pure.</remarks>
    private static string DescribeFailedSetAside(IReadOnlyList<SetAsidePart> parts, string documentNoun, long maxPartXmlBytes) =>
        parts.Any(part => part.Reason == SetAsideReason.Depth)
            ? $"The {documentNoun} nests its XML more than {FormatLimit()} levels deep in a part DocDown could "
                + $"not set aside, beyond what DocDown reads safely, so the {documentNoun} cannot be read."
            : $"The {documentNoun} has a part whose XML decompresses to more than {FormatBytes(maxPartXmlBytes)} that "
                + $"DocDown could not set aside, beyond what DocDown reads safely, so the {documentNoun} cannot be read.";

    /// <summary>
    ///     Composes the explanation for a package refused because setting a part aside would decompress
    ///     more than the rewrite budget.
    /// </summary>
    /// <param name="documentNoun">The plain noun for the document.</param>
    /// <param name="maxRewriteBytes">The rewrite budget, named in the explanation.</param>
    /// <returns>
    ///     A sentence such as "The document has a part DocDown must set aside, but the rest of the
    ///     document decompresses to more than 1 GiB, beyond what DocDown rewrites safely, so the document
    ///     cannot be read."
    /// </returns>
    /// <remarks>Names no part, because part names are text the document controls. Pure.</remarks>
    private static string DescribeRewriteOverBudget(string documentNoun, long maxRewriteBytes) =>
        $"The {documentNoun} has a part DocDown must set aside, but the rest of the {documentNoun} decompresses to more "
        + $"than {FormatBytes(maxRewriteBytes)}, beyond what DocDown rewrites safely, so the {documentNoun} cannot be read.";

    /// <summary>
    ///     Composes the explanation for a package refused because removing its dangling relationships would
    ///     copy a package larger than the rewrite budget.
    /// </summary>
    /// <param name="documentNoun">The plain noun for the document.</param>
    /// <param name="maxRewriteBytes">The rewrite budget, named in the explanation.</param>
    /// <returns>
    ///     A sentence such as "The document has relationships to missing parts that DocDown must remove, but
    ///     the document is larger than 1 GiB, beyond what DocDown rewrites safely, so the document cannot be
    ///     read."
    /// </returns>
    /// <remarks>Names no part, because part names are text the document controls. Pure.</remarks>
    private static string DescribeRelationshipRewriteOverBudget(string documentNoun, long maxRewriteBytes) =>
        $"The {documentNoun} has relationships to missing parts that DocDown must remove, but the {documentNoun} is "
        + $"larger than {FormatBytes(maxRewriteBytes)}, beyond what DocDown rewrites safely, so the {documentNoun} "
        + "cannot be read.";

    /// <summary>
    ///     Reads the entry count a Zip container declares and measures its central directory from the layout,
    ///     from its end-of-central-directory record and, when present, its Zip64 record, without listing any entry.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <param name="entryCount">
    ///     The larger of the total entry counts declared by the record that validates and by the record the Zip
    ///     reader takes; 0 when no record was found.
    /// </param>
    /// <param name="directoryBytes">
    ///     The central directory's extent: the largest distance from a declared directory offset to the end
    ///     record that follows the directory; 0 when no record was found or none validates.
    /// </param>
    /// <param name="layoutConsistent">
    ///     <see langword="false"/> when an end-of-central-directory signature was found but no record carrying
    ///     it validates (see <see cref="TryMeasureRecord"/>); otherwise <see langword="true"/>.
    /// </param>
    /// <returns>
    ///     <see langword="true"/> when an end-of-central-directory signature was found; otherwise
    ///     <see langword="false"/>, leaving the container to the Zip reader, which reports the fault itself.
    /// </returns>
    /// <remarks>
    ///     <para>
    ///         Listing a container's entries reads its whole central directory into memory, so the count and
    ///         size are decided first from the records at the end. The end-of-central-directory record is
    ///         searched for backward from the end over at most its length plus the longest comment it can
    ///         carry, as the Zip reader searches for it. A comment can itself hold the record's signature, even
    ///         a whole 22-byte record, so a signature is not taken on trust: each one met, from the last
    ///         backward, is a candidate, and the first that validates is the record. A container with a
    ///         signature but no record that validates is reported inconsistent, so the check fails closed.
    ///     </para>
    ///     <para>
    ///         The declared size is not trusted: the Zip reader ignores it and reads directory records from
    ///         the declared offset for as long as they follow one another. The directory's extent is
    ///         therefore measured from the layout, as the following record's position less the declared
    ///         offset, and the declared size serves only to validate the layout. Records the reader could
    ///         still take from past the following record lie within the trailing records and comment, at
    ///         most <see cref="MaxZipCommentLength"/> plus the records' fixed lengths, which the cap's margin
    ///         absorbs.
    ///     </para>
    ///     <para>
    ///         .NET's Zip reader takes the last signature without validating it, so the count that record
    ///         declares (it lists at most that many entries plus one) is kept too when another record is the
    ///         one that validates, and the larger count is checked: a comment cannot carry a record that makes
    ///         the reader list more than the check allowed. Where a classic record and its Zip64 record
    ///         disagree, the larger count is likewise kept and both offsets are measured. Pure and thread-safe.
    ///     </para>
    /// </remarks>
    private static bool TryReadDeclaredDirectory(byte[] package, out long entryCount, out long directoryBytes, out bool layoutConsistent)
    {
        entryCount = 0;
        directoryBytes = 0;
        layoutConsistent = true;
        var bytes = package.AsSpan();

        // Search backward from the last position the record can start at, taking the first candidate that validates
        var lowest = Math.Max(0, bytes.Length - EndOfCentralDirectoryLength - MaxZipCommentLength);
        var found = false;
        for (var position = bytes.Length - EndOfCentralDirectoryLength; position >= lowest; position--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[position..]) != EndOfCentralDirectorySignature)
            {
                continue;
            }

            // The last signature is the record the Zip reader takes, so its declared count bounds the listing too
            if (!found)
            {
                found = true;
                entryCount = DeclaredEntryCount(bytes, position);
            }

            if (TryMeasureRecord(bytes, position, out var count, out var extent))
            {
                entryCount = Math.Max(entryCount, count);
                directoryBytes = extent;
                return true;
            }
        }

        // A signature that no record validates fails closed; no signature at all is left to the Zip reader
        layoutConsistent = !found;
        return found;
    }

    /// <summary>
    ///     Reads the total entry count one end-of-central-directory record declares, without validating it.
    /// </summary>
    /// <param name="bytes">The package bytes.</param>
    /// <param name="record">The position of the end-of-central-directory signature.</param>
    /// <returns>The classic count, or the Zip64 record's when a locator points at one and it is larger.</returns>
    /// <remarks>Used for the record the Zip reader takes, whatever its layout. Pure.</remarks>
    private static long DeclaredEntryCount(ReadOnlySpan<byte> bytes, int record)
    {
        long count = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(record + EndOfCentralDirectoryEntryCountOffset)..]);
        return FindZip64Record(bytes, record) is { } zip64
            ? Math.Max(count, Saturate(BinaryPrimitives.ReadUInt64LittleEndian(bytes[(zip64 + Zip64EntryCountOffset)..])))
            : count;
    }

    /// <summary>
    ///     Validates one end-of-central-directory candidate and, when it validates, measures the directory it declares.
    /// </summary>
    /// <param name="bytes">The package bytes.</param>
    /// <param name="record">The position of the candidate's signature.</param>
    /// <param name="entryCount">The larger of the candidate's declared total entry counts, classic and Zip64.</param>
    /// <param name="directoryBytes">The largest distance from a declared directory offset to the record that follows the directory.</param>
    /// <returns>
    ///     <see langword="true"/> when the candidate's comment length reaches exactly to the end of the package
    ///     and every directory it declares fits before the record that follows the directory and, unless empty,
    ///     starts with a central-directory header signature; otherwise <see langword="false"/>.
    /// </returns>
    /// <remarks>
    ///     <para>
    ///         When a Zip64 locator immediately precedes the candidate and points at a Zip64 record inside the
    ///         package, that record is read too, and it is the record that follows the directory; otherwise the
    ///         classic record is. A classic field holding its largest value (0xFFFF or 0xFFFFFFFF) defers to the
    ///         Zip64 field, as section 4.4.1.4 of the Zip specification requires, so it is not taken as an
    ///         offset or a size. A candidate whose fields defer to a Zip64 record behind a locator that does not
    ///         lead to one does not validate; a locator that leads nowhere in front of a classic record whose
    ///         fields do not defer is ignored, as the Zip reader ignores it.
    ///     </para>
    ///     <para>
    ///         A directory fits when its declared offset, and that offset plus its declared size, lie at or
    ///         before the record that follows it. A directory with no entries and no bytes need hold no header;
    ///         any other must start with one at its declared offset, which a record carried in a comment, its
    ///         offsets made up, cannot show. Pure.
    ///     </para>
    /// </remarks>
    private static bool TryMeasureRecord(ReadOnlySpan<byte> bytes, int record, out long entryCount, out long directoryBytes)
    {
        entryCount = 0;
        directoryBytes = 0;

        // The comment the record declares must end exactly where the package ends
        var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(record + EndOfCentralDirectoryCommentLengthOffset)..]);
        if ((long)record + EndOfCentralDirectoryLength + commentLength != bytes.Length)
        {
            return false;
        }

        // Its 16-bit total entry count and 32-bit directory size and offset
        var classicCount = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(record + EndOfCentralDirectoryEntryCountOffset)..]);
        var classicSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(record + EndOfCentralDirectorySizeOffset)..]);
        var classicStart = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(record + EndOfCentralDirectoryStartOffset)..]);
        var defers = classicCount == ushort.MaxValue || classicSize == uint.MaxValue || classicStart == uint.MaxValue;
        entryCount = classicCount;

        // A Zip64 locator immediately before it points at the Zip64 record, whose 64-bit values may be larger
        var zip64 = FindZip64Record(bytes, record);
        if (zip64 is null && defers && HasZip64Locator(bytes, record))
        {
            return false;
        }

        var following = zip64 ?? record;
        var candidates = new List<(ulong Start, ulong Size)>(2);
        if (zip64 is { } zip64Record)
        {
            var zip64Count = BinaryPrimitives.ReadUInt64LittleEndian(bytes[(zip64Record + Zip64EntryCountOffset)..]);
            var zip64Size = BinaryPrimitives.ReadUInt64LittleEndian(bytes[(zip64Record + Zip64SizeOffset)..]);
            var zip64Start = BinaryPrimitives.ReadUInt64LittleEndian(bytes[(zip64Record + Zip64StartOffset)..]);
            entryCount = Math.Max(entryCount, Saturate(zip64Count));
            candidates.Add((zip64Start, zip64Size));

            // A saturated classic field defers to the Zip64 one, so the classic pair takes the Zip64 value there
            candidates.Add((
                classicStart == uint.MaxValue ? zip64Start : classicStart,
                classicSize == uint.MaxValue ? zip64Size : classicSize));
        }
        else
        {
            candidates.Add((classicStart, classicSize));
        }

        // Every declared directory must fit before the record that follows it, and start with a header unless empty
        foreach (var (start, size) in candidates)
        {
            if (!DirectoryFits(bytes, start, size, following, entryCount == 0 && size == 0))
            {
                directoryBytes = 0;
                return false;
            }

            directoryBytes = Math.Max(directoryBytes, following - (long)start);
        }

        return true;
    }

    /// <summary>
    ///     Decides whether a declared central directory fits the layout before the record that follows it.
    /// </summary>
    /// <param name="bytes">The package bytes.</param>
    /// <param name="start">The declared directory offset.</param>
    /// <param name="size">The declared directory size.</param>
    /// <param name="following">The position of the record that follows the directory.</param>
    /// <param name="empty">Whether the directory is declared to hold no entries and no bytes, so it need hold no header.</param>
    /// <returns>
    ///     <see langword="true"/> when the offset, and the offset plus the size, lie at or before
    ///     <paramref name="following"/> and, unless <paramref name="empty"/>, a central-directory header
    ///     signature starts at the offset; otherwise <see langword="false"/>.
    /// </returns>
    /// <remarks>Pure.</remarks>
    private static bool DirectoryFits(ReadOnlySpan<byte> bytes, ulong start, ulong size, int following, bool empty)
    {
        if (start > (ulong)following || size > (ulong)following - start)
        {
            return false;
        }

        return empty
            || ((ulong)following - start >= sizeof(uint)
                && BinaryPrimitives.ReadUInt32LittleEndian(bytes[(int)start..]) == CentralDirectoryHeaderSignature);
    }

    /// <summary>
    ///     Tells whether a Zip64 locator signature immediately precedes an end-of-central-directory record.
    /// </summary>
    /// <param name="bytes">The package bytes.</param>
    /// <param name="record">The position of the end-of-central-directory record.</param>
    /// <returns><see langword="true"/> when the four bytes a locator would start with hold its signature.</returns>
    /// <remarks>Says nothing about where the locator points; see <see cref="FindZip64Record"/>. Pure.</remarks>
    private static bool HasZip64Locator(ReadOnlySpan<byte> bytes, int record)
    {
        var locator = record - Zip64LocatorLength;
        return locator >= 0 && BinaryPrimitives.ReadUInt32LittleEndian(bytes[locator..]) == Zip64LocatorSignature;
    }

    /// <summary>
    ///     Finds the Zip64 end-of-central-directory record a container's Zip64 locator points at.
    /// </summary>
    /// <param name="bytes">The package bytes.</param>
    /// <param name="record">The position of the end-of-central-directory record.</param>
    /// <returns>
    ///     The Zip64 record's position, when a locator immediately precedes the end-of-central-directory record
    ///     and points at a Zip64 record signature that ends before the locator; otherwise <see langword="null"/>.
    /// </returns>
    /// <remarks>
    ///     A locator with a wrong signature, or pointing outside the package or at anything but a Zip64 record,
    ///     leads to no record; whether the candidate then validates is decided by
    ///     <see cref="TryMeasureRecord"/>. Pure.
    /// </remarks>
    private static int? FindZip64Record(ReadOnlySpan<byte> bytes, int record)
    {
        if (!HasZip64Locator(bytes, record))
        {
            return null;
        }

        var locator = record - Zip64LocatorLength;
        var offset = BinaryPrimitives.ReadUInt64LittleEndian(bytes[(locator + Zip64LocatorRecordPositionOffset)..]);
        return locator >= Zip64EndOfCentralDirectoryLength
            && offset <= (ulong)(locator - Zip64EndOfCentralDirectoryLength)
            && BinaryPrimitives.ReadUInt32LittleEndian(bytes[(int)offset..]) == Zip64EndOfCentralDirectorySignature
                ? (int)offset
                : null;
    }

    /// <summary>
    ///     Converts a declared 64-bit count or size to a signed value, saturating at <see cref="long.MaxValue"/>.
    /// </summary>
    /// <param name="value">The declared value.</param>
    /// <returns>The value, or <see cref="long.MaxValue"/> when it does not fit.</returns>
    /// <remarks>A value too large to hold is larger than any limit, so saturating keeps the comparison fail-closed. Pure.</remarks>
    private static long Saturate(ulong value) => value > long.MaxValue ? long.MaxValue : (long)value;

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
    ///     Formats a size cap for a message.
    /// </summary>
    /// <param name="bytes">The cap in bytes; at least 1.</param>
    /// <returns>
    ///     A whole number of GiB or MiB when the cap is a multiple of one, such as "1 GiB" or "256 MiB";
    ///     otherwise the bytes with invariant grouping, such as "4,096 bytes".
    /// </returns>
    /// <remarks>Pure.</remarks>
    private static string FormatBytes(long bytes)
    {
        const long bytesPerMiB = 1024L * 1024;
        const long bytesPerGiB = 1024L * bytesPerMiB;
        if (bytes % bytesPerGiB == 0)
        {
            return $"{(bytes / bytesPerGiB).ToString(CultureInfo.InvariantCulture)} GiB";
        }

        return bytes % bytesPerMiB == 0
            ? $"{(bytes / bytesPerMiB).ToString(CultureInfo.InvariantCulture)} MiB"
            : $"{bytes.ToString("N0", CultureInfo.InvariantCulture)} bytes";
    }

    /// <summary>
    ///     Reads the prolog of an entry character by character and decides whether the entry is XML
    ///     and whether it declares a DTD.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Before its first element an XML entry may hold only whitespace, the XML declaration,
    ///         processing instructions, comments, and a document type declaration. The scanner skips the
    ///         first four and decides at the first <c>&lt;</c> that opens anything else:
    ///         <c>&lt;!DOCTYPE</c> is a DTD, and any other markup (an element, or something no parser
    ///         accepts) ends the prolog. An entry whose first character after whitespace is not
    ///         <c>&lt;</c> is not XML.
    ///     </para>
    ///     <para>
    ///         It accepts more than a parser does (an XML declaration anywhere in the prolog, for
    ///         example), which only ever leads it to look further for a DTD, never to miss one a parser
    ///         would meet. Holds only a few counters, so a prolog of any length costs constant memory.
    ///         One instance reads one entry; not thread-safe.
    ///     </para>
    /// </remarks>
    private sealed class PrologScanner
    {
        /// <summary>The keyword that follows <c>&lt;!</c> in a document type declaration.</summary>
        private const string DoctypeKeyword = "DOCTYPE";

        /// <summary>Where in the prolog the scanner is.</summary>
        private ScanState _state = ScanState.BetweenMarkup;

        /// <summary>Whether a <c>&lt;</c> has been met, which makes the entry XML.</summary>
        private bool _sawMarkup;

        /// <summary>
        ///     Progress within the current construct: characters of <see cref="DoctypeKeyword"/> matched,
        ///     or the run of <c>?</c> or <c>-</c> characters that may close an instruction or comment.
        /// </summary>
        private int _progress;

        /// <summary>The decision, once made.</summary>
        private EntryKind? _decision;

        /// <summary>The states of the scan.</summary>
        private enum ScanState
        {
            /// <summary>Between constructs: skipping whitespace, expecting <c>&lt;</c>.</summary>
            BetweenMarkup,

            /// <summary>Just after a <c>&lt;</c>.</summary>
            Open,

            /// <summary>Inside an XML declaration or processing instruction, until <c>?&gt;</c>.</summary>
            Instruction,

            /// <summary>Just after <c>&lt;!</c>, matching a comment opener or the DOCTYPE keyword.</summary>
            Declaration,

            /// <summary>After <c>&lt;!-</c>, expecting the second <c>-</c> of a comment opener.</summary>
            CommentOpen,

            /// <summary>Inside a comment, until <c>--&gt;</c>.</summary>
            Comment
        }

        /// <summary>
        ///     Gets the verdict: the decision once made, otherwise what the characters so far show
        ///     (XML when a <c>&lt;</c> was met, not XML when none was).
        /// </summary>
        public EntryKind Verdict => _decision ?? (_sawMarkup ? EntryKind.Xml : EntryKind.NotXml);

        /// <summary>
        ///     Decides whether a character is XML whitespace.
        /// </summary>
        /// <param name="character">The character.</param>
        /// <returns><see langword="true"/> for space, tab, carriage return, and line feed.</returns>
        /// <remarks>Pure.</remarks>
        public static bool IsXmlWhitespace(char character) => character is ' ' or '\t' or '\r' or '\n';

        /// <summary>
        ///     Reads the next character of the entry.
        /// </summary>
        /// <param name="character">The character.</param>
        /// <returns><see langword="true"/> once the entry has been decided; later characters are not needed.</returns>
        /// <remarks>Side effect: advances the scan.</remarks>
        public bool Push(char character) => _state switch
        {
            ScanState.BetweenMarkup => BetweenMarkup(character),
            ScanState.Open => Open(character),
            ScanState.Instruction => Instruction(character),
            ScanState.Declaration => Declaration(character),
            ScanState.CommentOpen => CommentOpen(character),
            _ => Comment(character)
        };

        /// <summary>Skips whitespace between constructs and expects the next <c>&lt;</c>.</summary>
        /// <param name="character">The character.</param>
        /// <returns><see langword="true"/> when the character decides the entry.</returns>
        private bool BetweenMarkup(char character)
        {
            if (IsXmlWhitespace(character))
            {
                return false;
            }

            if (character != '<')
            {
                return Decide(_sawMarkup ? EntryKind.Xml : EntryKind.NotXml);
            }

            _sawMarkup = true;
            _state = ScanState.Open;
            return false;
        }

        /// <summary>Tells an instruction or declaration from an element after a <c>&lt;</c>.</summary>
        /// <param name="character">The character.</param>
        /// <returns><see langword="true"/> when the character decides the entry.</returns>
        private bool Open(char character)
        {
            _progress = 0;
            switch (character)
            {
                case '?':
                    _state = ScanState.Instruction;
                    return false;
                case '!':
                    _state = ScanState.Declaration;
                    return false;
                default:
                    return Decide(EntryKind.Xml);
            }
        }

        /// <summary>Skips an XML declaration or processing instruction up to its closing <c>?&gt;</c>.</summary>
        /// <param name="character">The character.</param>
        /// <returns>Always <see langword="false"/>: an instruction decides nothing.</returns>
        private bool Instruction(char character)
        {
            if (_progress == 1 && character == '>')
            {
                _state = ScanState.BetweenMarkup;
                return false;
            }

            _progress = character == '?' ? 1 : 0;
            return false;
        }

        /// <summary>Matches a comment opener or the DOCTYPE keyword after <c>&lt;!</c>.</summary>
        /// <param name="character">The character.</param>
        /// <returns><see langword="true"/> when the character decides the entry.</returns>
        private bool Declaration(char character)
        {
            if (_progress == 0 && character == '-')
            {
                _state = ScanState.CommentOpen;
                return false;
            }

            if (character != DoctypeKeyword[_progress])
            {
                return Decide(EntryKind.Xml);
            }

            _progress++;
            return _progress == DoctypeKeyword.Length && Decide(EntryKind.XmlWithDtd);
        }

        /// <summary>Expects the second <c>-</c> of a comment opener.</summary>
        /// <param name="character">The character.</param>
        /// <returns><see langword="true"/> when the character decides the entry.</returns>
        private bool CommentOpen(char character)
        {
            if (character != '-')
            {
                return Decide(EntryKind.Xml);
            }

            _progress = 0;
            _state = ScanState.Comment;
            return false;
        }

        /// <summary>Skips a comment up to its closing <c>--&gt;</c>.</summary>
        /// <param name="character">The character.</param>
        /// <returns>Always <see langword="false"/>: a comment decides nothing.</returns>
        private bool Comment(char character)
        {
            if (_progress >= 2 && character == '>')
            {
                _state = ScanState.BetweenMarkup;
                return false;
            }

            _progress = character == '-' ? _progress + 1 : 0;
            return false;
        }

        /// <summary>Records the decision.</summary>
        /// <param name="kind">What the entry is.</param>
        /// <returns>Always <see langword="true"/>.</returns>
        private bool Decide(EntryKind kind)
        {
            _decision = kind;
            return true;
        }
    }

    /// <summary>
    ///     One part to set aside: its Zip entry, what role it plays, its root element's name, and why.
    /// </summary>
    /// <param name="EntryName">The part's Zip entry name, or <see langword="null"/> when the entry scan did not see it.</param>
    /// <param name="Role">The role a note names it by.</param>
    /// <param name="Root">The root element's name, kept by the empty replacement.</param>
    /// <param name="Reason">Why it is set aside: nesting depth or size.</param>
    /// <remarks>Immutable and thread-safe.</remarks>
    private sealed record SetAsidePart(string? EntryName, string Role, XmlQualifiedRoot Root, SetAsideReason Reason);

    /// <summary>
    ///     One relationship to remove because its internal target is not a part of the package.
    /// </summary>
    /// <param name="Source">The URI of the part that owns it, or <see langword="null"/> for the package itself.</param>
    /// <param name="Id">The relationship id within its source.</param>
    /// <remarks>Immutable and thread-safe.</remarks>
    private sealed record DanglingRelationship(Uri? Source, string Id);

    /// <summary>
    ///     What the entry scan found.
    /// </summary>
    /// <param name="Finding">What, if anything, refuses the package.</param>
    /// <param name="OversizedEntries">The normalized names of the XML parts that exceed the per-part cap.</param>
    /// <param name="XmlEntries">
    ///     The normalized names of the entries that are XML by their content: the one classification
    ///     the depth measurement uses to decide which parts to measure.
    /// </param>
    /// <param name="EntryNames">Every entry's name, keyed by its normalized form, so a part can be found in the Zip container.</param>
    /// <remarks>Immutable once returned. Thread-safe.</remarks>
    private sealed record EntryScan(
        EntryScanFinding Finding,
        IReadOnlySet<string> OversizedEntries,
        IReadOnlySet<string> XmlEntries,
        IReadOnlyDictionary<string, string> EntryNames);

    /// <summary>
    ///     The limits of the entry scan that bound its work across the whole package rather than per entry.
    /// </summary>
    /// <param name="PrologBudgetBytes">The most prolog bytes the scan reads across all entries; at least 1.</param>
    /// <param name="CentralDirectoryCapBytes">The largest central directory, measured from the layout, a package may hold; at least 1.</param>
    /// <remarks>
    ///     Grouped so the production limits (<see cref="Default"/>) travel as one value and unit tests can
    ///     prove each limit with a small package. Immutable.
    /// </remarks>
    internal readonly record struct ScanLimits(long PrologBudgetBytes, long CentralDirectoryCapBytes)
    {
        /// <summary>Gets the production limits: <see cref="OfficePackageGuard.MaxPackagePrologBytes"/> and <see cref="OfficePackageGuard.MaxCentralDirectoryBytes"/>.</summary>
        public static ScanLimits Default { get; } =
            new(OfficePackageGuard.MaxPackagePrologBytes, OfficePackageGuard.MaxCentralDirectoryBytes);
    }

    /// <summary>
    ///     The refusals an entry scan can find.
    /// </summary>
    private enum EntryScanFinding
    {
        /// <summary>Nothing refuses the package.</summary>
        None,

        /// <summary>An XML entry declares a DTD.</summary>
        Dtd,

        /// <summary>The XML entries together exceed the package cap.</summary>
        PackageOversized,

        /// <summary>The content types entry or a relationship entry exceeds the per-part cap.</summary>
        StructureOversized,

        /// <summary>An entry is still undecided after <see cref="MaxPrologBytes"/>, so it cannot be shown to be free of a DTD.</summary>
        UndecidedProlog,

        /// <summary>The container lists, or its end-of-central-directory records declare, more than <see cref="MaxPackageEntries"/> entries.</summary>
        TooManyEntries,

        /// <summary>The prologs of the package's entries together used up the prolog budget before an entry was decided.</summary>
        PrologBudgetExhausted,

        /// <summary>The central directory, measured from its offset to the end record that follows it, is beyond the cap.</summary>
        CentralDirectoryOversized,

        /// <summary>
        ///     No end-of-central-directory record validates: none declares a comment that ends the package and a
        ///     central directory that fits before the end record that follows it, starting with a directory header.
        /// </summary>
        CentralDirectoryMisplaced
    }

    /// <summary>
    ///     The refusals a package survey can find.
    /// </summary>
    private enum SurveyRefusal
    {
        /// <summary>Nothing refuses the package.</summary>
        None,

        /// <summary>The main part nests beyond <see cref="MaxElementDepth"/>.</summary>
        MainPartTooDeep,

        /// <summary>The main part exceeds the per-part cap.</summary>
        MainPartOversized,

        /// <summary>A worksheet exceeds the per-part cap.</summary>
        WorksheetOversized,

        /// <summary>An oversized secondary part's root element cannot be read within <see cref="MaxRootProbeBytes"/>.</summary>
        OversizedPartRootUnreadable
    }

    /// <summary>
    ///     What a survey found the rewrite must change, or the refusal it found.
    /// </summary>
    /// <param name="Refusal">The refusal the survey found, or <see cref="SurveyRefusal.None"/>.</param>
    /// <param name="SetAsideParts">The too-deep or oversized parts to set aside.</param>
    /// <param name="DanglingRelationships">The relationships whose internal target is missing.</param>
    /// <remarks>Immutable apart from the lists, which only the survey fills. Thread-safe once returned.</remarks>
    private sealed record PackageSurvey(
        SurveyRefusal Refusal, IReadOnlyList<SetAsidePart> SetAsideParts, IReadOnlyList<DanglingRelationship> DanglingRelationships)
    {
        /// <summary>
        ///     Creates the survey of a package that is refused.
        /// </summary>
        /// <param name="refusal">The refusal.</param>
        /// <returns>A survey carrying only the refusal.</returns>
        /// <remarks>Pure.</remarks>
        public static PackageSurvey Refused(SurveyRefusal refusal) => new(refusal, [], []);
    }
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
/// <param name="Buffer">
///     The array holding the bytes to open, from its start: the original package when nothing needed
///     setting aside, otherwise the buffer the rewritten copy was written into, which may be longer than
///     the copy.
/// </param>
/// <param name="Length">The number of bytes of <paramref name="Buffer"/>, from its start, that make up the package.</param>
/// <param name="Notes">
///     Plain-language notes for the extraction, one per kind of part set aside; empty when the
///     package was returned unchanged. A reader carries them on its model so the emitter reports them.
/// </param>
/// <remarks>
///     The rewritten copy is handed on in the buffer it was written into rather than trimmed into a new
///     array, so preparing a package never holds two copies of the rewrite. Immutable apart from the
///     byte array, which callers must not modify. Thread-safe.
/// </remarks>
internal sealed record PreparedPackage(byte[] Buffer, int Length, IReadOnlyList<string> Notes)
{
    /// <summary>
    ///     Opens a read-only stream over the prepared bytes for the SDK.
    /// </summary>
    /// <returns>
    ///     A new, seekable, read-only stream over the first <see cref="Length"/> bytes of
    ///     <see cref="Buffer"/>, positioned at the start; the caller disposes it.
    /// </returns>
    /// <remarks>Allocates a stream over the existing array without copying it.</remarks>
    public MemoryStream OpenRead() => new(Buffer, 0, Length, writable: false);
}
