using DemaConsulting.DocDown.Office.Tests.PowerPoint.TestData;
using DemaConsulting.DocDown.Office.Tests.TestData;
using DemaConsulting.DocDown.PowerPoint.OpenXml;

namespace DemaConsulting.DocDown.Office.Tests.PowerPoint.OpenXml;

/// <summary>
///     Unit tests for <see cref="PowerPointOpenXmlReader"/>, exercising slide order, titles, body
///     text, and speaker-note reading against decks synthesized at test time.
/// </summary>
public class PowerPointOpenXmlReaderTests
{
    /// <summary>
    ///     Proves a slide nested beyond the guard's limit is read as an empty slide, keeping its place,
    ///     while the other slide is read, and the model carries the note that reports it.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeeplyNestedSlide_CarriesPackageNote()
    {
        // Arrange: a deck whose second slide nests 303 levels deep
        using var stream = new MemoryStream(PptxFixtures.DeckWithDeeplyNestedSlide());

        // Act: read it
        var model = PowerPointOpenXmlReader.Read(stream);

        // Assert: both slides are listed, only the readable one has text, and one note is carried
        Assert.Equal(2, model.Slides.Count);
        Assert.Equal("Readable slide", model.Slides[0].Title);
        Assert.Null(model.Slides[1].Title);
        Assert.Empty(model.Slides[1].TextLines);
        var note = Assert.Single(model.PackageNoteList);
        Assert.StartsWith("1 slide part was not read", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a deck carrying a DTD is refused with an <see cref="InvalidDataException"/> that says so,
    ///     decided by the package guard before any parser runs.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeckWithDtd_ThrowsDtdRefusal()
    {
        // Arrange: a deck whose presentation part opens with a DTD
        using var stream = new MemoryStream(PptxFixtures.DeckWithDtd());

        // Act: read it
        var exception = Assert.Throws<InvalidDataException>(() => PowerPointOpenXmlReader.Read(stream));

        // Assert: the explanation names the DTD and the safety reason, and no parser error lies behind it
        Assert.StartsWith(
            "The presentation contains a DTD (a document type declaration). DocDown refuses DTDs for safety",
            exception.Message,
            StringComparison.Ordinal);
        Assert.Null(exception.InnerException);
    }

    /// <summary>
    ///     Proves a deck whose package relationships entry, which the package reader parses on opening,
    ///     carries a DTD is refused before any parser runs.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_RelationshipsWithDtd_ThrowsDtdRefusal()
    {
        // Arrange: a deck whose package relationships entry declares a DTD
        using var stream = new MemoryStream(
            OfficePackageEditor.TransformEntry(PptxFixtures.DeckWithNotes(), "_rels/.rels", OfficePackageEditor.WithDtd));

        // Act: read it
        var exception = Assert.Throws<InvalidDataException>(() => PowerPointOpenXmlReader.Read(stream));

        // Assert: the explanation is the DTD refusal for a presentation
        Assert.Equal(OfficePackageGuard.DtdRefusalMessage("presentation"), exception.Message);
    }

    /// <summary>
    ///     Proves a presentation part nested beyond the guard's limit is refused with an
    ///     <see cref="InvalidDataException"/> before the SDK loads it.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeeplyNestedPresentationPart_ThrowsInvalidDataException()
    {
        // Arrange: a deck whose presentation part nests 301 levels deep
        using var stream = new MemoryStream(PptxFixtures.DeeplyNestedPresentationPart());

        // Act: read it
        var exception = Assert.Throws<InvalidDataException>(() => PowerPointOpenXmlReader.Read(stream));

        // Assert: the explanation names the presentation's main part
        Assert.StartsWith("The presentation's main part nests its XML", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the reader resolves an embedded picture to an image part carrying its bytes, media
    ///     type, and the authored description as its naming source.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeckWithImage_ExtractsEmbeddedImage()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithImage());

        var model = PowerPointOpenXmlReader.Read(stream);

        var image = Assert.Single(model.Images);
        Assert.Equal("image/png", image.MediaType);
        Assert.Equal(8, image.Bytes.Length);
        Assert.Equal("Company logo", image.Description);
    }

    /// <summary>
    ///     Proves the reader records the slide that references an embedded image in its referrer set
    ///     and exposes the image as a per-slide reference for inline linking — never a template flag or
    ///     a fabricated orphan for a real slide picture.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeckWithImage_RecordsSlideAssociation()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithImage());

        var model = PowerPointOpenXmlReader.Read(stream);

        var image = Assert.Single(model.Images);
        Assert.Equal([1], image.SourcePages);
        Assert.Equal(1, image.SourcePage);
        Assert.False(image.ReferencedByTemplate);

        // The slide exposes the image as an inline reference keyed by the same part URI
        var slide = Assert.Single(model.Slides);
        var reference = Assert.Single(slide.Images);
        Assert.Equal(image.SourceRef, reference.SourceRef);
    }

    /// <summary>
    ///     Proves the reader returns slides in presentation order with their 1-based ordinals.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeckWithNotes_ReturnsSlidesInOrder()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithNotes());

        var model = PowerPointOpenXmlReader.Read(stream);

        Assert.Equal(2, model.Slides.Count);
        Assert.Equal(1, model.Slides[0].Ordinal);
        Assert.Equal(2, model.Slides[1].Ordinal);
        Assert.Equal("Overview", model.Slides[0].Title);
        Assert.Equal("Details", model.Slides[1].Title);
    }

    /// <summary>
    ///     Proves a slide whose relationship id the presentation does not declare is skipped and the
    ///     other slides are read (a fuzz finding: the dangling id made the whole presentation unreadable).
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_UndeclaredSlideRelationship_SkipsSlide()
    {
        // Arrange: the two-slide deck, edited so the first slide names an undeclared relationship id
        var bytes = Edit(PptxFixtures.DeckWithNotes(), document =>
        {
            var first = document.PresentationPart!.Presentation!.SlideIdList!.Elements<DocumentFormat.OpenXml.Presentation.SlideId>().First();
            first.RelationshipId = "rIdUndeclared";
        });
        using var stream = new MemoryStream(bytes);

        // Act: read the edited deck
        var model = PowerPointOpenXmlReader.Read(stream);

        // Assert: only the second slide is read, as the first slide of the result
        var slide = Assert.Single(model.Slides);
        Assert.Equal("Details", slide.Title);
    }

    /// <summary>
    ///     Proves a picture whose embed id the slide does not declare is skipped instead of failing the
    ///     presentation (a fuzz finding: the dangling <c>r:embed</c> made the whole presentation unreadable).
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_UndeclaredImageRelationship_SkipsImage()
    {
        // Arrange: the deck with an image, edited so the picture names an undeclared relationship id
        var bytes = Edit(PptxFixtures.DeckWithImage(), document =>
        {
            foreach (var blip in document.PresentationPart!.SlideParts.SelectMany(slide => slide.Slide!.Descendants<DocumentFormat.OpenXml.Drawing.Blip>()))
            {
                blip.Embed = "rIdUndeclared";
            }
        });
        using var stream = new MemoryStream(bytes);

        // Act: read the edited deck
        var model = PowerPointOpenXmlReader.Read(stream);

        // Assert: the slide is read; the image part, now named by no picture, no longer takes the picture's description
        Assert.Single(model.Slides);
        Assert.All(model.Images, image => Assert.NotEqual("Company logo", image.Description));
    }

    /// <summary>
    ///     Proves the reader extracts a slide's body text lines, separate from its title.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_Slide_ExtractsBodyTextLines()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithNotes());

        var model = PowerPointOpenXmlReader.Read(stream);

        Assert.Contains("First bullet", model.Slides[0].TextLines);
        Assert.Contains("Second bullet", model.Slides[0].TextLines);
        Assert.DoesNotContain("Overview", model.Slides[0].TextLines);
    }

    /// <summary>
    ///     Proves the reader extracts the speaker notes that never appear in any render.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_Slide_ExtractsSpeakerNotes()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithNotes());

        var model = PowerPointOpenXmlReader.Read(stream);

        Assert.Equal("Say this out loud on slide one.", model.Slides[0].Notes);
        Assert.Equal("Remember the caveat on slide two.", model.Slides[1].Notes);
    }

    /// <summary>
    ///     Proves a deck with no notes yields slides whose notes are null.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeckWithoutNotes_YieldsNullNotes()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithoutNotes());

        var model = PowerPointOpenXmlReader.Read(stream);

        Assert.All(model.Slides, slide => Assert.Null(slide.Notes));
    }

    /// <summary>
    ///     Proves a legacy slide comment is read with its author resolved through the presentation's
    ///     comment-author list, rather than left as the bare identifier the comment carries.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeckWithComment_ReadsCommentWithResolvedAuthor()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithComment());

        var model = PowerPointOpenXmlReader.Read(stream);

        var comment = Assert.Single(Assert.Single(model.Slides).Comments);
        Assert.Equal("Dana Reyes", comment.Author);
        Assert.Equal("Tighten this claim before the review board sees it.", comment.Text);
    }

    /// <summary>
    ///     Proves a deck whose only comments are modern persona comments reports no comments but does
    ///     count them, so an unread remark is never mistaken for an absent one.
    /// </summary>
    /// <remarks>
    ///     Reading modern comments is outside this feature's scope, because resolving a persona to a
    ///     name needs the person list and a validation pass neither of which this unit has. Saying
    ///     nothing at all would be the worse failure: a reviewer who wrote three comments in current
    ///     PowerPoint would see an output indistinguishable from one for a deck nobody reviewed. So
    ///     the reader counts what it will not read, and the emitter turns that count into a note.
    /// </remarks>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeckWithModernComments_CountsThemWithoutReadingThem()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithModernComments());

        var model = PowerPointOpenXmlReader.Read(stream);

        Assert.Empty(Assert.Single(model.Slides).Comments);
        Assert.Equal(1, model.ModernCommentCount);
        Assert.Equal(1, model.ModernCommentSlideCount);
    }

    /// <summary>
    ///     Proves a deck with only legacy comments reports no modern comments, so the note that
    ///     announces unread commentary stays silent when there is none.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeckWithComment_CountsNoModernComments()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithComment());

        var model = PowerPointOpenXmlReader.Read(stream);

        Assert.Equal(0, model.ModernCommentCount);
        Assert.Equal(0, model.ModernCommentSlideCount);
    }

    /// <summary>
    ///     Proves each comment stays with the slide that carries it, so a remark on one slide is
    ///     never reported against another.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeckWithCommentsOnTwoSlides_AttributesCommentsToOwningSlide()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithCommentsOnTwoSlides());

        var model = PowerPointOpenXmlReader.Read(stream);

        Assert.Equal(2, model.Slides.Count);

        var first = Assert.Single(model.Slides[0].Comments);
        Assert.Equal(1, model.Slides[0].Ordinal);
        Assert.Equal("Dana Reyes", first.Author);
        Assert.Equal("Opening is too broad.", first.Text);

        var second = Assert.Single(model.Slides[1].Comments);
        Assert.Equal(2, model.Slides[1].Ordinal);
        Assert.Equal("Sam Whitfield", second.Author);
        Assert.Equal("Cite the source for this figure.", second.Text);
    }

    /// <summary>
    ///     Proves a deck with no comments part yields slides carrying no comments rather than an
    ///     error. This is also the shape a deck whose comments are all modern persona comments takes,
    ///     which this reader states plainly it does not read.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeckWithoutComments_YieldsNoComments()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithNotes());

        var model = PowerPointOpenXmlReader.Read(stream);

        Assert.All(model.Slides, slide => Assert.Empty(slide.Comments));
    }

    /// <summary>
    ///     Proves text inside a table is read, one line per row with its cells joined by a pipe.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeckWithTable_ReadsRowsAsLines()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithTable());

        var model = PowerPointOpenXmlReader.Read(stream);

        Assert.Equal(["Name | Value", "Alpha | 42"], Assert.Single(model.Slides).TextLines);
    }

    /// <summary>
    ///     Proves text inside a group shape is read, including a group nested inside another group.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeckWithGroupedShapes_ReadsNestedGroupText()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithGroupedShapes());

        var model = PowerPointOpenXmlReader.Read(stream);

        Assert.Equal(["Grouped text", "Nested text"], Assert.Single(model.Slides).TextLines);
    }

    /// <summary>
    ///     Proves the node text of a SmartArt diagram is read from its diagram data part.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeckWithSmartArt_ReadsNodeText()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithSmartArt());

        var model = PowerPointOpenXmlReader.Read(stream);

        Assert.Equal(["Plan", "Build"], Assert.Single(model.Slides).TextLines);
    }

    /// <summary>
    ///     Proves a soft line break reads as a space and field text is carried into the line, so words
    ///     either side of a break neither run together nor vanish.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_DeckWithBreakAndField_KeepsBreakAndFieldText()
    {
        using var stream = new MemoryStream(PptxFixtures.DeckWithBreakAndField());

        var model = PowerPointOpenXmlReader.Read(stream);

        Assert.Equal("First part second part7", Assert.Single(Assert.Single(model.Slides).TextLines));
    }

    /// <summary>
    ///     Proves bytes that are not an Open XML package are wrapped as a
    ///     <see cref="PowerPointExtractionException"/> so Core sees a structured failure.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_CorruptPackage_ThrowsExtractionException()
    {
        using var stream = new MemoryStream(PptxFixtures.CorruptPptxBytes());

        Assert.Throws<PowerPointExtractionException>(() => PowerPointOpenXmlReader.Read(stream));
    }

    /// <summary>
    ///     Proves a null stream is rejected with an argument exception.
    /// </summary>
    [Fact]
    public void PowerPointOpenXmlReader_Read_NullStream_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => PowerPointOpenXmlReader.Read(null!));
    }

    /// <summary>
    ///     Applies an edit to a copy of a deck and returns the saved bytes.
    /// </summary>
    /// <param name="bytes">The deck bytes.</param>
    /// <param name="edit">The edit to apply to the opened, editable deck.</param>
    /// <returns>The bytes of the edited deck.</returns>
    private static byte[] Edit(byte[] bytes, Action<DocumentFormat.OpenXml.Packaging.PresentationDocument> edit)
    {
        using var stream = new MemoryStream();
        stream.Write(bytes);
        using (var document = DocumentFormat.OpenXml.Packaging.PresentationDocument.Open(stream, true))
        {
            edit(document);
        }

        return stream.ToArray();
    }
}
