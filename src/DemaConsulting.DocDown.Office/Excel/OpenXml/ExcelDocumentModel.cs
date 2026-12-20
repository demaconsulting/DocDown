using DemaConsulting.DocDown.Core;

namespace DemaConsulting.DocDown.Excel.OpenXml;

/// <summary>
///     The backend-neutral model of a whole workbook: its worksheets in workbook order, each with
///     the non-empty cells it carries.
/// </summary>
/// <param name="Sheets">The worksheets, in the order the workbook declares them.</param>
/// <param name="Images">
///     The embedded images resolved from the worksheet drawings, deduplicated by package part, in
///     worksheet order. Empty when the workbook embeds no images. Written through the sink, which
///     deduplicates again by content.
/// </param>
/// <param name="Metadata">
///     What the workbook asserts about itself, mapped from the OPC core properties, or
///     <see langword="null"/> when not captured (for example a hand-built test model).
/// </param>
/// <param name="PackageNotes">
///     The notes describing package parts that were set aside before reading because they could not
///     be read safely (for example a worksheet nested too deeply); <see langword="null"/> or empty
///     when nothing was set aside. The emitter reports each one as an extraction note.
/// </param>
/// <param name="CellValuesNotExtracted">
///     The number of cells whose value was not extracted because the workbook's text exceeds the
///     limits the reader takes from one workbook; zero when every value was read. The emitter states a
///     non-zero count in one note.
/// </param>
/// <remarks>
///     The reader populates this model from the Open XML package and hands it to the emitter, so
///     every decision about what reaches the output is made once against a model that can be built
///     by hand with no workbook behind it. Immutable and thread-safe.
/// </remarks>
internal sealed record ExcelWorkbookModel(
    IReadOnlyList<ExcelSheetModel> Sheets,
    IReadOnlyList<EmbeddedImage> Images,
    DocumentMetadata? Metadata = null,
    IReadOnlyList<string>? PackageNotes = null,
    int CellValuesNotExtracted = 0)
{
    /// <summary>Gets the notes about package parts set aside before reading, never <see langword="null"/>.</summary>
    /// <remarks>Pure.</remarks>
    public IReadOnlyList<string> PackageNoteList => PackageNotes ?? [];

    /// <summary>
    ///     Initializes a workbook model that embeds no images, for a hand-built model with no workbook behind it.
    /// </summary>
    /// <param name="sheets">The worksheets, in workbook order.</param>
    /// <param name="metadata">The self-reported metadata, or <see langword="null"/>.</param>
    /// <remarks>A convenience for tests and callers that do not exercise embedded images; images default to empty.</remarks>
    public ExcelWorkbookModel(IReadOnlyList<ExcelSheetModel> sheets, DocumentMetadata? metadata = null)
        : this(sheets, [], metadata)
    {
    }
}

/// <summary>
///     One worksheet: its name, the non-empty cells it carries, in row-major order, the merged
///     cell ranges declared on it, and the images it references.
/// </summary>
/// <param name="Name">The worksheet name as shown on its tab; the citable identity of a sheet.</param>
/// <param name="Cells">The worksheet's non-empty cells, in row-then-column order.</param>
/// <param name="MergedRanges">
///     The A1-style merged ranges declared on the sheet (for example <c>A1:C1</c>), in document
///     order. Empty when the sheet declares no merges. A merge stores its value only in the anchor
///     cell, so the range is recorded as a note beside the grid table rather than visually spanned,
///     which a GFM table cannot do.
/// </param>
/// <param name="Images">
///     The images this worksheet references, in drawing order and distinct by package part, so the
///     emitter can link each one inline under the worksheet section — following Word's convention. A
///     picture shared across sheets appears in each sheet's list, recording every reference. Empty
///     when the worksheet carries no picture.
/// </param>
/// <param name="Charts">
///     The charts this worksheet shows, in drawing order, each carrying the data cached in its chart
///     part or the reason that data could not be read. Empty when the worksheet shows no chart. A
///     chart is carried on its owning sheet because a chart's numbers are only meaningful beside the
///     sheet whose cells they were plotted from.
/// </param>
/// <param name="ShapeTexts">
///     The text of the drawing shapes floating over the worksheet — callouts, labels, and
///     annotations that live in the drawing layer and in no cell — in drawing order. Empty when the
///     worksheet carries no annotated shape.
/// </param>
/// <param name="Comments">
///     The reviewer comments attached to the worksheet's cells, in cell order. Empty when the
///     worksheet carries none. A comment is commentary <em>about</em> the sheet rather than part of
///     it, so it travels to Core as a review comment and never into the sheet's content part.
/// </param>
/// <remarks>Immutable and thread-safe.</remarks>
internal sealed record ExcelSheetModel(
    string Name, IReadOnlyList<ExcelCellModel> Cells, IReadOnlyList<string> MergedRanges,
    IReadOnlyList<ExcelSheetImageRef> Images, IReadOnlyList<ExcelChartModel> Charts,
    IReadOnlyList<string> ShapeTexts, IReadOnlyList<ExcelCommentModel> Comments)
{
    /// <summary>
    ///     Initializes a worksheet model that carries no reviewer comments, for a hand-built model.
    /// </summary>
    /// <param name="name">The worksheet name.</param>
    /// <param name="cells">The worksheet's non-empty cells.</param>
    /// <param name="mergedRanges">The A1-style merged ranges.</param>
    /// <param name="images">The images the worksheet references.</param>
    /// <param name="charts">The charts the worksheet shows.</param>
    /// <param name="shapeTexts">The text of the drawing shapes floating over the worksheet.</param>
    /// <remarks>A convenience for tests that exercise shape text but not comments; comments default to empty.</remarks>
    public ExcelSheetModel(
        string name, IReadOnlyList<ExcelCellModel> cells, IReadOnlyList<string> mergedRanges,
        IReadOnlyList<ExcelSheetImageRef> images, IReadOnlyList<ExcelChartModel> charts,
        IReadOnlyList<string> shapeTexts)
        : this(name, cells, mergedRanges, images, charts, shapeTexts, [])
    {
    }

    /// <summary>
    ///     Initializes a worksheet model that carries no annotated shapes, for a hand-built model.
    /// </summary>
    /// <param name="name">The worksheet name.</param>
    /// <param name="cells">The worksheet's non-empty cells.</param>
    /// <param name="mergedRanges">The A1-style merged ranges.</param>
    /// <param name="images">The images the worksheet references.</param>
    /// <param name="charts">The charts the worksheet shows.</param>
    /// <remarks>A convenience for tests that exercise charts but not shape text; shape texts default to empty.</remarks>
    public ExcelSheetModel(
        string name, IReadOnlyList<ExcelCellModel> cells, IReadOnlyList<string> mergedRanges,
        IReadOnlyList<ExcelSheetImageRef> images, IReadOnlyList<ExcelChartModel> charts)
        : this(name, cells, mergedRanges, images, charts, [], [])
    {
    }

    /// <summary>
    ///     Initializes a worksheet model that shows no charts, for a hand-built model.
    /// </summary>
    /// <param name="name">The worksheet name.</param>
    /// <param name="cells">The worksheet's non-empty cells.</param>
    /// <param name="mergedRanges">The A1-style merged ranges.</param>
    /// <param name="images">The images the worksheet references.</param>
    /// <remarks>A convenience for tests that exercise images but not charts; charts default to empty.</remarks>
    public ExcelSheetModel(
        string name, IReadOnlyList<ExcelCellModel> cells, IReadOnlyList<string> mergedRanges,
        IReadOnlyList<ExcelSheetImageRef> images)
        : this(name, cells, mergedRanges, images, [], [], [])
    {
    }

    /// <summary>
    ///     Initializes a worksheet model that references no images inline, for a hand-built model.
    /// </summary>
    /// <param name="name">The worksheet name.</param>
    /// <param name="cells">The worksheet's non-empty cells.</param>
    /// <param name="mergedRanges">The A1-style merged ranges.</param>
    /// <remarks>A convenience for tests that do not exercise inline image links; images, charts, and shape texts default to empty.</remarks>
    public ExcelSheetModel(string name, IReadOnlyList<ExcelCellModel> cells, IReadOnlyList<string> mergedRanges)
        : this(name, cells, mergedRanges, [], [], [], [])
    {
    }
}

/// <summary>
///     One reviewer comment attached to a worksheet cell: where it is anchored, who wrote it, and
///     what it says.
/// </summary>
/// <param name="Reference">
///     The A1-style address of the cell the comment is attached to (for example <c>B7</c>), so the
///     remark can be cited back to the cell it annotates.
/// </param>
/// <param name="Author">
///     The comment's author as the workbook names them — the legacy author list entry, or the
///     threaded comment's person — or <see langword="null"/> when the workbook names nobody, so no
///     attribution is invented.
/// </param>
/// <param name="Text">The comment's text, taken whole so a long remark is never clipped.</param>
/// <remarks>Immutable and thread-safe.</remarks>
internal sealed record ExcelCommentModel(string Reference, string? Author, string Text);

/// <summary>
///     One image occurrence on a worksheet: the package-part reference that keys the written-path
///     map, and the alt text to show, if any.
/// </summary>
/// <param name="SourceRef">The image part URI within the package; the key into the sink's written-path map.</param>
/// <param name="AltText">
///     The image's descriptive alt text when a genuinely descriptive source was chosen; otherwise
///     <see langword="null"/> so a neutral placeholder is used rather than implying a description.
/// </param>
/// <remarks>Immutable and thread-safe.</remarks>
internal sealed record ExcelSheetImageRef(string SourceRef, string? AltText);

/// <summary>
///     One cell: its address, its value verbatim, and the formula that produced it when present.
/// </summary>
/// <param name="Reference">The A1-style cell address (for example <c>B7</c>), so a fact can be cited back to its origin.</param>
/// <param name="Value">
///     The cell's computed value, preserved verbatim at full precision and full length, or
///     <see langword="null"/> when the cell holds only a formula with no cached value.
/// </param>
/// <param name="Formula">
///     The formula behind a computed cell (without a leading <c>=</c>), or <see langword="null"/>
///     when the cell carries no formula. Retained alongside the value because the formula states the
///     engineering relationship and the value states only one evaluation of it.
/// </param>
/// <remarks>Immutable and thread-safe.</remarks>
internal sealed record ExcelCellModel(string Reference, string? Value, string? Formula);
