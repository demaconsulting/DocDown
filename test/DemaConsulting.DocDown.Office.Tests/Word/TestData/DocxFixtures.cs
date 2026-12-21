#pragma warning disable S3220 // Open XML element constructors take child lists; params-style construction is intentional
using DemaConsulting.DocDown.Office.Tests.TestData;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;
using W = DocumentFormat.OpenXml.Wordprocessing;
using WP = DocumentFormat.OpenXml.Drawing.Wordprocessing;

namespace DemaConsulting.DocDown.Office.Tests.Word.TestData;

/// <summary>
///     Builds every Word document the test suite needs, at test time, from the Open XML SDK.
/// </summary>
/// <remarks>
///     <para>
///         No binary <c>.docx</c> is committed to this repository. Each fixture is synthesized here
///         when the test that needs it runs, which keeps the repository text-only, removes any
///         question about the provenance of a checked-in sample document, and makes the exact content
///         of every fixture readable in the same place it is asserted against.
///     </para>
///     <para>
///         The one raster payload is held as a base64 constant for the same reason, and is exposed
///         through <see cref="PngBytes"/> so a byte-identity assertion can compare an extracted file
///         against the true source. This helper lives in the Word test project so the Open XML SDK
///         never becomes a dependency of the Core tests. All members are static and pure apart from
///         their allocations.
///     </para>
/// </remarks>
public static partial class DocxFixtures
{
    /// <summary>An 8x8 PNG embedded verbatim as an image part.</summary>
    /// <remarks>Held as base64 so the repository stays text-only while the bytes remain exact.</remarks>
    private const string PngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAYAAADED76LAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJ"
        + "cEhZcwAADsMAAA7DAcdvqGQAAACFSURBVChTFcoxEQBBCMDAU4ISlKCEMipQghIM5ee33vcexsN8WA/74Tzch/"
        + "fwvcAIzMAK7MAJ3MCLPyRGYiZWYidO4iZe/qEwCrOwCrtwCrfw6g+N0ZiN1diN07iN138YjMEcrMEenMEdvPnD"
        + "YizmYi324izu4u0fDuMwD+uwD+dwD+/wA4oilEGmIAUwAAAAAElFTkSuQmCC";

    /// <summary>
    ///     Gets the exact bytes of the PNG the embedded-image fixtures use.
    /// </summary>
    /// <returns>A fresh copy of the source PNG bytes.</returns>
    /// <remarks>Returns a copy so a test cannot mutate the shared fixture.</remarks>
    public static byte[] PngBytes() => Convert.FromBase64String(PngBase64);

    /// <summary>
    ///     Gets the bytes used for the vector-metafile (EMF) fixture.
    /// </summary>
    /// <returns>A short placeholder byte sequence.</returns>
    /// <remarks>
    ///     The extractor writes an EMF part's bytes unchanged and describes them by their media type,
    ///     never decoding them, so the exact content is immaterial to the behavior under test.
    /// </remarks>
    public static byte[] EmfBytes() => [0x01, 0x00, 0x00, 0x00, 0x45, 0x4D, 0x46, 0x20];

    /// <summary>
    ///     Builds the OLE compound-file header of a password-protected document.
    /// </summary>
    /// <returns>The bytes of a document that begins with the OLE compound-file signature.</returns>
    /// <remarks>A password-protected <c>.docx</c> is wrapped in an OLE compound file; only the leading signature matters here.</remarks>
    public static byte[] PasswordProtected() =>
        [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0x00, 0x00, 0x00, 0x00];

    /// <summary>
    ///     Builds arbitrary bytes for a legacy <c>.doc</c> fixture whose content is never read.
    /// </summary>
    /// <returns>Placeholder bytes.</returns>
    /// <remarks>Used where selection fails before any extractor opens the document.</remarks>
    public static byte[] LegacyDocBytes() => "This is a placeholder for a legacy binary Word document."u8.ToArray();

    /// <summary>
    ///     Builds a clean document exercising the full contract: title, heading, paragraph, a bulleted
    ///     list, a real table with a header row, an embedded image, and a header carrying a revision.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Produces no gaps, so it is the contract-layout and end-to-end fixture.</remarks>
    public static byte[] CleanDocument() => BuildDocx((document, mainPart) =>
    {
        AddNumbering(mainPart);
        var body = new W.Body();
        body.AppendChild(StyledParagraph("Quarterly Report", "Title"));
        body.AppendChild(StyledParagraph("Overview", "Heading1"));
        body.AppendChild(TextParagraph("The quick brown fox summary paragraph."));
        body.AppendChild(ListItem("First point", numberingId: 1, level: 0));
        body.AppendChild(ListItem("Second point", numberingId: 1, level: 0));
        body.AppendChild(TableWithHeader());
        body.AppendChild(ImageParagraph(mainPart, "diagram"));
        body.AppendChild(SectionWithHeader(mainPart, "Document Number: DOC-001 Revision 3.0"));
        SetBody(mainPart, body);
        SetProperties(document, "Quarterly Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document embedding a single PNG image.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove images are written and linked as passthroughs.</remarks>
    public static byte[] DocumentWithImage() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(StyledParagraph("Illustrated", "Heading1"));
        body.AppendChild(ImageParagraph(mainPart, "figure-1"));
        SetBody(mainPart, body);
        SetProperties(document, "Illustrated Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document embedding one DrawingML chart, anchored inline as a spreadsheet
    ///     application writes it.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     Used to prove the Word backend reports an embedded chart in a plain note rather than
    ///     dropping it without a word: a chart carries no image blip, so nothing else in the backend
    ///     would ever notice it. The chart's content is invented and belongs to no real document.
    /// </remarks>
    public static byte[] DocumentWithChart() => BuildDocx((document, mainPart) =>
    {
        var chartPart = mainPart.AddNewPart<ChartPart>();
        using (var stream = chartPart.GetStream(FileMode.Create, FileAccess.Write))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(MinimalChartXml);
        }

        var body = new W.Body();
        body.AppendChild(StyledParagraph("Test results", "Heading1"));
        body.AppendChild(ChartParagraph(mainPart.GetIdOfPart(chartPart)));
        SetBody(mainPart, body);
        SetProperties(document, "Charted Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     A minimal chart part body: one series of two invented points.
    /// </summary>
    /// <remarks>Invented content only, so no confidential material can reach this repository.</remarks>
    private const string MinimalChartXml =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
        + "<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\">"
        + "<c:chart><c:plotArea><c:lineChart><c:ser><c:val><c:numLit><c:ptCount val=\"2\"/>"
        + "<c:pt idx=\"0\"><c:v>3</c:v></c:pt><c:pt idx=\"1\"><c:v>7</c:v></c:pt>"
        + "</c:numLit></c:val></c:ser></c:lineChart></c:plotArea></c:chart></c:chartSpace>";

    /// <summary>
    ///     Builds a paragraph anchoring a chart inline through a graphic frame.
    /// </summary>
    /// <param name="relationshipId">The relationship id of the chart part.</param>
    /// <returns>The paragraph.</returns>
    /// <remarks>The graphic data carries a chart reference and no blip, exactly as a real chart anchor does.</remarks>
    private static W.Paragraph ChartParagraph(string relationshipId)
    {
        var graphicData = new A.GraphicData { Uri = "http://schemas.openxmlformats.org/drawingml/2006/chart" };
        graphicData.AppendChild(new DocumentFormat.OpenXml.Drawing.Charts.ChartReference { Id = relationshipId });

        var inline = new WP.Inline(
            new WP.Extent { Cx = 100L, Cy = 100L },
            new WP.DocProperties { Id = 3U, Name = "Chart 1" },
            Compose(new A.Graphic(), graphicData));

        var run = new W.Run();
        run.AppendChild(Compose(new W.Drawing(), inline));
        var paragraph = new W.Paragraph();
        paragraph.AppendChild(run);
        return paragraph;
    }

    /// <summary>
    ///     Builds a document embedding an EMF vector metafile image.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove EMF images are written as-is with a readability caveat.</remarks>
    public static byte[] DocumentWithVectorImage() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(StyledParagraph("Diagram", "Heading1"));
        body.AppendChild(VectorImageParagraph(mainPart, "schematic"));
        SetBody(mainPart, body);
        SetProperties(document, "Diagram Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document embedding one PNG image whose text sources are configured individually,
    ///     for exercising the image-text selection policy source by source.
    /// </summary>
    /// <param name="description">The <c>wp:docPr/@descr</c> value, or <see langword="null"/> to omit it.</param>
    /// <param name="title">The <c>wp:docPr/@title</c> value, or <see langword="null"/> to omit it.</param>
    /// <param name="pictureName">The <c>pic:cNvPr/@name</c> value, or <see langword="null"/> to omit the object properties.</param>
    /// <param name="withCaption">Whether to follow the image with a <c>Caption</c>-styled paragraph carrying a <c>SEQ</c> field.</param>
    /// <param name="heading">A preceding <c>Heading 1</c> paragraph's text, or <see langword="null"/> to omit it.</param>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     The <c>wp:docPr/@name</c> is deliberately set to the auto-generated placeholder
    ///     <c>Picture 1</c> so a test proves the policy never reads that attribute. Side effect: adds
    ///     an image part to the main document part.
    /// </remarks>
    public static byte[] DocumentWithConfiguredImage(
        string? description = null,
        string? title = null,
        string? pictureName = null,
        bool withCaption = false,
        string? heading = null) => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        if (heading is not null)
        {
            body.AppendChild(StyledParagraph(heading, "Heading1"));
        }

        var relId = AddImagePart(mainPart, PngBytes(), ImagePartType.Png);
        var imageParagraph = new W.Paragraph();
        imageParagraph.AppendChild(ConfiguredDrawingRun(relId, description, title, pictureName));
        body.AppendChild(imageParagraph);

        if (withCaption)
        {
            body.AppendChild(CaptionParagraphWithSeq());
        }

        SetBody(mainPart, body);
        SetProperties(document, "Configured Image", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document containing a table with merged (grid-span) cells.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove merged cells are flattened and counted.</remarks>
    public static byte[] DocumentWithMergedCells() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(StyledParagraph("Merged", "Heading1"));

        var table = new W.Table();
        var headerRow = Compose(new W.TableRow(),
            Compose(new W.TableRowProperties(), new W.TableHeader()));
        headerRow.AppendChild(Cell("Name"));
        headerRow.AppendChild(Cell("Value"));
        table.AppendChild(headerRow);

        var spanRow = new W.TableRow();
        var spannedCell = Cell("Spans two columns");
        var cellProps = Compose(new W.TableCellProperties(), new W.GridSpan { Val = 2 });
        spannedCell.InsertAt(cellProps, 0);
        spanRow.AppendChild(spannedCell);
        table.AppendChild(spanRow);

        body.AppendChild(table);
        SetBody(mainPart, body);
        SetProperties(document, "Merged Cells Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document with a header carrying a revision and a footer carrying only a page number.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove document control survives while page furniture is omitted silently.</remarks>
    public static byte[] EngineeringStyleDocument() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(StyledParagraph("Control Board Resources", "Title"));
        body.AppendChild(TextParagraph("Body content for the engineering document."));

        var headerId = AddHeader(mainPart, TextParagraph("Document DOC-42 Revision 2.1 CONFIDENTIAL"));
        var footerId = AddFooter(mainPart, PageNumberParagraph());
        body.AppendChild(SectionProperties(headerId, footerId));

        SetBody(mainPart, body);
        SetProperties(document, "Control Board Resources", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document whose only header carries nothing but a page-number field.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove a pure-furniture header is omitted and the document-control section is not emitted.</remarks>
    public static byte[] DocumentWithPageNumberFooterOnly() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(StyledParagraph("Report", "Title"));
        body.AppendChild(TextParagraph("Body content."));
        var footerId = AddFooter(mainPart, PageNumberParagraph());
        body.AppendChild(SectionProperties(null, footerId));
        SetBody(mainPart, body);
        SetProperties(document, "Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a two-section document that references the identical header from both sections.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove an identical header across sections is emitted once.</remarks>
    public static byte[] DocumentWithIdenticalHeaderAcrossSections() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        var headerId = AddHeader(mainPart, TextParagraph("Shared Revision A.1"));

        var firstParagraph = TextParagraph("First section body.");
        firstParagraph.InsertAt(Compose(new W.ParagraphProperties(), SectionProperties(headerId, null)), 0);
        body.AppendChild(firstParagraph);

        body.AppendChild(TextParagraph("Second section body."));
        body.AppendChild(SectionProperties(headerId, null));

        SetBody(mainPart, body);
        SetProperties(document, "Two Section Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document whose header contains a logo image identical to a body image.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove a header logo is deduplicated against the same image in the body.</remarks>
    public static byte[] DocumentWithHeaderLogo() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(StyledParagraph("With Logo", "Title"));
        body.AppendChild(ImageParagraph(mainPart, "body-logo"));

        var headerPart = mainPart.AddNewPart<HeaderPart>();
        var header = new W.Header();
        header.AppendChild(TextParagraph("Header text"));
        header.AppendChild(HeaderImageParagraph(headerPart, "header-logo"));
        headerPart.Header = header;
        var headerId = mainPart.GetIdOfPart(headerPart);

        body.AppendChild(SectionProperties(headerId, null));
        SetBody(mainPart, body);
        SetProperties(document, "Logo Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document with tracked insertions and deletions.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove the accepted view (insertions kept, deletions dropped) and the revision count.</remarks>
    public static byte[] DocumentWithTrackedChanges() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        var paragraph = new W.Paragraph();
        paragraph.AppendChild(Run("Kept "));

        var inserted = new W.InsertedRun { Author = "Editor", Id = "1" };
        inserted.AppendChild(Run("inserted-text"));
        paragraph.AppendChild(inserted);

        var deleted = new W.DeletedRun { Author = "Editor", Id = "2" };
        var deletedRun = new W.Run();
        deletedRun.AppendChild(new W.DeletedText("removed-text"));
        deleted.AppendChild(deletedRun);
        paragraph.AppendChild(deleted);

        body.AppendChild(paragraph);
        SetBody(mainPart, body);
        SetProperties(document, "Tracked Changes Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a tracked-change run container of the requested type with author and date.
    /// </summary>
    /// <typeparam name="T">The run-level revision type (insertion, deletion, or move).</typeparam>
    /// <param name="id">The revision id.</param>
    /// <param name="author">The revision author.</param>
    /// <param name="date">The revision date as an ISO 8601 UTC string.</param>
    /// <param name="children">The runs inside the revision.</param>
    /// <returns>The revision element.</returns>
    /// <remarks>Pure apart from allocation.</remarks>
    private static T Revision<T>(string id, string author, string date, params OpenXmlElement[] children)
        where T : W.RunTrackChangeType, new()
    {
        var element = new T { Id = id, Author = author, Date = DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal) };
        foreach (var child in children)
        {
            element.AppendChild(child);
        }

        return element;
    }

    /// <summary>
    ///     Builds a run whose text is deleted (<c>w:delText</c>).
    /// </summary>
    /// <param name="text">The deleted text.</param>
    /// <returns>The run element.</returns>
    /// <remarks>Pure.</remarks>
    private static W.Run DeletedTextRun(string text)
    {
        var run = new W.Run();
        run.AppendChild(new W.DeletedText(text) { Space = SpaceProcessingModeValues.Preserve });
        return run;
    }

    /// <summary>
    ///     Builds a run with strike, double strike, or underline formatting.
    /// </summary>
    /// <param name="text">The run text.</param>
    /// <param name="strike">Whether to strike the run through.</param>
    /// <param name="doubleStrike">Whether to double-strike the run.</param>
    /// <param name="underline">Whether to underline the run.</param>
    /// <returns>The run element.</returns>
    /// <remarks>Pure.</remarks>
    private static W.Run FormattedRun(string text, bool strike = false, bool doubleStrike = false, bool underline = false)
    {
        var run = Run(text);
        var properties = new W.RunProperties();
        if (strike)
        {
            properties.AppendChild(new W.Strike());
        }

        if (doubleStrike)
        {
            properties.AppendChild(new W.DoubleStrike());
        }

        if (underline)
        {
            properties.AppendChild(new W.Underline { Val = W.UnderlineValues.Single });
        }

        run.PrependChild(properties);
        return run;
    }

    /// <summary>
    ///     Builds a paragraph whose paragraph mark carries a tracked insertion or deletion.
    /// </summary>
    /// <param name="deleted">Whether the mark is deleted (otherwise inserted).</param>
    /// <param name="style">An optional paragraph style id.</param>
    /// <param name="children">The paragraph content.</param>
    /// <returns>The paragraph element.</returns>
    /// <remarks>Pure apart from allocation.</remarks>
    private static W.Paragraph ParagraphWithTrackedMark(bool deleted, string? style, params OpenXmlElement[] children)
    {
        var paragraph = new W.Paragraph();
        var properties = new W.ParagraphProperties();
        if (style is not null)
        {
            properties.AppendChild(new W.ParagraphStyleId { Val = style });
        }

        var markProperties = new W.ParagraphMarkRunProperties();
        if (deleted)
        {
            markProperties.AppendChild(new W.Deleted { Id = "90", Author = "Bob", Date = DateTime.Parse("2026-01-05T10:30:00Z", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal) });
        }
        else
        {
            markProperties.AppendChild(new W.Inserted { Id = "91", Author = "Alice", Date = DateTime.Parse("2026-01-02T09:00:00Z", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal) });
        }

        properties.AppendChild(markProperties);
        paragraph.AppendChild(properties);
        foreach (var child in children)
        {
            paragraph.AppendChild(child);
        }

        return paragraph;
    }

    /// <summary>
    ///     Builds a redline document: two authors, an insertion and a deletion, manual strike and
    ///     underline formatting, and an underline inside a tracked insertion. All text is invented.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove markup rendering, the strike and underline convention, and the reporting.</remarks>
    public static byte[] DocumentWithRedline() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(StyledParagraph("Scope", "Heading1"));

        var first = new W.Paragraph();
        first.AppendChild(Run("Keep "));
        first.AppendChild(Revision<W.InsertedRun>("1", "Alice", "2026-01-02T09:00:00Z", Run("added words")));
        first.AppendChild(Revision<W.DeletedRun>("2", "Bob", "2026-01-05T10:30:00Z", DeletedTextRun("dropped words")));
        body.AppendChild(first);

        var second = new W.Paragraph();
        second.AppendChild(FormattedRun("underlined", underline: true));
        second.AppendChild(Run(" "));
        second.AppendChild(FormattedRun("struck", strike: true));
        second.AppendChild(Run(" "));
        second.AppendChild(FormattedRun("double", doubleStrike: true));
        body.AppendChild(second);

        var third = new W.Paragraph();
        third.AppendChild(Revision<W.InsertedRun>("3", "Alice", "2026-01-02T09:05:00Z", FormattedRun("quiet", underline: true)));
        body.AppendChild(third);

        SetBody(mainPart, body);
        SetProperties(document, "Redline Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document with a deleted paragraph mark on a heading-styled paragraph, followed by
    ///     a body paragraph, so accepting the change merges the two.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     Regression fixture: the merged content must not become a heading that swallows the next
    ///     paragraph, nor lose either half.
    /// </remarks>
    public static byte[] DocumentWithDeletedParagraphMark() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(ParagraphWithTrackedMark(true, "Heading1", Run("First half ")));
        body.AppendChild(TextParagraph("second half"));
        body.AppendChild(TextParagraph("Unrelated paragraph."));
        SetBody(mainPart, body);
        SetProperties(document, "Merged Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document with an inserted paragraph mark and a move (source and destination).
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Moves render as a deletion at the source and an insertion at the destination.</remarks>
    public static byte[] DocumentWithMoveAndInsertedMark() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        var source = new W.Paragraph();
        source.AppendChild(Revision<W.MoveFromRun>("10", "Alice", "2026-02-01T08:00:00Z", DeletedTextRun("relocated clause")));
        body.AppendChild(source);
        body.AppendChild(ParagraphWithTrackedMark(false, null, Run("Stable sentence.")));
        var destination = new W.Paragraph();
        destination.AppendChild(Revision<W.MoveToRun>("11", "Alice", "2026-02-01T08:00:00Z", Run("relocated clause")));
        body.AppendChild(destination);
        SetBody(mainPart, body);
        SetProperties(document, "Moved Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document whose only tracked change is a run formatting change.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Formatting-only changes are counted and listed but cannot be marked inline.</remarks>
    public static byte[] DocumentWithFormattingChangeOnly() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        var paragraph = new W.Paragraph();
        var run = Run("Reformatted text");
        var properties = new W.RunProperties(new W.Bold());
        properties.AppendChild(new W.RunPropertiesChange(new W.PreviousRunProperties())
        {
            Id = "20",
            Author = "Carol",
            Date = DateTime.Parse("2026-03-03T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal)
        });
        run.PrependChild(properties);
        paragraph.AppendChild(run);
        body.AppendChild(paragraph);
        SetBody(mainPart, body);
        SetProperties(document, "Formatting Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document with a table whose second row is a tracked deletion and third row a tracked insertion.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove row-level revisions in markup and accepted modes.</remarks>
    public static byte[] DocumentWithRevisedTableRows() => BuildDocx((document, mainPart) =>
    {
        static W.TableRow Row(string a, string b, OpenXmlElement? tracked)
        {
            var row = new W.TableRow();
            if (tracked is not null)
            {
                row.AppendChild(new W.TableRowProperties(tracked));
            }

            row.AppendChild(Cell(a));
            row.AppendChild(Cell(b));
            return row;
        }

        var table = new W.Table();
        table.AppendChild(Row("Item", "Status", null));
        table.AppendChild(Row("Gamma", "retired", new W.Deleted { Id = "30", Author = "Dana", Date = DateTime.Parse("2026-04-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal) }));
        table.AppendChild(Row("Delta", "added", new W.Inserted { Id = "31", Author = "Dana", Date = DateTime.Parse("2026-04-02T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal) }));
        var body = new W.Body();
        body.AppendChild(table);
        SetBody(mainPart, body);
        SetProperties(document, "Table Redline", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document with a revision in a header and another inside a footnote body.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove the scan covers headers and footnotes.</remarks>
    public static byte[] DocumentWithHeaderAndFootnoteRevisions() => BuildDocx((document, mainPart) =>
    {
        var footnotesPart = mainPart.AddNewPart<FootnotesPart>();
        var footnotes = new W.Footnotes();
        var footnote = new W.Footnote { Id = 1 };
        var footnoteParagraph = new W.Paragraph();
        footnoteParagraph.AppendChild(Revision<W.DeletedRun>("40", "Erin", "2026-05-01T00:00:00Z", DeletedTextRun("old note")));
        footnote.AppendChild(footnoteParagraph);
        footnotes.AppendChild(footnote);
        footnotesPart.Footnotes = footnotes;

        var headerParagraph = new W.Paragraph();
        headerParagraph.AppendChild(Run("Header "));
        headerParagraph.AppendChild(Revision<W.InsertedRun>("41", "Erin", "2026-05-02T00:00:00Z", Run("added")));
        var headerId = AddHeader(mainPart, headerParagraph);

        var paragraph = new W.Paragraph();
        paragraph.AppendChild(Run("Claim"));
        var referenceRun = new W.Run();
        referenceRun.AppendChild(new W.FootnoteReference { Id = 1 });
        paragraph.AppendChild(referenceRun);

        var body = new W.Body();
        body.AppendChild(paragraph);
        body.AppendChild(SectionProperties(headerId, null));
        SetBody(mainPart, body);
        SetProperties(document, "Header Footnote Redline", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document with a deleted complex field whose cached result is deleted text.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Proves the deleted field instruction is never rendered as content.</remarks>
    public static byte[] DocumentWithDeletedField() => BuildDocx((document, mainPart) =>
    {
        var begin = new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Begin });
        var instruction = new W.Run(new W.DeletedFieldCode(" REF hidden-bookmark ") { Space = SpaceProcessingModeValues.Preserve });
        var separate = new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Separate });
        var result = DeletedTextRun("field result");
        var end = new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.End });

        var paragraph = new W.Paragraph();
        paragraph.AppendChild(Run("See "));
        paragraph.AppendChild(Revision<W.DeletedRun>("50", "Frank", "2026-06-01T00:00:00Z", begin, instruction, separate, result, end));
        var body = new W.Body();
        body.AppendChild(paragraph);
        SetBody(mainPart, body);
        SetProperties(document, "Field Redline", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document with a <c>w:object</c> whose preview is a VML image part, plus a
    ///     <c>w:pict</c> picture and an <c>mc:AlternateContent</c> drawing.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove legacy object previews are extracted rather than silently dropped.</remarks>
    public static byte[] DocumentWithLegacyObjectImages() => BuildDocx((document, mainPart) =>
    {
        var objectRelId = AddImagePart(mainPart, EmfBytes(), ImagePartType.Emf);
        var pictRelId = AddImagePart(mainPart, PngBytes(), ImagePartType.Png);
        var alternateRelId = AddImagePart(mainPart, [0x01, 0x02, 0x03, 0x04, 0x05], ImagePartType.Jpeg);

        var objectRun = new W.Run(new W.EmbeddedObject(
            new DocumentFormat.OpenXml.Vml.Shape(new DocumentFormat.OpenXml.Vml.ImageData { RelationshipId = objectRelId })));
        var pictRun = new W.Run(new W.Picture(
            new DocumentFormat.OpenXml.Vml.Shape(new DocumentFormat.OpenXml.Vml.ImageData { RelationshipId = pictRelId })));
        var alternate = new AlternateContent(
            new AlternateContentChoice(BuildDrawingRun(alternateRelId, "chosen")) { Requires = "w" },
            new AlternateContentFallback(new W.Run(new W.Picture(
                new DocumentFormat.OpenXml.Vml.Shape(new DocumentFormat.OpenXml.Vml.ImageData { RelationshipId = pictRelId })))));
        var alternateRun = new W.Run(alternate);

        var body = new W.Body();
        body.AppendChild(TextParagraph("Embedded things"));
        body.AppendChild(new W.Paragraph(objectRun));
        body.AppendChild(new W.Paragraph(pictRun));
        body.AppendChild(new W.Paragraph(alternateRun));
        SetBody(mainPart, body);
        SetProperties(document, "Object Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document whose header and footer each carry a <c>w:pict</c> preview whose image
    ///     relationship lives in that header or footer part, not in the main part.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Synthetic. Used to prove legacy pictures are resolved against their containing part.</remarks>
    public static byte[] DocumentWithHeaderAndFooterPictPreviews() => BuildDocx((document, mainPart) =>
    {
        var headerPart = mainPart.AddNewPart<HeaderPart>();
        var headerImage = headerPart.AddImagePart(ImagePartType.Png);
        WritePart(headerImage, PngBytes());
        var header = new W.Header();
        header.AppendChild(new W.Paragraph(new W.Run(new W.Picture(
            new DocumentFormat.OpenXml.Vml.Shape(new DocumentFormat.OpenXml.Vml.ImageData
            {
                RelationshipId = headerPart.GetIdOfPart(headerImage)
            })))));
        headerPart.Header = header;

        var footerPart = mainPart.AddNewPart<FooterPart>();
        var footerImage = footerPart.AddImagePart(ImagePartType.Emf);
        WritePart(footerImage, EmfBytes());
        var footer = new W.Footer();
        footer.AppendChild(new W.Paragraph(new W.Run(new W.Picture(
            new DocumentFormat.OpenXml.Vml.Shape(new DocumentFormat.OpenXml.Vml.ImageData
            {
                RelationshipId = footerPart.GetIdOfPart(footerImage)
            })))));
        footerPart.Footer = footer;

        var body = new W.Body();
        body.AppendChild(TextParagraph("Body text."));
        body.AppendChild(SectionProperties(mainPart.GetIdOfPart(headerPart), mainPart.GetIdOfPart(footerPart)));
        SetBody(mainPart, body);
        SetProperties(document, "Pict Furniture", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document whose first footnote reference is tracked-deleted and whose second,
    ///     surviving footnote carries a tracked insertion.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     Synthetic. Used to prove the accepted view numbers the surviving footnote <c>[^1]</c>
    ///     while the markup view numbers it <c>[^2]</c>, in both the markdown and the locations.
    /// </remarks>
    public static byte[] DocumentWithDeletedFootnoteReferenceBeforeSurvivor() => BuildDocx((document, mainPart) =>
    {
        var footnotesPart = mainPart.AddNewPart<FootnotesPart>();
        var footnotes = new W.Footnotes();
        var removed = new W.Footnote { Id = 1 };
        removed.AppendChild(TextParagraph("removed note"));
        var kept = new W.Footnote { Id = 2 };
        var keptParagraph = new W.Paragraph();
        keptParagraph.AppendChild(Run("kept note "));
        keptParagraph.AppendChild(Revision<W.InsertedRun>("60", "Gina", "2026-07-01T00:00:00Z", Run("addition")));
        kept.AppendChild(keptParagraph);
        footnotes.AppendChild(removed);
        footnotes.AppendChild(kept);
        footnotesPart.Footnotes = footnotes;

        var paragraph = new W.Paragraph();
        paragraph.AppendChild(Run("Claim"));
        paragraph.AppendChild(Revision<W.DeletedRun>("61", "Gina", "2026-07-01T00:00:00Z",
            new W.Run(new W.FootnoteReference { Id = 1 })));
        paragraph.AppendChild(new W.Run(new W.FootnoteReference { Id = 2 }));

        var body = new W.Body();
        body.AppendChild(paragraph);
        SetBody(mainPart, body);
        SetProperties(document, "Deleted Footnote Reference", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document with a table whose second cell is a tracked cell deletion holding text.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Synthetic. Used to prove the accepted view does not quote a deleted cell's text.</remarks>
    public static byte[] DocumentWithDeletedCell() => BuildDocx((document, mainPart) =>
    {
        var deletedCell = Cell("confidential-old-value");
        deletedCell.InsertAt(new W.TableCellProperties(new W.CellDeletion
        {
            Id = "70",
            Author = "Hal",
            Date = DateTime.Parse("2026-08-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal)
        }), 0);

        var row = new W.TableRow();
        row.AppendChild(Cell("Keep"));
        row.AppendChild(deletedCell);
        var table = new W.Table();
        table.AppendChild(row);

        var body = new W.Body();
        body.AppendChild(table);
        SetBody(mainPart, body);
        SetProperties(document, "Deleted Cell", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document carrying a single author-attributed comment anchored, with real range
    ///     markers, over a specific run beneath a specific heading.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     Used to prove a comment's author, text, and resolved location hint survive extraction and
    ///     reach the review-comments artifact. The anchor markers are genuine
    ///     <c>w:commentRangeStart</c>/<c>w:commentRangeEnd</c>/<c>w:commentReference</c> elements, so
    ///     the location hint is exercised exactly as a real document would exercise it.
    /// </remarks>
    public static byte[] DocumentWithComment() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(StyledParagraph("Overview", "Heading1"));
        body.AppendChild(RangeCommentedParagraph("1", "Body with a comment anchor."));
        SetBody(mainPart, body);

        var commentsPart = mainPart.AddNewPart<WordprocessingCommentsPart>();
        var comments = new W.Comments();
        comments.AppendChild(Comment("1", "Reviewer", "Please clarify this section."));
        commentsPart.Comments = comments;

        SetProperties(document, "Commented Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document whose three comments are anchored three different ways: a bracketed
    ///     range under one heading, a bare reference point under another, and no markers at all.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     Used to prove each comment's location hint resolves independently and degrades honestly.
    ///     The first comment's anchored run is deliberately longer than the snippet bound so the
    ///     ellipsizing is exercised; the third comment exists only in the comments part, as it would
    ///     in a document whose anchored text was later deleted.
    /// </remarks>
    public static byte[] DocumentWithAnchoredComments() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(StyledParagraph("Scope", "Heading1"));
        body.AppendChild(RangeCommentedParagraph(
            "1", "The quick brown fox jumps over the lazy dog and keeps running far beyond the fence."));
        body.AppendChild(StyledParagraph("Limitations", "Heading1"));
        body.AppendChild(PointCommentedParagraph("2", "Second section body."));
        SetBody(mainPart, body);

        var commentsPart = mainPart.AddNewPart<WordprocessingCommentsPart>();
        var comments = new W.Comments();
        comments.AppendChild(Comment("1", "Alice", "Clarify the scope."));
        comments.AppendChild(Comment("2", "Bob", "Note the limitation."));
        comments.AppendChild(Comment("3", "Carol", "Orphaned remark."));
        commentsPart.Comments = comments;

        SetProperties(document, "Anchored Comments Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document carrying a schema-valid comment with no runs alongside a normal
    ///     author-attributed comment on the same document.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     An empty <c>w:comment</c> is what Word leaves behind when a reviewer inserts a comment
    ///     and types nothing, or when every run in a comment is removed as a tracked deletion. It is
    ///     paired with a real comment here so a test can prove the empty one costs nothing: the
    ///     document still extracts and the real remark still reaches the review-comments artifact.
    /// </remarks>
    public static byte[] DocumentWithEmptyAndRealComments() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(StyledParagraph("Findings", "Heading1"));
        body.AppendChild(RangeCommentedParagraph("1", "Body text that must survive extraction."));
        body.AppendChild(PointCommentedParagraph("2", "A second paragraph."));
        SetBody(mainPart, body);

        var commentsPart = mainPart.AddNewPart<WordprocessingCommentsPart>();
        var comments = new W.Comments();
        comments.AppendChild(Comment("1", "Reviewer", "Please clarify this section."));
        comments.AppendChild(new W.Comment { Id = "2", Author = "Silent Reviewer" });
        commentsPart.Comments = comments;

        SetProperties(document, "Partly Commented Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document whose only comment carries a picture and no text at all.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     A reviewer who pastes a screenshot into a comment and types nothing leaves exactly this
    ///     shape. The remark is real but carries no words this backend can render, which is the
    ///     narrow case the extraction note exists for — distinct from a comment nobody ever typed
    ///     into, where nothing was lost.
    /// </remarks>
    public static byte[] DocumentWithImageOnlyComment() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(StyledParagraph("Review", "Heading1"));
        body.AppendChild(RangeCommentedParagraph("1", "The passage the screenshot annotates."));
        SetBody(mainPart, body);

        var commentsPart = mainPart.AddNewPart<WordprocessingCommentsPart>();
        var comments = new W.Comments();
        var comment = new W.Comment { Id = "1", Author = "Reviewer" };
        comment.AppendChild(ImageParagraph(mainPart, "comment-screenshot"));
        comments.AppendChild(comment);
        commentsPart.Comments = comments;

        SetProperties(document, "Picture Comment Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a paragraph whose text run is bracketed by a comment range and closed by the
    ///     comment's reference marker.
    /// </summary>
    /// <param name="commentId">The comment id shared with the comments part.</param>
    /// <param name="text">The anchored run text.</param>
    /// <returns>The paragraph element.</returns>
    /// <remarks>This is the element shape Word itself writes for a comment attached to selected text. Pure.</remarks>
    private static W.Paragraph RangeCommentedParagraph(string commentId, string text)
    {
        var paragraph = new W.Paragraph();
        paragraph.AppendChild(new W.CommentRangeStart { Id = commentId });
        paragraph.AppendChild(Run(text));
        paragraph.AppendChild(new W.CommentRangeEnd { Id = commentId });
        paragraph.AppendChild(CommentReferenceRun(commentId));
        return paragraph;
    }

    /// <summary>
    ///     Builds a paragraph carrying a comment reference point with no bracketing range.
    /// </summary>
    /// <param name="commentId">The comment id shared with the comments part.</param>
    /// <param name="text">The paragraph text.</param>
    /// <returns>The paragraph element.</returns>
    /// <remarks>This is the shape left behind when a comment's anchored range is removed but its reference survives. Pure.</remarks>
    private static W.Paragraph PointCommentedParagraph(string commentId, string text)
    {
        var paragraph = new W.Paragraph();
        paragraph.AppendChild(Run(text));
        paragraph.AppendChild(CommentReferenceRun(commentId));
        return paragraph;
    }

    /// <summary>
    ///     Builds the run that carries a comment's reference marker.
    /// </summary>
    /// <param name="commentId">The comment id shared with the comments part.</param>
    /// <returns>The run element.</returns>
    /// <remarks>Pure.</remarks>
    private static W.Run CommentReferenceRun(string commentId)
    {
        var run = new W.Run();
        run.AppendChild(new W.CommentReference { Id = commentId });
        return run;
    }

    /// <summary>
    ///     Builds one comment definition for the comments part.
    /// </summary>
    /// <param name="id">The comment id cross-referenced by the body's anchor markers.</param>
    /// <param name="author">The comment author.</param>
    /// <param name="text">The comment body text.</param>
    /// <returns>The comment element.</returns>
    /// <remarks>Pure.</remarks>
    private static W.Comment Comment(string id, string author, string text)
    {
        var comment = new W.Comment { Id = id, Author = author };
        comment.AppendChild(TextParagraph(text));
        return comment;
    }

    /// <summary>
    ///     Builds a document with two top-level headings for per-part splitting.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove per-part mode splits at every Heading 1.</remarks>
    public static byte[] DocumentWithTwoSections() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(StyledParagraph("Introduction", "Heading1"));
        body.AppendChild(TextParagraph("Introduction body."));
        body.AppendChild(StyledParagraph("Details", "Heading1"));
        body.AppendChild(TextParagraph("Details body."));
        SetBody(mainPart, body);
        SetProperties(document, "Two Part Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a title-only document with an empty body.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove an empty document degrades with an honest no-text gap while staying self-identifying.</remarks>
    public static byte[] EmptyDocument() => BuildDocx((document, mainPart) =>
    {
        SetBody(mainPart, new W.Body());
        SetProperties(document, "Empty Report", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document that declares no title, author, or extended properties.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Proves a reader reports nothing where the document declares nothing.</remarks>
    public static byte[] DocumentWithoutMetadata() => BuildDocx((_, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(TextParagraph("A paragraph in a document that declares no metadata."));
        SetBody(mainPart, body);
    });

    /// <summary>
    ///     Builds a document declaring a producer page count in its extended properties.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove the producer-reported page count is surfaced and never computed.</remarks>
    public static byte[] DocumentWithPageCount() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(TextParagraph("Body content."));
        SetBody(mainPart, body);
        SetProperties(document, "Paged Report", "DocDown Test Suite");

        var appPart = document.AddExtendedFilePropertiesPart();
        var properties = new DocumentFormat.OpenXml.ExtendedProperties.Properties();
        properties.AppendChild(new DocumentFormat.OpenXml.ExtendedProperties.Pages("7"));
        appPart.Properties = properties;
    });

    /// <summary>
    ///     Builds a table element with a marked header row and two body rows.
    /// </summary>
    /// <returns>The table element.</returns>
    /// <remarks>Header-marked so no assumed-header diagnostic is raised. Pure.</remarks>
    private static W.Table TableWithHeader()
    {
        var table = new W.Table();
        var header = Compose(new W.TableRow(), Compose(new W.TableRowProperties(), new W.TableHeader()));
        header.AppendChild(Cell("Component"));
        header.AppendChild(Cell("Status"));
        table.AppendChild(header);

        var row1 = new W.TableRow();
        row1.AppendChild(Cell("Alpha"));
        row1.AppendChild(Cell("Ready"));
        table.AppendChild(row1);

        var row2 = new W.TableRow();
        row2.AppendChild(Cell("Beta"));
        row2.AppendChild(Cell("Pending"));
        table.AppendChild(row2);

        return table;
    }

    /// <summary>
    ///     Builds a document containing a table whose header row carries a <c>w:tblHeader
    ///     w:val="true"</c> attribute, the literal spelling Word itself writes, rather than the
    ///     stricter "on"/"off" the Open XML SDK's typed accessor expects.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     Regression fixture: the OOXML ST_OnOff schema permits "true"/"false"/"1"/"0" alongside
    ///     "on"/"off", but <see cref="W.TableHeader"/>'s <c>Val</c> is typed as
    ///     <c>EnumValue&lt;OnOffOnlyValues&gt;</c>, which only recognizes "on"/"off" and throws
    ///     <see cref="FormatException"/> on the wider spelling if read through its strongly typed
    ///     <c>Value</c> accessor.
    /// </remarks>
    public static byte[] DocumentWithTrueSpelledHeaderRow() =>
        DocumentWithRawHeaderRowValue("true", "True-Spelled Header");

    /// <summary>
    ///     Builds a document containing a table whose header row carries a malformed
    ///     <c>w:tblHeader w:val="bogus"</c> attribute, matching none of the six ST_OnOff spellings.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     Regression fixture: proves a value outside the ST_OnOff set is treated as
    ///     <see langword="false"/> rather than silently misreported as a header row.
    /// </remarks>
    public static byte[] DocumentWithMalformedHeaderRowValue() =>
        DocumentWithRawHeaderRowValue("bogus", "Malformed Header");

    /// <summary>
    ///     Builds a document containing a table whose header row's <c>w:tblHeader</c> element
    ///     carries the given raw <c>w:val</c> attribute text, written without validation.
    /// </summary>
    /// <param name="rawVal">The raw attribute text to write, without validation.</param>
    /// <param name="title">The document title.</param>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     Writes the attribute's <see cref="OpenXmlSimpleType.InnerText"/> directly, bypassing the
    ///     Open XML SDK's strict enum parsing so any spelling — valid or not — can be synthesized
    ///     without the builder itself throwing. Pure.
    /// </remarks>
    private static byte[] DocumentWithRawHeaderRowValue(string rawVal, string title) => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(StyledParagraph(title, "Heading1"));

        var table = new W.Table();
        var header = Compose(new W.TableRow(), Compose(new W.TableRowProperties(), new W.TableHeader()));
        header.GetFirstChild<W.TableRowProperties>()!.GetFirstChild<W.TableHeader>()!.Val =
            new EnumValue<W.OnOffOnlyValues> { InnerText = rawVal };
        header.AppendChild(Cell("Component"));
        header.AppendChild(Cell("Status"));
        table.AppendChild(header);

        var row = new W.TableRow();
        row.AppendChild(Cell("Alpha"));
        row.AppendChild(Cell("Ready"));
        table.AppendChild(row);

        body.AppendChild(table);
        SetBody(mainPart, body);
        SetProperties(document, title, "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document whose single table cell holds a nested table with a pipe in one cell.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove a flattened nested table never splits its enclosing cell.</remarks>
    public static byte[] DocumentWithNestedTableContainingPipe() => BuildDocx((document, mainPart) =>
    {
        var inner = new W.Table();
        var innerRow = new W.TableRow();
        innerRow.AppendChild(Cell("left|part"));
        innerRow.AppendChild(Cell("right"));
        inner.AppendChild(innerRow);

        var outerCell = new W.TableCell();
        outerCell.AppendChild(TextParagraph("outer"));
        outerCell.AppendChild(inner);
        outerCell.AppendChild(new W.Paragraph());

        var outerRow = new W.TableRow();
        outerRow.AppendChild(outerCell);
        outerRow.AppendChild(Cell("beside"));
        var table = new W.Table();
        table.AppendChild(outerRow);

        var body = new W.Body();
        body.AppendChild(table);
        SetBody(mainPart, body);
        SetProperties(document, "Nested", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a two-section document whose headers carry identical text but different logo images.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove header deduplication compares images as well as text.</remarks>
    public static byte[] DocumentWithSameHeaderTextDifferentImages() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        var firstId = AddHeaderWithImage(mainPart, ImagePartType.Png, PngBytes());
        var secondId = AddHeaderWithImage(mainPart, ImagePartType.Emf, EmfBytes());

        var firstParagraph = TextParagraph("First section body.");
        firstParagraph.InsertAt(Compose(new W.ParagraphProperties(), SectionProperties(firstId, null)), 0);
        body.AppendChild(firstParagraph);
        body.AppendChild(TextParagraph("Second section body."));
        body.AppendChild(SectionProperties(secondId, null));

        SetBody(mainPart, body);
        SetProperties(document, "Two Logos", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document with one external hyperlink whose target contains parentheses.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove a link destination cannot end its markdown link early.</remarks>
    public static byte[] DocumentWithParenthesizedHyperlink() => BuildDocx((document, mainPart) =>
    {
        var relationship = mainPart.AddHyperlinkRelationship(new Uri("https://example.com/wiki/Topic_(draft)"), true);
        var hyperlink = new W.Hyperlink { Id = relationship.Id };
        hyperlink.AppendChild(Run("the topic"));
        var paragraph = new W.Paragraph();
        paragraph.AppendChild(hyperlink);

        var body = new W.Body();
        body.AppendChild(paragraph);
        SetBody(mainPart, body);
        SetProperties(document, "Links", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document with a line break inside one paragraph, a second paragraph holding a
    ///     page break, and a final paragraph.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove a line break is a hard break and a page break becomes a page-break block.</remarks>
    public static byte[] DocumentWithLineAndPageBreaks() => BuildDocx((document, mainPart) =>
    {
        var broken = new W.Paragraph();
        var run = new W.Run();
        run.AppendChild(new W.Text("first line") { Space = SpaceProcessingModeValues.Preserve });
        run.AppendChild(new W.Break());
        run.AppendChild(new W.Text("second line") { Space = SpaceProcessingModeValues.Preserve });
        broken.AppendChild(run);

        var paged = new W.Paragraph();
        var pageRun = new W.Run();
        pageRun.AppendChild(new W.Text("before page") { Space = SpaceProcessingModeValues.Preserve });
        pageRun.AppendChild(new W.Break { Type = W.BreakValues.Page });
        paged.AppendChild(pageRun);

        var body = new W.Body();
        body.AppendChild(broken);
        body.AppendChild(paged);
        body.AppendChild(TextParagraph("after page"));
        SetBody(mainPart, body);
        SetProperties(document, "Breaks", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document with one footnote reference and the matching footnote body.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove a footnote becomes a numbered marker and a Footnotes section entry.</remarks>
    public static byte[] DocumentWithFootnote() => BuildDocx((document, mainPart) =>
    {
        var footnotesPart = mainPart.AddNewPart<FootnotesPart>();
        var footnotes = new W.Footnotes();
        var separator = new W.Footnote { Type = W.FootnoteEndnoteValues.Separator, Id = -1 };
        separator.AppendChild(TextParagraph("separator"));
        footnotes.AppendChild(separator);
        var footnote = new W.Footnote { Id = 1 };
        footnote.AppendChild(TextParagraph("The footnote body."));
        footnotes.AppendChild(footnote);
        footnotesPart.Footnotes = footnotes;

        var paragraph = new W.Paragraph();
        paragraph.AppendChild(Run("Claim with a note"));
        var referenceRun = new W.Run();
        referenceRun.AppendChild(new W.FootnoteReference { Id = 1 });
        paragraph.AppendChild(referenceRun);

        var body = new W.Body();
        body.AppendChild(paragraph);
        SetBody(mainPart, body);
        SetProperties(document, "Footnoted", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a package that is a valid Open XML package but has no main document part.
    /// </summary>
    /// <returns>The package bytes.</returns>
    /// <remarks>Used to prove the reader raises <c>WordExtractionException</c> rather than a null fault.</remarks>
    public static byte[] PackageWithoutMainPart()
    {
        using var stream = new MemoryStream();
        using (var archive = new System.IO.Compression.ZipArchive(
            stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            var types = archive.CreateEntry("[Content_Types].xml");
            using (var writer = new StreamWriter(types.Open()))
            {
                writer.Write(
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>"
                    + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                    + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
                    + "</Types>");
            }

            var rels = archive.CreateEntry("_rels/.rels");
            using (var writer = new StreamWriter(rels.Open()))
            {
                writer.Write(
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>"
                    + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"/>");
            }
        }

        return stream.ToArray();
    }

    /// <summary>
    ///     Builds a document embedding two DrawingML charts.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove the chart note counts and pluralizes correctly.</remarks>
    public static byte[] DocumentWithTwoCharts() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        for (var index = 0; index < 2; index++)
        {
            var chartPart = mainPart.AddNewPart<ChartPart>();
            using (var stream = chartPart.GetStream(FileMode.Create, FileAccess.Write))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(MinimalChartXml);
            }

            body.AppendChild(ChartParagraph(mainPart.GetIdOfPart(chartPart)));
        }

        SetBody(mainPart, body);
        SetProperties(document, "Two Charts", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document whose core properties carry a subject, keywords, and a last-modified-by name.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used to prove the reader maps the package core properties into the shared metadata.</remarks>
    public static byte[] DocumentWithCoreProperties() => BuildDocx((document, mainPart) =>
    {
        var body = new W.Body();
        body.AppendChild(TextParagraph("Body."));
        SetBody(mainPart, body);
        SetProperties(document, "Specification", "DocDown Test Suite");
        document.PackageProperties.Subject = "Interface control";
        document.PackageProperties.Keywords = "alpha, beta";
        document.PackageProperties.LastModifiedBy = "Editor Person";
    });

    /// <summary>The WordprocessingML namespace, for parts the containment fixtures write as raw XML.</summary>
    private const string WordprocessingNamespace = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>
    ///     Builds a document whose body nests the given number of tables, each inside the single cell of
    ///     the one before it.
    /// </summary>
    /// <param name="tables">The number of nested tables; at least one.</param>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     Each table adds three levels of element nesting (table, row, cell), so the main part nests
    ///     <c>3 x tables + 5</c> levels deep. One hundred tables pass the guard's limit; a thousand
    ///     reproduce the stack overflow the guard prevents. The main part is written as raw XML, because
    ///     the SDK serializes a DOM by recursion. Invented text only.
    /// </remarks>
    public static byte[] DocumentWithNestedTables(int tables) => BuildDocx((document, mainPart) =>
    {
        using (var xml = OfficePackageEditor.AsStream(
            $"<w:document xmlns:w=\"{WordprocessingNamespace}\"><w:body>"
            + NestedTablesXml(tables, "Innermost cell")
            + "</w:body></w:document>"))
        {
            mainPart.FeedData(xml);
        }

        SetProperties(document, "Nested Tables", "DocDown Test Suite");
    });

    /// <summary>The content type of a Word document's main part.</summary>
    private const string DocumentContentType =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";

    /// <summary>
    ///     Builds an ordinary document whose main part declares an image relationship to a part the
    ///     package does not contain.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     A relationship to a missing part makes the Open XML SDK fail the whole relationship map of the
    ///     main part, so not even the headers could be found without the guard. Invented content only.
    /// </remarks>
    public static byte[] DocumentWithRelationshipToMissingPart() => OfficePackageEditor.AddRelationship(
        CleanDocument(),
        DocumentContentType,
        "media/missing.png",
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image",
        System.IO.Packaging.TargetMode.Internal);

    /// <summary>
    ///     Builds a document whose main part opens with a document type declaration (DTD).
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     The declaration defines one harmless internal entity and nothing references it: the presence
    ///     of a DTD alone is what DocDown refuses. Invented text only.
    /// </remarks>
    public static byte[] DocumentWithDtd() => OfficePackageEditor.ReplaceFirstPart(
        CleanDocument(),
        DocumentContentType,
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
        + "<!DOCTYPE w:document [<!ENTITY greeting \"hello\">]>"
        + $"<w:document xmlns:w=\"{WordprocessingNamespace}\"><w:body><w:p><w:r><w:t>Body text</w:t></w:r></w:p>"
        + "</w:body></w:document>");

    /// <summary>
    ///     Builds an ordinary document with a web settings part that declares a DTD whose entity the part uses.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     No reader ever loads the web settings part, so only a guard that inspects every XML entry of
    ///     the package can see this DTD. Its entity expands to
    ///     <see cref="OfficePackageEditor.EntityExpansionText"/>, which must appear in no output.
    ///     Invented content only.
    /// </remarks>
    public static byte[] DocumentWithDtdInWebSettings() => OfficePackageEditor.AddPart(
        CleanDocument(),
        DocumentContentType,
        "/word/webSettings.xml",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.webSettings+xml",
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/webSettings",
        OfficePackageEditor.WithDtd(
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
            + $"<w:webSettings xmlns:w=\"{WordprocessingNamespace}\"><w:encoding w:val=\"{OfficePackageEditor.EntityReference}\"/>"
            + "</w:webSettings>"));

    /// <summary>
    ///     Builds a document whose header both nests past the guard's limit and declares a DTD whose entity it uses.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     A too-deep header alone is set aside with a note; with a DTD, the document must be refused
    ///     instead, because DocDown refuses every DTD wherever it is. Invented content only.
    /// </remarks>
    public static byte[] DocumentWithDtdInDeeplyNestedHeader() => OfficePackageEditor.ReplaceFirstPart(
        DocumentWithHeaderDepth(2),
        "application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml",
        OfficePackageEditor.WithDtd(
            $"<w:hdr xmlns:w=\"{WordprocessingNamespace}\"><w:p><w:r><w:t>{OfficePackageEditor.EntityReference}</w:t></w:r></w:p>"
            + OfficePackageEditor.Nested(300)
            + "</w:hdr>"));

    /// <summary>
    ///     Builds an ordinary document whose main part declares an external hyperlink relationship.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     An external target is never a part of the package, so its absence from the package is normal
    ///     and the relationship must be left alone.
    /// </remarks>
    public static byte[] DocumentWithExternalRelationship() => OfficePackageEditor.AddRelationship(
        CleanDocument(),
        DocumentContentType,
        "https://example.com/elsewhere",
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink",
        System.IO.Packaging.TargetMode.External);

    /// <summary>
    ///     Builds a document whose main part nests to exactly the given depth.
    /// </summary>
    /// <param name="depth">The depth of the main part, counting the root as level 1; at least three.</param>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     The body holds synthetic nesting, so the depth is exact and the boundary of the guard's limit
    ///     can be tested on both sides.
    /// </remarks>
    public static byte[] DocumentWithBodyDepth(int depth) => BuildDocx((_, mainPart) =>
    {
        using var xml = OfficePackageEditor.AsStream(
            $"<w:document xmlns:w=\"{WordprocessingNamespace}\"><w:body>"
            + OfficePackageEditor.Nested(depth - 2)
            + "</w:body></w:document>");
        mainPart.FeedData(xml);
    });

    /// <summary>
    ///     Builds a document with an ordinary body and one header part that nests to exactly the given depth.
    /// </summary>
    /// <param name="depth">The depth of the header part, counting the root as level 1; at least two.</param>
    /// <returns>The document bytes.</returns>
    /// <remarks>Used for the boundary of the guard's limit on a secondary part.</remarks>
    public static byte[] DocumentWithHeaderDepth(int depth) => BuildDocx((document, mainPart) =>
    {
        var headerId = AddRawHeader(
            mainPart, $"<w:hdr xmlns:w=\"{WordprocessingNamespace}\">{OfficePackageEditor.Nested(depth - 1)}</w:hdr>");
        var body = new W.Body();
        body.AppendChild(TextParagraph("Body text survives the header"));
        body.AppendChild(SectionProperties(headerId, null));
        SetBody(mainPart, body);
        SetProperties(document, "Deep Header", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds a document with an ordinary body whose one header nests a hundred tables deep.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     The header nests 304 levels, past the guard's limit, so the header is set aside and the body
    ///     is still read. Invented text only.
    /// </remarks>
    public static byte[] DocumentWithDeeplyNestedHeader() => BuildDocx((document, mainPart) =>
    {
        var headerId = AddRawHeader(
            mainPart, $"<w:hdr xmlns:w=\"{WordprocessingNamespace}\">{NestedTablesXml(100, "Header cell")}</w:hdr>");
        var body = new W.Body();
        body.AppendChild(TextParagraph("Body text survives the header"));
        body.AppendChild(SectionProperties(headerId, null));
        SetBody(mainPart, body);
        SetProperties(document, "Deep Header", "DocDown Test Suite");
    });

    /// <summary>
    ///     Builds the XML of nested tables, each the only content of the single cell of the one before.
    /// </summary>
    /// <param name="tables">The number of tables; at least one.</param>
    /// <param name="text">The text of the paragraph in the innermost cell.</param>
    /// <returns>The table XML, using the <c>w</c> prefix declared by the caller.</returns>
    /// <remarks>Built as text with no recursion, so any depth can be produced. Pure.</remarks>
    private static string NestedTablesXml(int tables, string text)
    {
        var builder = new System.Text.StringBuilder(tables * 48);
        for (var index = 0; index < tables; index++)
        {
            builder.Append("<w:tbl><w:tr><w:tc>");
        }

        builder.Append("<w:p><w:r><w:t>").Append(text).Append("</w:t></w:r></w:p>");
        for (var index = 0; index < tables; index++)
        {
            builder.Append("</w:tc></w:tr></w:tbl>");
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Adds a header part whose content is the given raw XML and returns its relationship id.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <param name="xml">The header part content.</param>
    /// <returns>The relationship id of the added header part.</returns>
    /// <remarks>Side effect: adds a part to <paramref name="mainPart"/>; the SDK never holds its DOM.</remarks>
    private static string AddRawHeader(MainDocumentPart mainPart, string xml)
    {
        var headerPart = mainPart.AddNewPart<HeaderPart>();
        using (var stream = OfficePackageEditor.AsStream(xml))
        {
            headerPart.FeedData(stream);
        }

        return mainPart.GetIdOfPart(headerPart);
    }

    /// <summary>
    ///     Adds a header part holding fixed text and one image, and returns its relationship id.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <param name="type">The image part type.</param>
    /// <param name="bytes">The image bytes.</param>
    /// <returns>The relationship id of the added header part.</returns>
    /// <remarks>Side effect: adds a header part and an image part.</remarks>
    private static string AddHeaderWithImage(MainDocumentPart mainPart, PartTypeInfo type, byte[] bytes)
    {
        var headerPart = mainPart.AddNewPart<HeaderPart>();
        var imagePart = headerPart.AddImagePart(type);
        WritePart(imagePart, bytes);
        var header = new W.Header();
        header.AppendChild(TextParagraph("Company Header"));
        var imageParagraph = new W.Paragraph();
        imageParagraph.AppendChild(BuildDrawingRun(headerPart.GetIdOfPart(imagePart), "logo"));
        header.AppendChild(imageParagraph);
        headerPart.Header = header;
        return mainPart.GetIdOfPart(headerPart);
    }

    /// <summary>
    ///     Builds a table cell holding a single paragraph of text.
    /// </summary>
    /// <param name="text">The cell text.</param>
    /// <returns>The cell element.</returns>
    /// <remarks>Pure.</remarks>
    private static W.TableCell Cell(string text)
    {
        var cell = new W.TableCell();
        cell.AppendChild(TextParagraph(text));
        return cell;
    }

    /// <summary>
    ///     Builds a paragraph carrying a paragraph style id.
    /// </summary>
    /// <param name="text">The paragraph text.</param>
    /// <param name="styleId">The style id (for example <c>Heading1</c> or <c>Title</c>).</param>
    /// <returns>The paragraph element.</returns>
    /// <remarks>Pure.</remarks>
    private static W.Paragraph StyledParagraph(string text, string styleId)
    {
        var properties = new W.ParagraphProperties();
        properties.AppendChild(new W.ParagraphStyleId { Val = styleId });
        var paragraph = new W.Paragraph();
        paragraph.AppendChild(properties);
        paragraph.AppendChild(Run(text));
        return paragraph;
    }

    /// <summary>
    ///     Builds a plain text paragraph.
    /// </summary>
    /// <param name="text">The paragraph text.</param>
    /// <returns>The paragraph element.</returns>
    /// <remarks>Pure.</remarks>
    private static W.Paragraph TextParagraph(string text)
    {
        var paragraph = new W.Paragraph();
        paragraph.AppendChild(Run(text));
        return paragraph;
    }

    /// <summary>
    ///     Builds a numbered or bulleted list item paragraph.
    /// </summary>
    /// <param name="text">The item text.</param>
    /// <param name="numberingId">The numbering id referencing the numbering definitions.</param>
    /// <param name="level">The list nesting level.</param>
    /// <returns>The paragraph element.</returns>
    /// <remarks>Pure.</remarks>
    private static W.Paragraph ListItem(string text, int numberingId, int level)
    {
        var numbering = new W.NumberingProperties();
        numbering.AppendChild(new W.NumberingLevelReference { Val = level });
        numbering.AppendChild(new W.NumberingId { Val = numberingId });
        var properties = new W.ParagraphProperties();
        properties.AppendChild(numbering);
        var paragraph = new W.Paragraph();
        paragraph.AppendChild(properties);
        paragraph.AppendChild(Run(text));
        return paragraph;
    }

    /// <summary>
    ///     Builds a run carrying a single run of preserved text.
    /// </summary>
    /// <param name="text">The run text.</param>
    /// <returns>The run element.</returns>
    /// <remarks>Pure.</remarks>
    private static W.Run Run(string text)
    {
        var run = new W.Run();
        run.AppendChild(new W.Text(text) { Space = SpaceProcessingModeValues.Preserve });
        return run;
    }

    /// <summary>
    ///     Builds a paragraph carrying a page-number field, which is document furniture.
    /// </summary>
    /// <returns>The paragraph element.</returns>
    /// <remarks>Uses a simple field with the <c>PAGE</c> instruction. Pure.</remarks>
    private static W.Paragraph PageNumberParagraph()
    {
        var field = new W.SimpleField { Instruction = " PAGE " };
        field.AppendChild(Run("1"));
        var paragraph = new W.Paragraph();
        paragraph.AppendChild(field);
        return paragraph;
    }

    /// <summary>
    ///     Builds a paragraph embedding a PNG image referenced from the main part.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <param name="name">The drawing name.</param>
    /// <returns>The paragraph element.</returns>
    /// <remarks>Side effect: adds an image part to <paramref name="mainPart"/>.</remarks>
    private static W.Paragraph ImageParagraph(MainDocumentPart mainPart, string name)
    {
        var relId = AddImagePart(mainPart, PngBytes(), ImagePartType.Png);
        var paragraph = new W.Paragraph();
        paragraph.AppendChild(BuildDrawingRun(relId, name));
        return paragraph;
    }

    /// <summary>
    ///     Builds a paragraph embedding an EMF image referenced from the main part.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <param name="name">The drawing name.</param>
    /// <returns>The paragraph element.</returns>
    /// <remarks>Side effect: adds an EMF image part to <paramref name="mainPart"/>.</remarks>
    private static W.Paragraph VectorImageParagraph(MainDocumentPart mainPart, string name)
    {
        var relId = AddImagePart(mainPart, EmfBytes(), ImagePartType.Emf);
        var paragraph = new W.Paragraph();
        paragraph.AppendChild(BuildDrawingRun(relId, name));
        return paragraph;
    }

    /// <summary>
    ///     Builds a paragraph embedding a PNG image referenced from a header part.
    /// </summary>
    /// <param name="headerPart">The header part.</param>
    /// <param name="name">The drawing name.</param>
    /// <returns>The paragraph element.</returns>
    /// <remarks>Side effect: adds an image part to <paramref name="headerPart"/>.</remarks>
    private static W.Paragraph HeaderImageParagraph(HeaderPart headerPart, string name)
    {
        var imagePart = headerPart.AddImagePart(ImagePartType.Png);
        WritePart(imagePart, PngBytes());
        var relId = headerPart.GetIdOfPart(imagePart);
        var paragraph = new W.Paragraph();
        paragraph.AppendChild(BuildDrawingRun(relId, name));
        return paragraph;
    }

    /// <summary>
    ///     Adds an image part to the main document part and returns its relationship id.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <param name="bytes">The image bytes.</param>
    /// <param name="type">The image part type.</param>
    /// <returns>The relationship id of the added part.</returns>
    /// <remarks>Side effect: adds a part to <paramref name="mainPart"/>.</remarks>
    private static string AddImagePart(MainDocumentPart mainPart, byte[] bytes, PartTypeInfo type)
    {
        var imagePart = mainPart.AddImagePart(type);
        WritePart(imagePart, bytes);
        return mainPart.GetIdOfPart(imagePart);
    }

    /// <summary>
    ///     Writes bytes into an image part's stream.
    /// </summary>
    /// <param name="imagePart">The image part.</param>
    /// <param name="bytes">The bytes to write.</param>
    /// <remarks>Side effect: writes the part content.</remarks>
    private static void WritePart(ImagePart imagePart, byte[] bytes)
    {
        using var stream = imagePart.GetStream(FileMode.Create, FileAccess.Write);
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>
    ///     Builds a run containing an inline drawing that references an image by relationship id.
    /// </summary>
    /// <param name="relId">The image relationship id.</param>
    /// <param name="name">The drawing name.</param>
    /// <returns>The run element.</returns>
    /// <remarks>
    ///     Carries the minimum a reader needs — a <c>wp:docPr</c> name and description plus an
    ///     <c>a:blip</c> embed — so the reader resolves it and selects the authored description as the
    ///     image's naming and alt-text source without a full, schema-complete picture shape. Pure.
    /// </remarks>
    private static W.Run BuildDrawingRun(string relId, string name)
    {
        var blip = new A.Blip { Embed = relId };
        var blipFill = new PIC.BlipFill();
        blipFill.AppendChild(blip);
        var picture = new PIC.Picture();
        picture.AppendChild(blipFill);
        var graphicData = new A.GraphicData { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" };
        graphicData.AppendChild(picture);
        var graphic = new A.Graphic();
        graphic.AppendChild(graphicData);

        var inline = new WP.Inline();
        inline.AppendChild(new WP.Extent { Cx = 100000L, Cy = 100000L });
        inline.AppendChild(new WP.DocProperties { Id = 1U, Name = name, Description = name });
        inline.AppendChild(graphic);

        var drawing = new W.Drawing();
        drawing.AppendChild(inline);
        var run = new W.Run();
        run.AppendChild(drawing);
        return run;
    }

    /// <summary>
    ///     Builds a drawing run whose image-text sources are configured individually.
    /// </summary>
    /// <param name="relId">The image relationship id.</param>
    /// <param name="description">The <c>wp:docPr/@descr</c> value, or <see langword="null"/> to omit it.</param>
    /// <param name="title">The <c>wp:docPr/@title</c> value, or <see langword="null"/> to omit it.</param>
    /// <param name="pictureName">The <c>pic:cNvPr/@name</c> value, or <see langword="null"/> to omit the object properties.</param>
    /// <returns>The run element.</returns>
    /// <remarks>
    ///     Sets <c>wp:docPr/@name</c> to the auto-generated placeholder <c>Picture 1</c> so a test can
    ///     prove the policy ignores that attribute, and attaches <c>pic:cNvPr</c> only when an object
    ///     name is requested so the object-name source can be exercised in isolation. Pure.
    /// </remarks>
    private static W.Run ConfiguredDrawingRun(string relId, string? description, string? title, string? pictureName)
    {
        var blip = new A.Blip { Embed = relId };
        var blipFill = new PIC.BlipFill();
        blipFill.AppendChild(blip);
        var picture = new PIC.Picture();
        if (pictureName is not null)
        {
            picture.AppendChild(new PIC.NonVisualPictureProperties(
                new PIC.NonVisualDrawingProperties { Id = 0U, Name = pictureName },
                new PIC.NonVisualPictureDrawingProperties()));
        }

        picture.AppendChild(blipFill);
        var graphicData = new A.GraphicData { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" };
        graphicData.AppendChild(picture);
        var graphic = new A.Graphic();
        graphic.AppendChild(graphicData);

        var docProperties = new WP.DocProperties { Id = 1U, Name = "Picture 1" };
        if (description is not null)
        {
            docProperties.Description = description;
        }

        if (title is not null)
        {
            docProperties.Title = title;
        }

        var inline = new WP.Inline();
        inline.AppendChild(new WP.Extent { Cx = 100000L, Cy = 100000L });
        inline.AppendChild(docProperties);
        inline.AppendChild(graphic);

        var drawing = new W.Drawing();
        drawing.AppendChild(inline);
        var run = new W.Run();
        run.AppendChild(drawing);
        return run;
    }

    /// <summary>
    ///     Builds a <c>Caption</c>-styled paragraph whose figure number comes from a <c>SEQ</c> field.
    /// </summary>
    /// <returns>The caption paragraph element.</returns>
    /// <remarks>
    ///     The number is carried as a complex-field <em>result</em> (between the field separator and
    ///     end), not as literal digits, so a reader that reads the number structurally sees
    ///     <c>Figure 1: Widget assembly</c> while a reader that pattern-matched digits would be
    ///     testing the wrong thing. Pure.
    /// </remarks>
    private static W.Paragraph CaptionParagraphWithSeq()
    {
        var properties = new W.ParagraphProperties();
        properties.AppendChild(new W.ParagraphStyleId { Val = "Caption" });
        var paragraph = new W.Paragraph();
        paragraph.AppendChild(properties);
        paragraph.AppendChild(Run("Figure "));
        paragraph.AppendChild(FieldRun(new W.FieldChar { FieldCharType = W.FieldCharValues.Begin }));
        paragraph.AppendChild(FieldRun(new W.FieldCode(" SEQ Figure \\* ARABIC ")
        { Space = SpaceProcessingModeValues.Preserve }));
        paragraph.AppendChild(FieldRun(new W.FieldChar { FieldCharType = W.FieldCharValues.Separate }));
        paragraph.AppendChild(Run("1"));
        paragraph.AppendChild(FieldRun(new W.FieldChar { FieldCharType = W.FieldCharValues.End }));
        paragraph.AppendChild(Run(": Widget assembly"));
        return paragraph;
    }

    /// <summary>
    ///     Wraps a single field-related child in a run.
    /// </summary>
    /// <param name="child">The field character or field code to carry.</param>
    /// <returns>The run element.</returns>
    /// <remarks>Pure.</remarks>
    private static W.Run FieldRun(OpenXmlElement child)
    {
        var run = new W.Run();
        run.AppendChild(child);
        return run;
    }

    /// <summary>
    ///     Builds a section-properties element with optional header and footer references.
    /// </summary>
    /// <param name="headerId">The header relationship id, or <see langword="null"/>.</param>
    /// <param name="footerId">The footer relationship id, or <see langword="null"/>.</param>
    /// <returns>The section-properties element.</returns>
    /// <remarks>Pure.</remarks>
    private static W.SectionProperties SectionProperties(string? headerId, string? footerId)
    {
        var section = new W.SectionProperties();
        if (headerId is not null)
        {
            section.AppendChild(new W.HeaderReference { Id = headerId, Type = W.HeaderFooterValues.Default });
        }

        if (footerId is not null)
        {
            section.AppendChild(new W.FooterReference { Id = footerId, Type = W.HeaderFooterValues.Default });
        }

        return section;
    }

    /// <summary>
    ///     Builds a paragraph followed by a single-section body with a header, returning the paragraph
    ///     whose properties carry the section reference.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <param name="headerText">The header text.</param>
    /// <returns>The section-properties element referencing the created header.</returns>
    /// <remarks>Side effect: adds a header part. Pure otherwise.</remarks>
    private static W.SectionProperties SectionWithHeader(MainDocumentPart mainPart, string headerText)
    {
        var headerId = AddHeader(mainPart, TextParagraph(headerText));
        return SectionProperties(headerId, null);
    }

    /// <summary>
    ///     Adds a header part with the given content and returns its relationship id.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <param name="content">The header content paragraph.</param>
    /// <returns>The relationship id of the added header part.</returns>
    /// <remarks>Side effect: adds a part to <paramref name="mainPart"/>.</remarks>
    private static string AddHeader(MainDocumentPart mainPart, W.Paragraph content)
    {
        var headerPart = mainPart.AddNewPart<HeaderPart>();
        var header = new W.Header();
        header.AppendChild(content);
        headerPart.Header = header;
        return mainPart.GetIdOfPart(headerPart);
    }

    /// <summary>
    ///     Adds a footer part with the given content and returns its relationship id.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <param name="content">The footer content paragraph.</param>
    /// <returns>The relationship id of the added footer part.</returns>
    /// <remarks>Side effect: adds a part to <paramref name="mainPart"/>.</remarks>
    private static string AddFooter(MainDocumentPart mainPart, W.Paragraph content)
    {
        var footerPart = mainPart.AddNewPart<FooterPart>();
        var footer = new W.Footer();
        footer.AppendChild(content);
        footerPart.Footer = footer;
        return mainPart.GetIdOfPart(footerPart);
    }

    /// <summary>
    ///     Adds a numbering definitions part with a bulleted list (id 1) and an ordered list (id 2).
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <remarks>Side effect: adds the numbering part to <paramref name="mainPart"/>.</remarks>
    private static void AddNumbering(MainDocumentPart mainPart)
    {
        var part = mainPart.AddNewPart<NumberingDefinitionsPart>();
        var numbering = new W.Numbering();

        numbering.AppendChild(AbstractNum(0, W.NumberFormatValues.Bullet));
        numbering.AppendChild(AbstractNum(1, W.NumberFormatValues.Decimal));
        numbering.AppendChild(NumInstance(1, 0));
        numbering.AppendChild(NumInstance(2, 1));

        part.Numbering = numbering;
    }

    /// <summary>
    ///     Builds an abstract numbering definition with a single level of the given format.
    /// </summary>
    /// <param name="abstractId">The abstract numbering id.</param>
    /// <param name="format">The numbering format for level zero.</param>
    /// <returns>The abstract numbering element.</returns>
    /// <remarks>Pure.</remarks>
    private static W.AbstractNum AbstractNum(int abstractId, W.NumberFormatValues format)
    {
        var level = new W.Level { LevelIndex = 0 };
        level.AppendChild(new W.NumberingFormat { Val = format });
        var abstractNum = new W.AbstractNum { AbstractNumberId = abstractId };
        abstractNum.AppendChild(level);
        return abstractNum;
    }

    /// <summary>
    ///     Builds a numbering instance mapping a numbering id to an abstract numbering id.
    /// </summary>
    /// <param name="numberingId">The numbering id referenced by paragraphs.</param>
    /// <param name="abstractId">The abstract numbering id it maps to.</param>
    /// <returns>The numbering instance element.</returns>
    /// <remarks>Pure.</remarks>
    private static W.NumberingInstance NumInstance(int numberingId, int abstractId)
    {
        var instance = new W.NumberingInstance { NumberID = numberingId };
        instance.AppendChild(new W.AbstractNumId { Val = abstractId });
        return instance;
    }

    /// <summary>
    ///     Sets the body on the main document part.
    /// </summary>
    /// <param name="mainPart">The main document part.</param>
    /// <param name="body">The body element.</param>
    /// <remarks>Side effect: assigns the document root.</remarks>
    private static void SetBody(MainDocumentPart mainPart, W.Body body)
    {
        var document = new W.Document();
        document.AppendChild(body);
        mainPart.Document = document;
    }

    /// <summary>
    ///     Sets the document title and author on the package properties.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="title">The title, or <see langword="null"/>.</param>
    /// <param name="author">The author, or <see langword="null"/>.</param>
    /// <remarks>Side effect: assigns package core properties.</remarks>
    private static void SetProperties(WordprocessingDocument document, string? title, string? author)
    {
        document.PackageProperties.Title = title;
        document.PackageProperties.Creator = author;
    }

    /// <summary>
    ///     Builds a document package into memory and returns its bytes.
    /// </summary>
    /// <param name="configure">The configuration applied to the document and its main part.</param>
    /// <returns>The document bytes.</returns>
    /// <remarks>Side effect: none beyond allocation; the package is built in a memory stream.</remarks>
    private static byte[] BuildDocx(Action<WordprocessingDocument, MainDocumentPart> configure)
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var mainPart = document.AddMainDocumentPart();
            configure(document, mainPart);
        }

        return stream.ToArray();
    }

    /// <summary>
    ///     Appends children to an element in order and returns it.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="element">The element to compose.</param>
    /// <param name="children">The children to append.</param>
    /// <returns>The composed element.</returns>
    /// <remarks>
    ///     Uses explicit appends rather than the SDK's multi-argument constructors, which have both a
    ///     <c>params</c> and an <c>IEnumerable</c> overload that an analyzer flags as an ambiguous
    ///     partial match. Pure apart from mutating <paramref name="element"/>.
    /// </remarks>
    private static T Compose<T>(T element, params OpenXmlElement[] children)
        where T : OpenXmlElement
    {
        foreach (var child in children)
        {
            element.AppendChild(child);
        }

        return element;
    }
}
