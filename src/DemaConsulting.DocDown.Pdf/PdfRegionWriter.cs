using System.Globalization;
using System.Text;
using DemaConsulting.PdfKit.Layout;

namespace DemaConsulting.DocDown.Pdf;

/// <summary>
///     Renders the tables and lists PdfKit's layout analysis found on a page as GitHub-flavored
///     markdown tables and markdown lists.
/// </summary>
/// <remarks>
///     <para>
///         A PDF draws a table as positioned text and ruling lines and a list as labels beside
///         indented text; written as paragraphs, both lose the structure a reader relies on. PdfKit
///         reports that structure as regions — from the tags of a tagged page, and from the geometry
///         of an untagged one — and this unit turns each region into the markdown construct that
///         carries it, mirroring the Word backend's table writer: row one of a table is the header
///         (a header row the region declares, else the first row), the grid stays rectangular, and
///         where GitHub-flavored markdown cannot represent the structure (a merged cell, a table or
///         list nested in a cell, a table nested in a list item) the content is kept as plain text
///         in the first place it fits and the loss is counted rather than dropped.
///     </para>
///     <para>
///         The unit never reads a block's text itself: the caller passes the function that turns
///         blocks into the visible, cleaned text written everywhere else, so a table cell or a list
///         item omits hidden text and expands ligatures exactly as a paragraph does. Stateless and
///         thread-safe; each call builds its own markdown.
///     </para>
/// </remarks>
internal static class PdfRegionWriter
{
    /// <summary>The list numberings PDF defines for an ordered (numbered or lettered) list.</summary>
    /// <remarks>
    ///     Every other numbering — <c>/None</c>, the bullet shapes, and PdfKit's <c>/Unordered</c> for
    ///     a list detected from geometry with any other marker — is written as an unordered list.
    /// </remarks>
    private static readonly HashSet<string> OrderedNumberings =
        new(["Decimal", "LowerAlpha", "UpperAlpha", "LowerRoman", "UpperRoman"], StringComparer.Ordinal);

    /// <summary>
    ///     Renders one table region as a caption line followed by a GitHub-flavored markdown table.
    /// </summary>
    /// <param name="table">The table region of one page. Must not be null.</param>
    /// <param name="textOf">Turns a sequence of blocks into one line of visible, cleaned text. Must not be null.</param>
    /// <returns>
    ///     The markdown (empty when no cell has any text, so the caller can skip an empty table
    ///     shell) and the number of cells flattened by a merge or by a nested region.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    /// <remarks>
    ///     The grid is placed from each cell's column and its row's index, so a cell a row or column
    ///     span covers is left empty and counted as flattened. The caption, when the table has one on
    ///     this page, is its own paragraph immediately before the table. A pipe in a cell is escaped
    ///     and the blocks of a cell are separated by <c>&lt;br&gt;</c>, because a table row is one
    ///     line. Pure.
    /// </remarks>
    internal static PdfTableMarkdown WriteTable(PdfLayoutTable table, Func<IReadOnlyList<PdfLayoutBlock>, string> textOf)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(textOf);

        var rows = table.Rows;
        var columnCount = Math.Max(
            table.ColumnCount,
            rows.SelectMany(row => row.Cells).Select(cell => cell.Column + Math.Max(1, cell.ColSpan)).DefaultIfEmpty(0).Max());
        if (rows.Count == 0 || columnCount == 0)
        {
            return new PdfTableMarkdown(string.Empty, 0);
        }

        // Place every cell in the grid by its row's position on this page and its own column
        var positionOfRow = new Dictionary<int, int>();
        for (var position = 0; position < rows.Count; position++)
        {
            positionOfRow.TryAdd(rows[position].Index, position);
        }

        var grid = rows.Select(_ => new string[columnCount]).ToArray();
        var flattened = 0;
        for (var position = 0; position < rows.Count; position++)
        {
            foreach (var cell in rows[position].Cells)
            {
                flattened += PlaceCell(grid, positionOfRow, rows[position].Index, position, cell, textOf);
            }
        }

        var rendered = grid.Select(row => row.Select(cell => cell ?? string.Empty).ToList()).ToList();
        if (rendered.All(row => row.All(cell => cell.Length == 0)))
        {
            return new PdfTableMarkdown(string.Empty, flattened);
        }

        // A header row the region declares leads the table; otherwise the first row stands in,
        // because a GitHub-flavored markdown table cannot exist without a header row
        var headerPosition = Enumerable.Range(0, rows.Count).FirstOrDefault(
            position => IsHeaderRow(rows[position]), 0);

        var builder = new StringBuilder();
        var caption = table.CaptionBlocks.Count > 0 ? textOf(table.CaptionBlocks) : string.Empty;
        if (caption.Length > 0)
        {
            builder.Append(caption).Append("\n\n");
        }

        AppendRow(builder, rendered[headerPosition]);
        AppendRow(builder, Enumerable.Repeat("---", columnCount).ToList());
        for (var position = 0; position < rendered.Count; position++)
        {
            if (position != headerPosition)
            {
                AppendRow(builder, rendered[position]);
            }
        }

        return new PdfTableMarkdown(builder.ToString(), flattened);
    }

    /// <summary>
    ///     Renders one list region as a markdown list, nesting the lists its items contain.
    /// </summary>
    /// <param name="list">The list region of one page. Must not be null.</param>
    /// <param name="textOf">Turns a sequence of blocks into one line of visible, cleaned text. Must not be null.</param>
    /// <returns>
    ///     The markdown (empty when no item has any text), the number of list items written, nested
    ///     ones included, and the number of tables nested in an item that were written as plain text.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    /// <remarks>
    ///     A list whose numbering is decimal is written as an ordered list with the document's own
    ///     numbers. A lettered or roman list keeps each item's label (such as <c>a)</c>) behind an
    ///     unordered marker, so the item is not marked twice; one whose labels are missing is
    ///     numbered by position instead. Every other list is unordered, and a bare bullet glyph or
    ///     dash label is dropped, because the markdown marker already says the same. A list nested in
    ///     an item is indented under that item; an item that holds nothing but a nested list (the way
    ///     a tagged PDF often nests one) nests it under the item before, or under a bare marker when
    ///     it is the first item. A table nested in an item is written as an indented line of text and
    ///     counted as flattened. Pure.
    /// </remarks>
    internal static PdfListMarkdown WriteList(PdfLayoutList list, Func<IReadOnlyList<PdfLayoutBlock>, string> textOf)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(textOf);

        var builder = new StringBuilder();
        var (count, flattened) = AppendList(builder, list, string.Empty, textOf);
        return new PdfListMarkdown(builder.ToString(), count, flattened);
    }

    /// <summary>
    ///     Places one cell's text in the grid and empties the positions its spans cover.
    /// </summary>
    /// <param name="grid">The grid of rendered cells, one array per row on this page.</param>
    /// <param name="positionOfRow">Maps a row's table-wide index to its position on this page.</param>
    /// <param name="rowIndex">The table-wide index of the cell's row.</param>
    /// <param name="position">The position of the cell's row on this page.</param>
    /// <param name="cell">The cell to place.</param>
    /// <param name="textOf">Turns blocks into visible, cleaned text.</param>
    /// <returns>The number of cells flattened: the covered positions on this page, plus one per region nested in the cell.</returns>
    /// <remarks>A position already filled by an earlier cell is left as it is. Side effect: writes into <paramref name="grid"/>.</remarks>
    private static int PlaceCell(
        string[][] grid, Dictionary<int, int> positionOfRow, int rowIndex, int position, PdfLayoutTableCell cell,
        Func<IReadOnlyList<PdfLayoutBlock>, string> textOf)
    {
        var columnCount = grid[position].Length;
        if (cell.Column < 0 || cell.Column >= columnCount)
        {
            return 0;
        }

        grid[position][cell.Column] ??= CellText(cell, textOf);

        // The other positions a span covers stay empty, because markdown has no merged cell
        var flattened = cell.Regions.Count;
        for (var row = rowIndex; row < rowIndex + Math.Max(1, cell.RowSpan); row++)
        {
            if (!positionOfRow.TryGetValue(row, out var coveredPosition))
            {
                continue;
            }

            var lastColumn = Math.Min(columnCount, cell.Column + Math.Max(1, cell.ColSpan));
            for (var column = cell.Column; column < lastColumn; column++)
            {
                if (row == rowIndex && column == cell.Column)
                {
                    continue;
                }

                if (grid[coveredPosition][column] is null)
                {
                    grid[coveredPosition][column] = string.Empty;
                    flattened++;
                }
            }
        }

        return flattened;
    }

    /// <summary>
    ///     Renders the text of one cell as a single table-row fragment.
    /// </summary>
    /// <param name="cell">The cell to render.</param>
    /// <param name="textOf">Turns blocks into visible, cleaned text.</param>
    /// <returns>The cell's text, blocks separated by <c>&lt;br&gt;</c>, with any nested region's text after it and pipes escaped.</returns>
    /// <remarks>
    ///     A table or list nested in a cell cannot be represented, so its text is appended to the
    ///     cell rather than lost; the caller counts it as flattened. Pure.
    /// </remarks>
    private static string CellText(PdfLayoutTableCell cell, Func<IReadOnlyList<PdfLayoutBlock>, string> textOf)
    {
        var parts = cell.Blocks.Select(block => textOf([block]))
            .Concat(cell.Regions.Select(region => textOf(region.ContentItems.OfType<PdfLayoutBlock>().ToList())))
            .Where(text => text.Length > 0)
            .Select(EscapeCell);
        return string.Join("<br>", parts);
    }

    /// <summary>
    ///     Escapes text so it stays inside one table cell.
    /// </summary>
    /// <param name="text">The text of one block or nested region of a cell.</param>
    /// <returns>The text with pipes escaped and line breaks turned into <c>&lt;br&gt;</c>.</returns>
    /// <remarks>
    ///     An unescaped pipe would split the cell and a line break would end the row. Each piece of a
    ///     cell is escaped before the pieces are joined, so the <c>&lt;br&gt;</c> separators this unit
    ///     inserts between them are added after escaping and are not affected. Pure.
    /// </remarks>
    private static string EscapeCell(string text) => text
        .Replace("|", "\\|", StringComparison.Ordinal)
        .Replace("\r\n", "<br>", StringComparison.Ordinal)
        .Replace("\r", "<br>", StringComparison.Ordinal)
        .Replace("\n", "<br>", StringComparison.Ordinal);

    /// <summary>
    ///     Decides whether a row is a header row.
    /// </summary>
    /// <param name="row">The row to inspect.</param>
    /// <returns><see langword="true"/> when the row is in a table head or every cell of it is a header cell.</returns>
    /// <remarks>Pure.</remarks>
    private static bool IsHeaderRow(PdfLayoutTableRow row) =>
        row.IsHeader || (row.Cells.Count > 0 && row.Cells.All(cell => cell.IsHeader));

    /// <summary>
    ///     Appends one table row, pipe-delimited.
    /// </summary>
    /// <param name="builder">The builder to append to.</param>
    /// <param name="cells">The already-rendered cells of the row.</param>
    /// <remarks>Side effect: appends a single line ending in a newline.</remarks>
    private static void AppendRow(StringBuilder builder, IReadOnlyList<string> cells) =>
        builder.Append("| ").Append(string.Join(" | ", cells)).Append(" |\n");

    /// <summary>
    ///     Appends a list and the lists nested in its items.
    /// </summary>
    /// <param name="builder">The builder to append to.</param>
    /// <param name="list">The list to append.</param>
    /// <param name="indent">The indentation of this list's markers.</param>
    /// <param name="textOf">Turns blocks into visible, cleaned text.</param>
    /// <returns>The number of items appended, nested ones included, and the number of nested tables flattened into text.</returns>
    /// <remarks>
    ///     Each block is read once, before anything is written, because reading tallies the hidden
    ///     text left out. An item that holds only a nested list continues the item before it; when it
    ///     is the first item, a bare marker stands in for the parent item so the nested list is
    ///     still indented under one. Side effect: appends to <paramref name="builder"/>.
    /// </remarks>
    private static (int Items, int Flattened) AppendList(
        StringBuilder builder, PdfLayoutList list, string indent, Func<IReadOnlyList<PdfLayoutBlock>, string> textOf)
    {
        var items = list.ListItems
            .Select(item => (
                Item: item,
                Label: item.LabelBlocks.Count > 0 ? textOf(item.LabelBlocks) : string.Empty,
                Body: item.BodyBlocks.Count > 0 ? textOf(item.BodyBlocks) : string.Empty))
            .ToList();
        var style = StyleOf(list, items.Select(entry => (entry.Label, entry.Body)).ToList());

        var count = 0;
        var flattened = 0;
        string? childIndent = null;
        foreach (var (item, label, body) in items)
        {
            if (label.Length == 0 && body.Length == 0)
            {
                // The first item holding only a nested list gets a bare marker to nest under
                if (childIndent is null)
                {
                    var bare = MarkerOf(style, item.Index, string.Empty).Marker;
                    builder.Append(indent).Append(bare.TrimEnd()).Append('\n');
                    childIndent = indent + new string(' ', bare.Length);
                }

                var (nestedItems, nestedFlattened) = AppendNestedRegions(builder, item, childIndent, textOf);
                count += nestedItems;
                flattened += nestedFlattened;
                continue;
            }

            var (marker, keptLabel) = MarkerOf(style, item.Index, label);
            var text = keptLabel.Length > 0 && body.Length > 0 ? $"{keptLabel} {body}" : keptLabel + body;
            builder.Append(indent).Append(marker).Append(text).Append('\n');
            count++;

            childIndent = indent + new string(' ', marker.Length);
            var (childItems, childFlattened) = AppendNestedRegions(builder, item, childIndent, textOf);
            count += childItems;
            flattened += childFlattened;
        }

        return (count, flattened);
    }

    /// <summary>
    ///     Chooses how the items of a list are marked.
    /// </summary>
    /// <param name="list">The list.</param>
    /// <param name="items">The label and body text of each item, in order.</param>
    /// <returns>The style of the list's markers.</returns>
    /// <remarks>
    ///     An ordered list whose labels are all decimal numbers is numbered with them; an ordered
    ///     list whose every item carries a label of another kind (a letter or a roman numeral) keeps
    ///     those labels behind an unordered marker, because a markdown number in front of
    ///     <c>a)</c> would mark the item twice; any other ordered list is numbered by position and
    ///     keeps whatever labels it has. Every other list is unordered. Pure.
    /// </remarks>
    private static ListStyle StyleOf(PdfLayoutList list, IReadOnlyList<(string Label, string Body)> items)
    {
        if (!OrderedNumberings.Contains(list.ListNumbering.Value))
        {
            return ListStyle.Unordered;
        }

        var withText = items.Where(item => item.Label.Length > 0 || item.Body.Length > 0).ToList();
        if (withText.All(item => item.Label.Length == 0 || DecimalLabel(item.Label) is not null))
        {
            return ListStyle.Numbered;
        }

        return withText.All(item => item.Label.Length > 0) ? ListStyle.Labeled : ListStyle.Numbered;
    }

    /// <summary>
    ///     Chooses the marker of one item and the part of its label to keep.
    /// </summary>
    /// <param name="style">The style of the item's list.</param>
    /// <param name="index">The zero-based index of the item in the whole list.</param>
    /// <param name="label">The item's label text, which may be empty.</param>
    /// <returns>The marker (such as <c>3. </c> or <c>- </c>) and the label text to keep in front of the item's text.</returns>
    /// <remarks>
    ///     A numbered item uses its decimal label as its number, so the document's numbering is
    ///     kept, and otherwise its position, keeping a label of another kind as text; a labeled item
    ///     keeps its label behind <c>- </c>; an unordered item drops a label with no letter or digit
    ///     (a bullet, a dash, a private-use symbol glyph), which says no more than the marker does.
    ///     Pure.
    /// </remarks>
    private static (string Marker, string KeptLabel) MarkerOf(ListStyle style, int index, string label)
    {
        switch (style)
        {
            case ListStyle.Numbered when DecimalLabel(label) is { } number:
                return (string.Format(CultureInfo.InvariantCulture, "{0}. ", number), string.Empty);

            case ListStyle.Numbered:
                return (string.Format(CultureInfo.InvariantCulture, "{0}. ", index + 1), label);

            case ListStyle.Labeled:
                return ("- ", label);

            default:
                return ("- ", label.Any(char.IsLetterOrDigit) ? label : string.Empty);
        }
    }

    /// <summary>
    ///     Reads a label as a decimal list number.
    /// </summary>
    /// <param name="label">The label text, such as <c>3.</c> or <c>(3)</c>.</param>
    /// <returns>The number, or <see langword="null"/> when the label is not a decimal number.</returns>
    /// <remarks>Pure.</remarks>
    private static int? DecimalLabel(string label)
    {
        var digits = label.Trim().Trim('(', ')', '.', ':', '[', ']');
        return digits.Length > 0
               && digits.All(char.IsAsciiDigit)
               && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;
    }

    /// <summary>
    ///     Appends the regions nested in a list item under it.
    /// </summary>
    /// <param name="builder">The builder to append to.</param>
    /// <param name="item">The item whose nested regions are appended.</param>
    /// <param name="indent">The indentation of the nested content: the content column of the item.</param>
    /// <param name="textOf">Turns blocks into visible, cleaned text.</param>
    /// <returns>The number of list items appended and the number of nested tables flattened into text.</returns>
    /// <remarks>
    ///     A nested list keeps its structure; a table nested in a list item cannot be represented
    ///     inside the item, so its text is written as an indented line of the item and counted as
    ///     flattened, exactly as a region nested in a table cell is. Side effect: appends to
    ///     <paramref name="builder"/>.
    /// </remarks>
    private static (int Items, int Flattened) AppendNestedRegions(
        StringBuilder builder, PdfLayoutListItem item, string indent, Func<IReadOnlyList<PdfLayoutBlock>, string> textOf)
    {
        var count = 0;
        var flattened = 0;
        foreach (var region in item.Regions)
        {
            if (region is PdfLayoutList nested)
            {
                var (nestedItems, nestedFlattened) = AppendList(builder, nested, indent, textOf);
                count += nestedItems;
                flattened += nestedFlattened;
                continue;
            }

            flattened++;
            var text = textOf(region.ContentItems.OfType<PdfLayoutBlock>().ToList());
            if (text.Length > 0)
            {
                builder.Append(indent).Append(text).Append('\n');
            }
        }

        return (count, flattened);
    }

    /// <summary>
    ///     How the items of one list are marked.
    /// </summary>
    private enum ListStyle
    {
        /// <summary>Unordered markers; a bullet-glyph label is dropped and any other label kept.</summary>
        Unordered,

        /// <summary>Numbered markers, from decimal labels or from the item's position.</summary>
        Numbered,

        /// <summary>Unordered markers with each item's own letter or roman label kept, so no item is marked twice.</summary>
        Labeled
    }
}

/// <summary>
///     A table rendered as markdown.
/// </summary>
/// <param name="Markdown">The caption line and the table, or empty when the table has no text.</param>
/// <param name="FlattenedCells">The number of cells flattened by a merge or a nested region.</param>
/// <remarks>Immutable and thread-safe.</remarks>
internal sealed record PdfTableMarkdown(string Markdown, int FlattenedCells);

/// <summary>
///     A list rendered as markdown.
/// </summary>
/// <param name="Markdown">The list, one line per item, or empty when no item has text.</param>
/// <param name="ItemCount">The number of list items written, nested ones included.</param>
/// <param name="FlattenedRegions">The number of tables nested in an item that were written as plain text.</param>
/// <remarks>Immutable and thread-safe.</remarks>
internal sealed record PdfListMarkdown(string Markdown, int ItemCount, int FlattenedRegions);
