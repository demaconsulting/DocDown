using System.Globalization;
using System.Text;
using System.Xml;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Office;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using S = DocumentFormat.OpenXml.Spreadsheet;
using Tc = DocumentFormat.OpenXml.Office2019.Excel.ThreadedComments;

namespace DemaConsulting.DocDown.Excel.OpenXml;

/// <summary>
///     Reads a spreadsheet package into the backend-neutral <see cref="ExcelWorkbookModel"/>,
///     resolving shared strings and preserving every cell's value and formula verbatim.
/// </summary>
/// <remarks>
///     The reader is the one place that touches the Open XML object model. It walks each worksheet
///     in workbook order, keeps only cells that carry a value or a formula, and never truncates a
///     value — a cell holding a page of pasted prose survives intact, because losing length is
///     exactly the failure the Excel intent forbids. The text it reads is bounded instead: once the
///     workbook's cell text reaches <see cref="MaxWorkbookTextCharacters"/>, the remaining cells are
///     skipped whole and counted, never cut short. It performs no filesystem I/O; the caller hands
///     it a seekable stream. Stateless and safe to reuse.
/// </remarks>
internal static class ExcelOpenXmlReader
{
    /// <summary>The most characters of cell text the reader takes from one workbook.</summary>
    /// <remarks>
    ///     <para>
    ///         The same ceiling the PDF backend places on one document's text, so DocDown caps the text any
    ///         one document contributes to its content at one documented value. It bounds two things: the
    ///         characters decoded from the shared-string table, and the characters of resolved cell text
    ///         (values and formulas) across all worksheets.
    ///     </para>
    ///     <para>
    ///         The second bound is the one that matters against a crafted workbook. A cell refers to a
    ///         shared string by index, so a table holding one 1,048,576-character string referenced by
    ///         12,000 cells is only 1 MiB to decode but 12 GiB of text to write out. Every reference is
    ///         therefore charged its full length, however many cells share the string.
    ///     </para>
    ///     <para>
    ///         The budget bounds text, not the XML the SDK loads to find it: each worksheet's object
    ///         model, with its inline strings, formulas, and comments, is materialized before its cells
    ///         are charged. What bounds that is <see cref="OfficePackageGuard.MaxPartXmlBytes"/>, which
    ///         refuses a worksheet that decompresses to more XML than this budget could ever need.
    ///     </para>
    /// </remarks>
    internal const int MaxWorkbookTextCharacters = 16_000_000;

    /// <summary>The most shared-string items the reader loads from one workbook.</summary>
    /// <remarks>
    ///     Excel's own limit on the rows of one worksheet (1,048,576): a table holding more distinct strings
    ///     than one full-height column of unique values is not ordinary content. It bounds the index the
    ///     reader keeps, about 8 MB of references, even when most items are empty.
    /// </remarks>
    internal const int MaxSharedStringItems = 1_048_576;

    /// <summary>The SpreadsheetML main namespace in its transitional form.</summary>
    /// <remarks>The namespace a shared-string table written by Excel and most other tools uses.</remarks>
    private const string TransitionalNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>The SpreadsheetML main namespace in its strict form.</summary>
    /// <remarks>Used by a workbook saved as Strict Open XML, whose shared strings are read too.</remarks>
    private const string StrictNamespace = "http://purl.oclc.org/ooxml/spreadsheetml/main";

    /// <summary>The number of characters read from a text node at a time while decoding the shared strings.</summary>
    /// <remarks>
    ///     Reading in chunks lets the budget be checked before a huge text node is materialized; 4,096
    ///     characters keeps the buffer small while making the per-chunk overhead negligible.
    /// </remarks>
    private const int TextChunkLength = 4_096;

    /// <summary>
    ///     Reads a workbook from a seekable stream into the model.
    /// </summary>
    /// <param name="stream">A readable, seekable stream over the <c>.xlsx</c> bytes.</param>
    /// <returns>The workbook model with its worksheets and cells in document order.</returns>
    /// <exception cref="ExcelExtractionException">Thrown when the package cannot be opened or carries no workbook part.</exception>
    /// <exception cref="InvalidDataException">
    ///     Thrown, before the Open XML SDK parses anything, when <see cref="OfficePackageGuard"/> refuses
    ///     the package: any XML entry declares a DTD, which DocDown refuses for safety (the message then
    ///     says so); the workbook part nests its XML beyond <see cref="OfficePackageGuard.MaxElementDepth"/>,
    ///     which the SDK cannot load without exhausting the stack; the workbook part or a worksheet
    ///     decompresses to more than <see cref="OfficePackageGuard.MaxPartXmlBytes"/>; or the package's
    ///     XML exceeds <see cref="OfficePackageGuard.MaxPackageXmlBytes"/>.
    /// </exception>
    /// <remarks>
    ///     Read-only over the stream. Before the SDK sees the package, <see cref="OfficePackageGuard"/>
    ///     inspects it: a too-deep secondary part (a worksheet, for example) or an oversized part other
    ///     than a worksheet (a comments or chart part, for example) is read as empty and a relationship
    ///     to a missing part is removed, each reported through <see cref="ExcelWorkbookModel.PackageNotes"/>.
    ///     The workbook's text is bounded by <see cref="MaxSharedStringItems"/> and
    ///     <see cref="MaxWorkbookTextCharacters"/>; cells beyond either limit are counted in
    ///     <see cref="ExcelWorkbookModel.CellValuesNotExtracted"/>. Any Open XML fault is wrapped so Core
    ///     sees a structured failure.
    /// </remarks>
    public static ExcelWorkbookModel Read(Stream stream) =>
        Read(stream, MaxSharedStringItems, MaxWorkbookTextCharacters);

    /// <summary>
    ///     Reads a workbook from a seekable stream into the model, within the supplied text limits.
    /// </summary>
    /// <param name="stream">A readable, seekable stream over the <c>.xlsx</c> bytes.</param>
    /// <param name="maxSharedStringItems">The most shared-string items to load; at least 1.</param>
    /// <param name="maxWorkbookTextCharacters">
    ///     The most characters to decode from the shared-string table, and separately the most characters of
    ///     cell text to resolve across the workbook; at least 1.
    /// </param>
    /// <returns>The workbook model with its worksheets and cells in document order.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when either limit is less than 1.</exception>
    /// <exception cref="ExcelExtractionException">Thrown when the package cannot be opened or carries no workbook part.</exception>
    /// <exception cref="InvalidDataException">
    ///     Thrown when <see cref="OfficePackageGuard"/> refuses the package: a DTD, a too-deep workbook
    ///     part, or XML beyond the decompressed-size caps.
    /// </exception>
    /// <remarks>
    ///     The production path passes <see cref="MaxSharedStringItems"/> and
    ///     <see cref="MaxWorkbookTextCharacters"/>; this overload exists so unit tests can prove the limits
    ///     with small workbooks. Read-only over the stream.
    /// </remarks>
    internal static ExcelWorkbookModel Read(Stream stream, int maxSharedStringItems, int maxWorkbookTextCharacters)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSharedStringItems, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxWorkbookTextCharacters, 1);

        return ReadPackage(OfficePackageGuard.ReadAllBytes(stream), maxSharedStringItems, maxWorkbookTextCharacters);
    }

    /// <summary>
    ///     Reads the buffered workbook bytes into the model.
    /// </summary>
    /// <param name="bytes">The whole workbook package.</param>
    /// <param name="maxSharedStringItems">The most shared-string items to load.</param>
    /// <param name="maxWorkbookTextCharacters">The character budget for the shared-string table and for cell text.</param>
    /// <returns>The workbook model with its worksheets and cells in document order.</returns>
    /// <exception cref="ExcelExtractionException">Thrown when the package cannot be opened or carries no workbook part.</exception>
    /// <exception cref="InvalidDataException">Thrown when <see cref="OfficePackageGuard"/> refuses the package.</exception>
    /// <remarks>The body of <see cref="Read(Stream, int, int)"/> once the package is buffered. Read-only.</remarks>
    private static ExcelWorkbookModel ReadPackage(byte[] bytes, int maxSharedStringItems, int maxWorkbookTextCharacters)
    {
        // Inspect the package before the SDK parses any of it: a DTD anywhere refuses it, a part nested
        // too deeply would overflow the stack inside the SDK's recursive loader, which no catch can
        // contain, and an oversized part would be materialized whole
        var prepared = OfficePackageGuard.Prepare(bytes, "workbook");
        using var packageStream = prepared.OpenRead();

        SpreadsheetDocument document;
        try
        {
            document = SpreadsheetDocument.Open(packageStream, isEditable: false);
        }
        catch (OpenXmlPackageException exception)
        {
            throw new ExcelExtractionException(
                "The workbook could not be opened; it may be encrypted, malformed, or not a valid Open XML spreadsheet.",
                exception);
        }
        catch (FileFormatException exception)
        {
            throw new ExcelExtractionException(
                "The workbook could not be opened; it may be encrypted, malformed, or not a valid Open XML spreadsheet.",
                exception);
        }

        using (document)
        {
            var workbookPart = document.WorkbookPart
                ?? throw new ExcelExtractionException("The workbook contains no workbook part and cannot be read.");

            var sharedStrings = LoadSharedStrings(workbookPart, maxSharedStringItems, maxWorkbookTextCharacters);
            var budget = new TextBudget(maxWorkbookTextCharacters);
            var personNames = LoadPersonNames(workbookPart);
            var imageCollection = ExcelOpenXmlImageReader.Collect(workbookPart);
            var sheets = new List<ExcelSheetModel>();

            var sheetElements = workbookPart.Workbook?.Sheets?.Elements<S.Sheet>() ?? [];
            var sheetIndex = 1;
            foreach (var sheet in sheetElements)
            {
                var name = sheet.Name?.Value ?? "Sheet";
                // A sheet whose relationship id the workbook does not declare reads as an empty sheet
                var worksheetPart = sheet.Id?.Value is { } relationshipId
                    && workbookPart.TryGetPartById(relationshipId, out var resolved)
                    && resolved is WorksheetPart part
                    ? part
                    : null;
                var cells = worksheetPart is not null ? ReadCells(worksheetPart, sharedStrings, budget) : [];
                var merges = worksheetPart is not null ? ReadMergedRanges(worksheetPart) : [];
                var comments = worksheetPart is not null ? ReadComments(worksheetPart, personNames) : [];
                var images = imageCollection.SheetImageRefs.TryGetValue(sheetIndex, out var refs) ? refs : [];
                var charts = ExcelChartReader.Collect(worksheetPart, name);
                var shapeTexts = ExcelDrawingTextReader.Collect(worksheetPart);
                sheets.Add(new ExcelSheetModel(name, cells, merges, images, charts, shapeTexts, comments));
                sheetIndex++;
            }

            var allImages = imageCollection.Images;

            return new ExcelWorkbookModel(sheets, allImages, OpcMetadataMapper.From(new OpcCoreProperties(
                document.PackageProperties.Creator,
                document.PackageProperties.LastModifiedBy,
                document.PackageProperties.Created,
                document.PackageProperties.Modified,
                document.PackageProperties.Revision,
                document.PackageProperties.Title,
                document.PackageProperties.Subject,
                document.PackageProperties.Keywords,
                document.PackageProperties.Category,
                document.PackageProperties.ContentStatus,
                document.PackageProperties.Description,
                document.PackageProperties.LastPrinted,
                document.PackageProperties.Version,
                document.PackageProperties.Language,
                document.PackageProperties.Identifier)),
                prepared.Notes,
                budget.NotExtracted);
        }
    }

    /// <summary>
    ///     Loads the shared-string table, whose entries string-typed cells reference by index, within
    ///     the supplied limits.
    /// </summary>
    /// <param name="workbookPart">The workbook part.</param>
    /// <param name="maxItems">The most items to load.</param>
    /// <param name="maxCharacters">The most characters to decode, counting each item as at least one.</param>
    /// <returns>
    ///     The shared strings in index order, empty when the workbook has none, and whether loading
    ///     stopped at a limit before the end of the table.
    /// </returns>
    /// <remarks>
    ///     <para>
    ///         Excel stores most text once in a shared table and has cells reference it by index; reading
    ///         the table up front lets every cell resolve its text without re-walking the part. The part is
    ///         streamed through an <see cref="XmlReader"/> rather than loaded as a tree, so its size in
    ///         memory is the decoded text the limits allow and no more.
    ///     </para>
    ///     <para>
    ///         An item's text is the character data of every <c>t</c> element inside it, in document
    ///         order: plain text, each rich-text run, and phonetic runs alike, which is the whole inner
    ///         text the SDK reports for the item. DTDs are prohibited, as the SDK prohibits them. Loading
    ///         stops before the item that would exceed either limit, so no item is ever cut short.
    ///         Read-only over the part.
    ///     </para>
    /// </remarks>
    private static SharedStringList LoadSharedStrings(WorkbookPart workbookPart, int maxItems, int maxCharacters)
    {
        var part = workbookPart.SharedStringTablePart;
        if (part is null)
        {
            return new SharedStringList([], Truncated: false);
        }

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            CloseInput = true
        };

        using var reader = XmlReader.Create(part.GetStream(FileMode.Open, FileAccess.Read), settings);
        var strings = new List<string>();
        var item = new StringBuilder();
        var buffer = new char[TextChunkLength];
        long decoded = 0;
        while (reader.Read())
        {
            // Only an item directly under the table's root counts; anything else is skipped
            if (reader.NodeType != XmlNodeType.Element || reader.Depth != 1 || !IsSpreadsheetElement(reader, "si"))
            {
                continue;
            }

            if (strings.Count >= maxItems)
            {
                return new SharedStringList(strings, Truncated: true);
            }

            item.Clear();
            var characterBudget = maxCharacters - decoded;
            if (!reader.IsEmptyElement && !ReadItemText(reader, item, buffer, characterBudget))
            {
                return new SharedStringList(strings, Truncated: true);
            }

            // An empty item still occupies a slot in the index, so it is charged one character
            var cost = Math.Max(item.Length, 1);
            if (cost > characterBudget)
            {
                return new SharedStringList(strings, Truncated: true);
            }

            decoded += cost;
            strings.Add(item.ToString());
        }

        return new SharedStringList(strings, Truncated: false);
    }

    /// <summary>
    ///     Reads the text of one shared-string item, from its start tag to its end tag.
    /// </summary>
    /// <param name="reader">The reader, positioned on the item's non-empty start tag.</param>
    /// <param name="item">The builder to append the item's text to.</param>
    /// <param name="buffer">A scratch buffer for reading text in chunks.</param>
    /// <param name="characterBudget">The most characters the item may hold.</param>
    /// <returns>
    ///     <see langword="true"/> when the whole item was read within the budget; <see langword="false"/>
    ///     as soon as its text would exceed the budget, leaving the reader inside the item.
    /// </returns>
    /// <remarks>
    ///     Text is taken only from inside <c>t</c> elements, chunk by chunk, so a single enormous text
    ///     node is never materialized as one string before the budget is checked. Side effect: advances
    ///     the reader.
    /// </remarks>
    private static bool ReadItemText(XmlReader reader, StringBuilder item, char[] buffer, long characterBudget)
    {
        var itemDepth = reader.Depth;
        var textDepth = -1;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == itemDepth)
            {
                return true;
            }

            if (reader.NodeType == XmlNodeType.Element && textDepth < 0 && !reader.IsEmptyElement
                && IsSpreadsheetElement(reader, "t"))
            {
                textDepth = reader.Depth;
            }
            else if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == textDepth)
            {
                textDepth = -1;
            }
            else if (textDepth >= 0 && IsTextNode(reader.NodeType) && !AppendText(reader, item, buffer, characterBudget))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Appends the value of the current text node to the item, chunk by chunk, within the budget.
    /// </summary>
    /// <param name="reader">The reader, positioned on a text node.</param>
    /// <param name="item">The builder holding the item's text so far.</param>
    /// <param name="buffer">A scratch buffer for reading text in chunks.</param>
    /// <param name="characterBudget">The most characters the item may hold.</param>
    /// <returns><see langword="true"/> when the node fit; <see langword="false"/> when it would exceed the budget.</returns>
    /// <remarks>Side effect: consumes the node's value from the reader.</remarks>
    private static bool AppendText(XmlReader reader, StringBuilder item, char[] buffer, long characterBudget)
    {
        if (!reader.CanReadValueChunk)
        {
            var value = reader.Value;
            if (item.Length + (long)value.Length > characterBudget)
            {
                return false;
            }

            item.Append(value);
            return true;
        }

        int read;
        while ((read = reader.ReadValueChunk(buffer, 0, buffer.Length)) > 0)
        {
            if (item.Length + (long)read > characterBudget)
            {
                return false;
            }

            item.Append(buffer, 0, read);
        }

        return true;
    }

    /// <summary>
    ///     Determines whether the reader's current node is a character-data node.
    /// </summary>
    /// <param name="nodeType">The node type.</param>
    /// <returns><see langword="true"/> for text, CDATA, and whitespace nodes.</returns>
    /// <remarks>Whitespace inside a <c>t</c> element is part of the value, as it is in the SDK. Pure.</remarks>
    private static bool IsTextNode(XmlNodeType nodeType) =>
        nodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace;

    /// <summary>
    ///     Determines whether the reader's current element is the named SpreadsheetML element.
    /// </summary>
    /// <param name="reader">The reader, positioned on an element.</param>
    /// <param name="localName">The expected local name.</param>
    /// <returns><see langword="true"/> when the local name matches and the namespace is either SpreadsheetML main namespace.</returns>
    /// <remarks>Both namespaces are accepted so a Strict workbook's shared strings resolve as well. Pure.</remarks>
    private static bool IsSpreadsheetElement(XmlReader reader, string localName) =>
        reader.LocalName == localName
        && reader.NamespaceURI is TransitionalNamespace or StrictNamespace;

    /// <summary>
    ///     Reads a worksheet's non-empty cells in row-major order, drawing on the workbook's text budget.
    /// </summary>
    /// <param name="worksheetPart">The worksheet part.</param>
    /// <param name="sharedStrings">The loaded shared-string table.</param>
    /// <param name="budget">The workbook's running cell-text budget, shared by every worksheet.</param>
    /// <returns>The worksheet's cells that carry a value or a formula, within the budget.</returns>
    /// <remarks>
    ///     <para>
    ///         A cell with neither a value nor a formula contributes nothing and is dropped, so a sparse
    ///         sheet yields only its real content.
    ///     </para>
    ///     <para>
    ///         Each kept cell is charged the full length of its value and formula, so every reference to
    ///         the same shared string counts in full. When the next cell would exceed the budget, that
    ///         cell and every later one in the workbook is skipped whole and counted, never truncated, so
    ///         the output is an exact prefix of the workbook. A cell whose shared string lies beyond the
    ///         part of the table that was loaded is also counted, because its value was not extracted.
    ///         Side effect: draws on and counts into <paramref name="budget"/>. Read-only over the part.
    ///     </para>
    /// </remarks>
    private static List<ExcelCellModel> ReadCells(
        WorksheetPart worksheetPart, SharedStringList sharedStrings, TextBudget budget)
    {
        var sheetData = worksheetPart.Worksheet?.GetFirstChild<S.SheetData>();
        if (sheetData is null)
        {
            return [];
        }

        var cells = new List<ExcelCellModel>();
        foreach (var row in sheetData.Elements<S.Row>())
        {
            foreach (var cell in row.Elements<S.Cell>())
            {
                var reference = cell.CellReference?.Value;
                if (string.IsNullOrEmpty(reference))
                {
                    continue;
                }

                var value = ResolveValue(cell, sharedStrings, out var valueNotLoaded);
                var formula = cell.CellFormula?.Text;
                if (string.IsNullOrEmpty(formula))
                {
                    formula = null;
                }

                if (value is null && formula is null)
                {
                    if (valueNotLoaded)
                    {
                        budget.CountNotExtracted();
                    }

                    continue;
                }

                if (!budget.TryTake((long)(value?.Length ?? 0) + (formula?.Length ?? 0)))
                {
                    budget.CountNotExtracted();
                    continue;
                }

                if (valueNotLoaded)
                {
                    budget.CountNotExtracted();
                }

                cells.Add(new ExcelCellModel(reference, value, formula));
            }
        }

        return cells;
    }

    /// <summary>
    ///     Reads a worksheet's declared merged-cell ranges in document order.
    /// </summary>
    /// <param name="worksheetPart">The worksheet part.</param>
    /// <returns>The A1-style merge references (for example <c>A1:C1</c>), or an empty list when none.</returns>
    /// <remarks>
    ///     A merge stores its value only in the anchor cell, so the non-anchor cells are already
    ///     empty and dropped by the cell reader; the ranges are carried so the emitter can note them
    ///     beside a grid table, which a GFM table cannot visually span. A reference that is blank is
    ///     skipped rather than carried as an empty range. Read-only over the part.
    /// </remarks>
    private static List<string> ReadMergedRanges(WorksheetPart worksheetPart)
    {
        var mergeCells = worksheetPart.Worksheet?.GetFirstChild<S.MergeCells>();
        if (mergeCells is null)
        {
            return [];
        }

        return [.. mergeCells.Elements<S.MergeCell>()
            .Select(merge => merge.Reference?.Value)
            .OfType<string>()
            .Where(reference => !string.IsNullOrWhiteSpace(reference))];
    }

    /// <summary>
    ///     Loads the workbook's person list, which modern threaded comments reference by identifier
    ///     instead of naming their author inline.
    /// </summary>
    /// <param name="workbookPart">The workbook part.</param>
    /// <returns>The display name of each person, keyed by the identifier a threaded comment cites.</returns>
    /// <remarks>
    ///     A threaded comment carries only a <c>personId</c>; the names live once in the workbook's
    ///     person part, so reading them up front lets every threaded comment resolve its author
    ///     without re-walking the package. A workbook with no person part yields an empty map and
    ///     every threaded comment is then reported unattributed rather than attributed to a guess.
    /// </remarks>
    private static Dictionary<string, string> LoadPersonNames(WorkbookPart workbookPart)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var personLists = workbookPart.WorkbookPersonParts
            .Select(personPart => personPart.PersonList)
            .Where(personList => personList is not null);
        foreach (var personList in personLists)
        {
            foreach (var person in personList!.Elements<Tc.Person>())
            {
                if (person.Id?.Value is { } id && person.DisplayName?.Value is { Length: > 0 } displayName)
                {
                    names[id] = displayName;
                }
            }
        }

        return names;
    }

    /// <summary>
    ///     Reads a worksheet's reviewer comments, from both the legacy comments part and the modern
    ///     threaded comments parts, in cell order.
    /// </summary>
    /// <param name="worksheetPart">The worksheet part.</param>
    /// <param name="personNames">The workbook's person display names, keyed by identifier.</param>
    /// <returns>The worksheet's comments, or an empty list when it carries none.</returns>
    /// <remarks>
    ///     <para>
    ///         A spreadsheet carries comments in two grammars at once. The legacy part
    ///         (<c>xl/comments<em>n</em>.xml</c>) names its authors in a per-part author list that
    ///         each comment indexes into; the modern threaded parts carry a conversation per cell and
    ///         name their authors only by a person identifier resolved through the workbook's person
    ///         part. Both are read, because a workbook may use either or both.
    ///     </para>
    ///     <para>
    ///         <strong>Deduplication rule.</strong> A spreadsheet application that writes a threaded
    ///         comment normally also writes a legacy comment on the same cell for backward
    ///         compatibility, so reading both parts naively would report the same remark twice. The
    ///         rule applied here is the one that cannot double-count: <em>a cell's threaded comments
    ///         win, and its legacy comment is kept only when the cell carries no threaded comment at
    ///         all</em>. Matching the backward-compatibility placeholder by its text was deliberately
    ///         not attempted: the exact wording varies by application version and locale, so a text
    ///         match could not be confirmed against a genuine fixture and an unconfirmed match would
    ///         either leak a duplicate or drop a real legacy comment. Keying on the cell reference
    ///         alone loses nothing a reader would want, because the threaded conversation carries the
    ///         same remark with better attribution.
    ///     </para>
    ///     <para>
    ///         Order follows the legacy part's cell order where one exists, with any cell commented
    ///         only in a threaded part appended afterward, so the common workbook reads down the
    ///         sheet. Read-only over the parts.
    ///     </para>
    /// </remarks>
    private static List<ExcelCommentModel> ReadComments(
        WorksheetPart worksheetPart, IReadOnlyDictionary<string, string> personNames)
    {
        var threaded = ReadThreadedComments(worksheetPart, personNames);
        var legacy = ReadLegacyComments(worksheetPart);
        if (threaded.Count == 0)
        {
            return legacy;
        }

        var threads = new Dictionary<string, List<ExcelCommentModel>>(StringComparer.OrdinalIgnoreCase);
        foreach (var comment in threaded)
        {
            if (!threads.TryGetValue(comment.Reference, out var thread))
            {
                thread = [];
                threads[comment.Reference] = thread;
            }

            thread.Add(comment);
        }

        var comments = new List<ExcelCommentModel>();
        var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Walk the legacy part first: it lists every commented cell in sheet order, including the
        // backward-compatibility entries written beside the threaded conversations, so following it
        // keeps the reported order the order a reader scanning the sheet would meet
        foreach (var comment in legacy)
        {
            if (!threads.TryGetValue(comment.Reference, out var thread))
            {
                comments.Add(comment);
            }
            else if (emitted.Add(comment.Reference))
            {
                comments.AddRange(thread);
            }
        }

        // A cell commented only in a threaded part has no legacy entry to order it by, so it follows
        // in the order the threaded parts declare it
        comments.AddRange(threaded.Where(comment => !emitted.Contains(comment.Reference)));

        return comments;
    }

    /// <summary>
    ///     Reads the worksheet's legacy comments in document order.
    /// </summary>
    /// <param name="worksheetPart">The worksheet part.</param>
    /// <returns>The legacy comments, or an empty list when the worksheet has no legacy comments part.</returns>
    /// <remarks>
    ///     A legacy comment names its author by index into the part's own author list, so the list is
    ///     resolved first and an index naming no author yields no attribution rather than a guess. A
    ///     comment with neither text nor a cell reference is dropped, because it cites nothing.
    ///     Read-only over the part.
    /// </remarks>
    private static List<ExcelCommentModel> ReadLegacyComments(WorksheetPart worksheetPart)
    {
        var comments = new List<ExcelCommentModel>();
        var part = worksheetPart.WorksheetCommentsPart?.Comments;
        if (part is null)
        {
            return comments;
        }

        var authors = part.Authors?.Elements<S.Author>().Select(author => author.Text).ToList() ?? [];

        foreach (var comment in part.CommentList?.Elements<S.Comment>() ?? [])
        {
            var reference = comment.Reference?.Value;
            if (string.IsNullOrEmpty(reference))
            {
                continue;
            }

            var text = comment.CommentText?.InnerText;
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            string? author = null;
            if (comment.AuthorId?.Value is { } authorId && authorId < authors.Count
                && !string.IsNullOrWhiteSpace(authors[(int)authorId]))
            {
                author = authors[(int)authorId];
            }

            comments.Add(new ExcelCommentModel(reference, author, text));
        }

        return comments;
    }

    /// <summary>
    ///     Reads the worksheet's modern threaded comments in document order.
    /// </summary>
    /// <param name="worksheetPart">The worksheet part.</param>
    /// <param name="personNames">The workbook's person display names, keyed by identifier.</param>
    /// <returns>The threaded comments, in the order the threaded parts declare them.</returns>
    /// <remarks>
    ///     A thread's replies are kept in the order the part declares them, because a conversation
    ///     read out of order misstates who answered whom. A person identifier the workbook's person
    ///     part does not name yields no attribution rather than the raw identifier, which would read
    ///     as a name without being one. Read-only over the parts.
    /// </remarks>
    private static List<ExcelCommentModel> ReadThreadedComments(
        WorksheetPart worksheetPart, IReadOnlyDictionary<string, string> personNames)
    {
        var comments = new List<ExcelCommentModel>();
        foreach (var part in worksheetPart.WorksheetThreadedCommentsParts)
        {
            foreach (var comment in part.ThreadedComments?.Elements<Tc.ThreadedComment>() ?? [])
            {
                var reference = comment.Ref?.Value;
                if (string.IsNullOrEmpty(reference))
                {
                    continue;
                }

                var text = comment.ThreadedCommentText?.Text;
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                string? author = null;
                if (comment.PersonId?.Value is { } personId && personNames.TryGetValue(personId, out var name))
                {
                    author = name;
                }

                comments.Add(new ExcelCommentModel(reference, author, text));
            }
        }

        return comments;
    }

    /// <summary>
    ///     Resolves a cell's value to its verbatim text, following the cell's data type.
    /// </summary>
    /// <param name="cell">The cell to resolve.</param>
    /// <param name="sharedStrings">The loaded shared-string table.</param>
    /// <param name="valueNotLoaded">
    ///     Set to <see langword="true"/> when the cell refers to a shared string beyond the part of the
    ///     table that was loaded because loading stopped at a limit; otherwise <see langword="false"/>.
    /// </param>
    /// <returns>The cell's value text, or <see langword="null"/> when it carries no value or its value was not loaded.</returns>
    /// <remarks>
    ///     Shared-string and inline-string cells resolve to their full text; a boolean resolves to
    ///     <c>TRUE</c>/<c>FALSE</c>; every other type (number, date serial, error) is taken exactly as
    ///     stored so no precision is lost to a reformat. The text is never truncated. A shared-string
    ///     index the table never had is malformed and resolves to <see langword="null"/> silently, as
    ///     before; only an index the limits kept from being loaded is flagged.
    /// </remarks>
    private static string? ResolveValue(S.Cell cell, SharedStringList sharedStrings, out bool valueNotLoaded)
    {
        valueNotLoaded = false;
        var dataType = cell.DataType?.Value;

        if (dataType == S.CellValues.InlineString)
        {
            return cell.InlineString?.InnerText;
        }

        var raw = cell.CellValue?.Text;
        if (dataType == S.CellValues.SharedString)
        {
            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) || index < 0)
            {
                return null;
            }

            if (index < sharedStrings.Items.Count)
            {
                return sharedStrings.Items[index];
            }

            valueNotLoaded = sharedStrings.Truncated;
            return null;
        }

        if (dataType == S.CellValues.Boolean)
        {
            if (raw is null)
            {
                return null;
            }

            return raw == "0" ? "FALSE" : "TRUE";
        }

        return string.IsNullOrEmpty(raw) ? null : raw;
    }

    /// <summary>
    ///     The shared strings the reader loaded, and whether loading stopped at a limit.
    /// </summary>
    /// <param name="Items">The loaded shared strings, in index order.</param>
    /// <param name="Truncated">
    ///     <see langword="true"/> when the table holds more items than were loaded, so a cell referring
    ///     past <paramref name="Items"/> lost its value to a limit rather than to a malformed index.
    /// </param>
    /// <remarks>Immutable once built; private to the reader.</remarks>
    private sealed record SharedStringList(List<string> Items, bool Truncated);

    /// <summary>
    ///     The running budget of cell text one workbook may contribute, and the count of cell values
    ///     that were not extracted.
    /// </summary>
    /// <remarks>
    ///     One instance is shared by every worksheet of a workbook, so the limit applies to the workbook
    ///     as a whole. Once a cell does not fit, the budget is spent for good: later cells are refused even
    ///     when they are short, so the extracted cells are an exact prefix of the workbook. Mutable and not
    ///     thread-safe; it lives for one read.
    /// </remarks>
    private sealed class TextBudget
    {
        /// <summary>The characters still available.</summary>
        private long _remaining;

        /// <summary>Whether a cell has already been refused, which refuses every later one.</summary>
        private bool _spent;

        /// <summary>
        ///     Initializes a budget holding the supplied number of characters.
        /// </summary>
        /// <param name="characters">The characters available to the whole workbook.</param>
        public TextBudget(int characters)
        {
            _remaining = characters;
        }

        /// <summary>Gets the number of cell values that were not extracted.</summary>
        public int NotExtracted { get; private set; }

        /// <summary>
        ///     Takes the supplied number of characters from the budget when they fit.
        /// </summary>
        /// <param name="characters">The characters one cell needs.</param>
        /// <returns>
        ///     <see langword="true"/> when they fit and were taken; <see langword="false"/> when they do
        ///     not, or a cell was already refused, in which case the budget stays spent.
        /// </returns>
        /// <remarks>Side effect: reduces the remaining characters or marks the budget spent.</remarks>
        public bool TryTake(long characters)
        {
            if (_spent || characters > _remaining)
            {
                _spent = true;
                return false;
            }

            _remaining -= characters;
            return true;
        }

        /// <summary>Counts one cell value that was not extracted.</summary>
        /// <remarks>Side effect: increments <see cref="NotExtracted"/>.</remarks>
        public void CountNotExtracted() => NotExtracted++;
    }
}

/// <summary>
///     The exception the Excel reader raises for a workbook it cannot open or interpret, so Core can
///     convert it into a structured failure rather than letting a raw Open XML fault reach the caller.
/// </summary>
/// <remarks>
///     Raised for a missing workbook part or a package the Open XML SDK cannot open (an encrypted or
///     malformed <c>.xlsx</c>). Core catches it and writes a structured failure with the full output
///     layout still present, so an adverse workbook never surfaces as an unhandled exception.
/// </remarks>
public sealed class ExcelExtractionException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ExcelExtractionException"/> class.
    /// </summary>
    public ExcelExtractionException()
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="ExcelExtractionException"/> class with a message.
    /// </summary>
    /// <param name="message">The message describing what could not be read.</param>
    public ExcelExtractionException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="ExcelExtractionException"/> class with a
    ///     message and an inner exception.
    /// </summary>
    /// <param name="message">The message describing what could not be read.</param>
    /// <param name="innerException">The underlying fault.</param>
    public ExcelExtractionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
