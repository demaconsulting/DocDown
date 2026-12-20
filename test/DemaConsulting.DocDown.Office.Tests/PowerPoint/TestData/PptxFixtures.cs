using DemaConsulting.DocDown.Office.Tests.TestData;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using D = DocumentFormat.OpenXml.Drawing;
using Dgm = DocumentFormat.OpenXml.Drawing.Diagrams;
using O21 = DocumentFormat.OpenXml.Office2021.PowerPoint.Comment;
using P = DocumentFormat.OpenXml.Presentation;

namespace DemaConsulting.DocDown.Office.Tests.PowerPoint.TestData;

/// <summary>
///     Builds every deck the test suite needs, at test time, from the Open XML SDK.
/// </summary>
/// <remarks>
///     No binary <c>.pptx</c> is committed to this repository. Each fixture is synthesized here when
///     the test that needs it runs, which keeps the repository text-only and makes the exact content
///     of every fixture readable in the same place it is asserted against. All members are static and
///     pure apart from their allocations.
/// </remarks>
public static class PptxFixtures
{
    /// <summary>
    ///     Builds arbitrary bytes for a legacy <c>.ppt</c> fixture whose content is never read.
    /// </summary>
    /// <returns>Placeholder bytes.</returns>
    /// <remarks>Used where selection fails before any extractor opens the deck.</remarks>
    public static byte[] LegacyPptBytes() => "This is a placeholder for a legacy binary PowerPoint deck."u8.ToArray();

    /// <summary>
    ///     Builds a two-slide deck where both slides carry a title, body text, and speaker notes.
    /// </summary>
    /// <returns>The deck bytes.</returns>
    public static byte[] DeckWithNotes() => Build(presentationPart =>
    {
        AddSlide(presentationPart, 256U, "Overview", ["First bullet", "Second bullet"], "Say this out loud on slide one.");
        AddSlide(presentationPart, 257U, "Details", ["Detail line"], "Remember the caveat on slide two.");
    });

    /// <summary>
    ///     Builds a two-slide deck with titles and body text but no speaker notes on any slide.
    /// </summary>
    /// <returns>The deck bytes.</returns>
    public static byte[] DeckWithoutNotes() => Build(presentationPart =>
    {
        AddSlide(presentationPart, 256U, "Alpha", ["Alpha body"], notes: null);
        AddSlide(presentationPart, 257U, "Beta", ["Beta body"], notes: null);
    });

    /// <summary>
    ///     Builds a single-slide deck carrying one legacy slide comment whose author the
    ///     presentation's comment-author list names.
    /// </summary>
    /// <returns>The deck bytes.</returns>
    public static byte[] DeckWithComment() => Build(presentationPart =>
    {
        AddCommentAuthors(presentationPart, [(0U, "Dana Reyes")]);
        var slidePart = AddSlide(presentationPart, 256U, "Overview", ["First bullet"], notes: null);
        AddComments(slidePart, [(0U, "Tighten this claim before the review board sees it.")]);
    });

    /// <summary>
    ///     Builds a two-slide deck with a comment on each slide by a different author, so
    ///     comment-to-slide attribution can be proven rather than assumed from a single-slide case.
    /// </summary>
    /// <returns>The deck bytes.</returns>
    public static byte[] DeckWithCommentsOnTwoSlides() => Build(presentationPart =>
    {
        AddCommentAuthors(presentationPart, [(0U, "Dana Reyes"), (1U, "Sam Whitfield")]);

        var first = AddSlide(presentationPart, 256U, "Overview", ["First bullet"], notes: null);
        AddComments(first, [(0U, "Opening is too broad.")]);

        var second = AddSlide(presentationPart, 257U, "Details", ["Detail line"], notes: null);
        AddComments(second, [(1U, "Cite the source for this figure.")]);
    });

    /// <summary>
    ///     Builds a single-slide deck whose only comments are modern persona comments, carried in the
    ///     Office 2021 comment part rather than the legacy slide-comments part.
    /// </summary>
    /// <returns>The deck bytes.</returns>
    /// <remarks>
    ///     This is the shape current desktop and web PowerPoint writes. No legacy comments part and no
    ///     comment-author list are attached on purpose: the whole point of the fixture is a deck whose
    ///     commentary the reader does not read, so that a deck with unread comments can be told apart
    ///     from a deck with none. The comment carries only an identifier and an author identifier,
    ///     because only its presence is counted — nothing downstream reads the persona or the text.
    /// </remarks>
    public static byte[] DeckWithModernComments() => Build(presentationPart =>
    {
        var slidePart = AddSlide(presentationPart, 256U, "Overview", ["First bullet"], notes: null);
        AddModernComments(slidePart, 1);
    });

    /// <summary>
    ///     Builds a single-slide deck carrying one embedded PNG picture with an authored description,
    ///     so the image reader and the sink-write pipeline can be exercised end to end.
    /// </summary>
    /// <returns>The deck bytes.</returns>
    public static byte[] DeckWithImage() => Build(presentationPart =>
    {
        var slidePart = presentationPart.AddNewPart<SlidePart>();

        var imagePart = slidePart.AddImagePart(ImagePartType.Png);
        using (var stream = imagePart.GetStream(FileMode.Create, FileAccess.Write))
        {
            stream.Write([1, 2, 3, 4, 5, 6, 7, 8], 0, 8);
        }

        var relationshipId = slidePart.GetIdOfPart(imagePart);

        var shapeTree = new P.ShapeTree();
        shapeTree.AppendChild(GroupShapeProperties());
        shapeTree.AppendChild(TextShape(2U, "Title", P.PlaceholderValues.Title, ["Illustrated"]));
        shapeTree.AppendChild(PictureShape(3U, "Logo", "Company logo", relationshipId));

        var commonSlideData = new P.CommonSlideData();
        commonSlideData.AppendChild(shapeTree);
        var slide = new P.Slide();
        slide.AppendChild(commonSlideData);
        slidePart.Slide = slide;

        var slideIdList = presentationPart.Presentation!.SlideIdList!;
        slideIdList.AppendChild(new P.SlideId { Id = 256U, RelationshipId = presentationPart.GetIdOfPart(slidePart) });
    });

    /// <summary>
    ///     Builds a single-slide deck carrying one embedded EMF vector metafile picture with an
    ///     authored description, so the vector-passthrough caveat can be exercised end to end.
    /// </summary>
    /// <returns>The deck bytes.</returns>
    public static byte[] DeckWithVectorImage() => Build(presentationPart =>
    {
        var slidePart = presentationPart.AddNewPart<SlidePart>();

        var imagePart = slidePart.AddImagePart(ImagePartType.Emf);
        using (var stream = imagePart.GetStream(FileMode.Create, FileAccess.Write))
        {
            stream.Write([0x01, 0x00, 0x00, 0x00, 0x45, 0x4D, 0x46, 0x20], 0, 8);
        }

        var relationshipId = slidePart.GetIdOfPart(imagePart);

        var shapeTree = new P.ShapeTree();
        shapeTree.AppendChild(GroupShapeProperties());
        shapeTree.AppendChild(TextShape(2U, "Title", P.PlaceholderValues.Title, ["Schematic"]));
        shapeTree.AppendChild(PictureShape(3U, "Schematic", "Wiring schematic", relationshipId));

        var commonSlideData = new P.CommonSlideData();
        commonSlideData.AppendChild(shapeTree);
        var slide = new P.Slide();
        slide.AppendChild(commonSlideData);
        slidePart.Slide = slide;

        var slideIdList = presentationPart.Presentation!.SlideIdList!;
        slideIdList.AppendChild(new P.SlideId { Id = 256U, RelationshipId = presentationPart.GetIdOfPart(slidePart) });
    });

    /// <summary>
    ///     Builds a single-slide deck whose title is followed by a body shape with a soft line break and a
    ///     field, so line-break and field text can be proven to survive reading.
    /// </summary>
    /// <returns>The deck bytes.</returns>
    public static byte[] DeckWithBreakAndField() => Build(presentationPart =>
    {
        AddShapeSlide(presentationPart, 256U, (tree, _) =>
        {
            var shape = TextShape(3U, "Body", P.PlaceholderValues.Body, ["unused"]);
            var paragraph = shape.TextBody!.Elements<D.Paragraph>().Single();
            paragraph.RemoveAllChildren();
            paragraph.AppendChild(With(new D.Run(), new D.Text("First part")));
            paragraph.AppendChild(new D.Break());
            paragraph.AppendChild(With(new D.Run(), new D.Text("second part")));
            paragraph.AppendChild(With(
                new D.Field { Id = "{00000000-0000-0000-0000-000000000001}", Type = "datetime" }, new D.Text("7")));
            tree.AppendChild(shape);
        });
    });

    /// <summary>
    ///     Builds a single-slide deck whose body is a two-row, two-column table.
    /// </summary>
    /// <returns>The deck bytes.</returns>
    public static byte[] DeckWithTable() => Build(presentationPart =>
    {
        AddShapeSlide(presentationPart, 256U, (tree, _) =>
        {
            var table = new D.Table(new D.TableProperties(), new D.TableGrid(new D.GridColumn { Width = 1000L }, new D.GridColumn { Width = 1000L }));
            table.AppendChild(TableRow("Name", "Value"));
            table.AppendChild(TableRow("Alpha", "42"));
            tree.AppendChild(GraphicFrame(
                4U, "Table", With(new D.GraphicData { Uri = "http://schemas.openxmlformats.org/drawingml/2006/table" }, table)));
        });
    });

    /// <summary>
    ///     Builds a single-slide deck whose body is a group shape holding a text shape and, nested one level
    ///     deeper, a second group holding another text shape.
    /// </summary>
    /// <returns>The deck bytes.</returns>
    public static byte[] DeckWithGroupedShapes() => Build(presentationPart =>
    {
        AddShapeSlide(presentationPart, 256U, (tree, _) =>
        {
            var inner = NewGroup(6U);
            inner.AppendChild(TextShape(7U, "Inner", P.PlaceholderValues.Body, ["Nested text"]));
            var outer = NewGroup(4U);
            outer.AppendChild(TextShape(5U, "Grouped", P.PlaceholderValues.Body, ["Grouped text"]));
            outer.AppendChild(inner);
            tree.AppendChild(outer);
        });
    });

    /// <summary>
    ///     Builds a single-slide deck whose body is a SmartArt diagram with two node texts.
    /// </summary>
    /// <returns>The deck bytes.</returns>
    public static byte[] DeckWithSmartArt() => Build(presentationPart =>
    {
        AddShapeSlide(presentationPart, 256U, (tree, slidePart) =>
        {
            var dataPart = slidePart.AddNewPart<DiagramDataPart>();
            var points = new Dgm.PointList();
            foreach (var (id, text) in new[] { ("{00000000-0000-0000-0000-000000000011}", "Plan"), ("{00000000-0000-0000-0000-000000000012}", "Build") })
            {
                points.AppendChild(With(
                    new Dgm.Point { ModelId = id },
                    With(new Dgm.TextBody(), new D.BodyProperties(), new D.ListStyle(), TextParagraph(text))));
            }

            dataPart.DataModelRoot = With(new Dgm.DataModelRoot(), points);
            var relationshipIds = new Dgm.RelationshipIds { DataPart = slidePart.GetIdOfPart(dataPart) };
            tree.AppendChild(GraphicFrame(
                4U, "Diagram", With(new D.GraphicData { Uri = "http://schemas.openxmlformats.org/drawingml/2006/diagram" }, relationshipIds)));
        });
    });

    /// <summary>
    ///     Builds a deck whose bytes are not an Open XML package.
    /// </summary>
    /// <returns>Placeholder bytes that no package reader can open.</returns>
    public static byte[] CorruptPptxBytes() => "This is not a zip package, so no presentation can be opened from it."u8.ToArray();

    /// <summary>The PresentationML namespace, for parts the containment fixtures write as raw XML.</summary>
    private const string PresentationNamespace = "http://schemas.openxmlformats.org/presentationml/2006/main";

    /// <summary>The content type of a presentation's main part.</summary>
    private const string PresentationContentType =
        "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml";

    /// <summary>
    ///     Builds a two-slide deck whose second slide nests 303 levels deep inside an extension element.
    /// </summary>
    /// <returns>The deck bytes.</returns>
    /// <remarks>
    ///     The deep slide is past the guard's limit, so it is set aside and read as empty while the
    ///     first slide is still read. Its part is written as raw XML, because the SDK serializes a DOM by
    ///     recursion. Invented text only.
    /// </remarks>
    public static byte[] DeckWithDeeplyNestedSlide() => Build(presentationPart =>
    {
        AddSlide(presentationPart, 256U, "Readable slide", ["Body on the readable slide"], notes: null);

        var deepPart = presentationPart.AddNewPart<SlidePart>();
        using (var xml = OfficePackageEditor.AsStream(
            $"<p:sld xmlns:p=\"{PresentationNamespace}\"><p:cSld><p:spTree/></p:cSld>"
            + "<p:extLst><p:ext uri=\"{00000000-0000-0000-0000-000000000000}\">"
            + OfficePackageEditor.Nested(300)
            + "</p:ext></p:extLst></p:sld>"))
        {
            deepPart.FeedData(xml);
        }

        presentationPart.Presentation!.SlideIdList!.AppendChild(
            new P.SlideId { Id = 257U, RelationshipId = presentationPart.GetIdOfPart(deepPart) });
    });

    /// <summary>
    ///     Builds a two-slide deck whose presentation part declares a relationship to a part the package
    ///     does not contain.
    /// </summary>
    /// <returns>The deck bytes.</returns>
    /// <remarks>
    ///     A relationship to a missing part makes the Open XML SDK fail the whole relationship map of the
    ///     presentation part, so no slide could be found without the guard. Invented content only.
    /// </remarks>
    public static byte[] DeckWithRelationshipToMissingPart() => OfficePackageEditor.AddRelationship(
        DeckWithNotes(),
        PresentationContentType,
        "media/missing.png",
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image",
        System.IO.Packaging.TargetMode.Internal);

    /// <summary>
    ///     Builds a deck whose presentation part opens with a document type declaration (DTD).
    /// </summary>
    /// <returns>The deck bytes.</returns>
    /// <remarks>
    ///     The declaration defines one harmless internal entity and nothing references it: the presence
    ///     of a DTD alone is what DocDown refuses.
    /// </remarks>
    public static byte[] DeckWithDtd() => OfficePackageEditor.ReplaceFirstPart(
        DeckWithNotes(),
        PresentationContentType,
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
        + "<!DOCTYPE p:presentation [<!ENTITY greeting \"hello\">]>"
        + $"<p:presentation xmlns:p=\"{PresentationNamespace}\"><p:sldIdLst/></p:presentation>");

    /// <summary>
    ///     Builds a deck whose presentation part nests 301 levels deep.
    /// </summary>
    /// <returns>The deck bytes.</returns>
    /// <remarks>The main part is past the guard's limit, so the deck cannot be read at all.</remarks>
    public static byte[] DeeplyNestedPresentationPart() => OfficePackageEditor.ReplaceFirstPart(
        DeckWithNotes(),
        PresentationContentType,
        $"<p:presentation xmlns:p=\"{PresentationNamespace}\">{OfficePackageEditor.Nested(300)}</p:presentation>");

    /// <summary>
    ///     Appends the given children to a parent element and returns it.
    /// </summary>
    /// <typeparam name="T">The parent element type.</typeparam>
    /// <param name="parent">The parent element.</param>
    /// <param name="children">The children to append, in order.</param>
    /// <returns>The same parent element.</returns>
    private static T With<T>(T parent, params OpenXmlElement[] children)
        where T : OpenXmlCompositeElement
    {
        foreach (var child in children)
        {
            parent.AppendChild(child);
        }

        return parent;
    }

    /// <summary>
    ///     Builds a paragraph holding one text run.
    /// </summary>
    /// <param name="text">The run text.</param>
    /// <returns>The paragraph.</returns>
    private static D.Paragraph TextParagraph(string text) =>
        With(new D.Paragraph(), With(new D.Run(), new D.Text(text)));

    /// <summary>
    ///     Adds a titled slide and lets the caller append further shapes to its shape tree.    /// </summary>
    /// <param name="presentationPart">The presentation part.</param>
    /// <param name="slideId">The unique slide identifier.</param>
    /// <param name="addShapes">The action that appends shapes, given the tree and the slide part.</param>
    private static void AddShapeSlide(
        PresentationPart presentationPart, uint slideId, Action<P.ShapeTree, SlidePart> addShapes)
    {
        var slidePart = presentationPart.AddNewPart<SlidePart>();
        var shapeTree = new P.ShapeTree();
        shapeTree.AppendChild(GroupShapeProperties());
        shapeTree.AppendChild(TextShape(2U, "Title", P.PlaceholderValues.Title, ["Shapes"]));
        addShapes(shapeTree, slidePart);

        var commonSlideData = new P.CommonSlideData();
        commonSlideData.AppendChild(shapeTree);
        var slide = new P.Slide();
        slide.AppendChild(commonSlideData);
        slidePart.Slide = slide;

        presentationPart.Presentation!.SlideIdList!.AppendChild(
            new P.SlideId { Id = slideId, RelationshipId = presentationPart.GetIdOfPart(slidePart) });
    }

    /// <summary>
    ///     Builds an empty group shape with the mandatory properties.
    /// </summary>
    /// <param name="id">The group's drawing id.</param>
    /// <returns>The group shape.</returns>
    private static P.GroupShape NewGroup(uint id)
    {
        var properties = new P.NonVisualGroupShapeProperties(
            new P.NonVisualDrawingProperties { Id = id, Name = $"Group {id}" },
            new P.NonVisualGroupShapeDrawingProperties(),
            new P.ApplicationNonVisualDrawingProperties());
        var group = new P.GroupShape();
        group.AppendChild(properties);
        group.AppendChild(new P.GroupShapeProperties());
        return group;
    }

    /// <summary>
    ///     Builds a graphic frame around the given graphic data.
    /// </summary>
    /// <param name="id">The frame's drawing id.</param>
    /// <param name="name">The frame's name.</param>
    /// <param name="data">The graphic data to host.</param>
    /// <returns>The graphic frame.</returns>
    private static P.GraphicFrame GraphicFrame(uint id, string name, D.GraphicData data)
    {
        var frame = new P.GraphicFrame();
        frame.AppendChild(new P.NonVisualGraphicFrameProperties(
            new P.NonVisualDrawingProperties { Id = id, Name = name },
            new P.NonVisualGraphicFrameDrawingProperties(),
            new P.ApplicationNonVisualDrawingProperties()));
        frame.AppendChild(new P.Transform());
        frame.AppendChild(With(new D.Graphic(), data));
        return frame;
    }

    /// <summary>
    ///     Builds a table row of single-paragraph cells.
    /// </summary>
    /// <param name="cells">The cell texts.</param>
    /// <returns>The table row.</returns>
    private static D.TableRow TableRow(params string[] cells)
    {
        var row = new D.TableRow { Height = 370840L };
        foreach (var cell in cells)
        {
            row.AppendChild(With(
                new D.TableCell(),
                With(new D.TextBody(), new D.BodyProperties(), new D.ListStyle(), TextParagraph(cell)),
                new D.TableCellProperties()));
        }

        return row;
    }

    /// <summary>
    ///     Builds a picture shape referencing an embedded image part, with an authored description.
    /// </summary>
    /// <param name="id">The shape's non-visual drawing id.</param>
    /// <param name="name">The picture object name.</param>
    /// <param name="description">The authored description (alt text).</param>
    /// <param name="relationshipId">The relationship id of the embedded image part.</param>
    /// <returns>The picture element.</returns>
    private static P.Picture PictureShape(uint id, string name, string description, string relationshipId)
    {
        var nonVisualPictureProperties = new P.NonVisualPictureProperties(
            new P.NonVisualDrawingProperties { Id = id, Name = name, Description = description },
            new P.NonVisualPictureDrawingProperties(),
            new P.ApplicationNonVisualDrawingProperties());

        var blipFill = new P.BlipFill();
        blipFill.AppendChild(new D.Blip { Embed = relationshipId });
        var stretch = new D.Stretch();
        stretch.AppendChild(new D.FillRectangle());
        blipFill.AppendChild(stretch);

        var picture = new P.Picture();
        picture.AppendChild(nonVisualPictureProperties);
        picture.AppendChild(blipFill);
        picture.AppendChild(new P.ShapeProperties());
        return picture;
    }

    /// <summary>
    ///     Builds a deck and returns its bytes, applying the supplied population action to the
    ///     presentation part.
    /// </summary>
    /// <param name="populate">The action that adds slides to the presentation part.</param>
    /// <returns>The deck bytes.</returns>
    private static byte[] Build(Action<PresentationPart> populate)
    {
        using var stream = new MemoryStream();
        using (var document = PresentationDocument.Create(stream, PresentationDocumentType.Presentation))
        {
            var presentationPart = document.AddPresentationPart();
            presentationPart.Presentation = new P.Presentation();
            presentationPart.Presentation.AppendChild(new P.SlideIdList());
            populate(presentationPart);
            presentationPart.Presentation.Save();
        }

        return stream.ToArray();
    }

    /// <summary>
    ///     Adds a slide carrying a title, body lines, and optional speaker notes, and registers it in
    ///     the slide-id list.
    /// </summary>
    /// <param name="presentationPart">The presentation part.</param>
    /// <param name="slideId">The unique slide identifier (>= 256).</param>
    /// <param name="title">The slide title.</param>
    /// <param name="body">The body text lines.</param>
    /// <param name="notes">The speaker notes, or <see langword="null"/> for none.</param>
    /// <returns>The slide part, so a caller may attach a comments part to it.</returns>
    private static SlidePart AddSlide(
        PresentationPart presentationPart, uint slideId, string title, IReadOnlyList<string> body, string? notes)
    {
        var slidePart = presentationPart.AddNewPart<SlidePart>();

        var shapeTree = new P.ShapeTree();
        shapeTree.AppendChild(GroupShapeProperties());
        shapeTree.AppendChild(TextShape(2U, "Title", P.PlaceholderValues.Title, [title]));
        shapeTree.AppendChild(TextShape(3U, "Body", P.PlaceholderValues.Body, body));

        var commonSlideData = new P.CommonSlideData();
        commonSlideData.AppendChild(shapeTree);
        var slide = new P.Slide();
        slide.AppendChild(commonSlideData);
        slidePart.Slide = slide;

        if (notes is not null)
        {
            AddNotes(slidePart, notes);
        }

        var slideIdList = presentationPart.Presentation!.SlideIdList!;
        slideIdList.AppendChild(new P.SlideId { Id = slideId, RelationshipId = presentationPart.GetIdOfPart(slidePart) });
        return slidePart;
    }

    /// <summary>
    ///     Attaches the presentation's comment-author list, naming the people slide comments cite.
    /// </summary>
    /// <param name="presentationPart">The presentation part.</param>
    /// <param name="authors">Each author as the identifier a comment cites and the display name.</param>
    /// <remarks>
    ///     A slide comment carries only an author identifier, so without this part no comment could be
    ///     attributed; writing it here is what makes the author-resolution path real rather than
    ///     assumed.
    /// </remarks>
    private static void AddCommentAuthors(
        PresentationPart presentationPart, IReadOnlyList<(uint Id, string Name)> authors)
    {
        var authorList = new P.CommentAuthorList();
        foreach (var (id, name) in authors)
        {
            authorList.AppendChild(new P.CommentAuthor
            {
                Id = id,
                Name = name,
                Initials = name[..1],
                LastIndex = 1U,
                ColorIndex = 0U
            });
        }

        var part = presentationPart.AddNewPart<CommentAuthorsPart>();
        part.CommentAuthorList = authorList;
    }

    /// <summary>
    ///     Attaches a legacy slide-comments part to a slide.
    /// </summary>
    /// <param name="slidePart">The slide part to attach the comments to.</param>
    /// <param name="comments">Each comment as its author identifier and text.</param>
    /// <remarks>
    ///     The position element is written because the comment schema requires it before the text,
    ///     even though nothing downstream reads where on the slide the remark was pinned.
    /// </remarks>
    private static void AddComments(
        SlidePart slidePart, IReadOnlyList<(uint AuthorId, string Text)> comments)
    {
        var commentList = new P.CommentList();
        var index = 1U;
        foreach (var (authorId, text) in comments)
        {
            commentList.AppendChild(new P.Comment
            {
                AuthorId = authorId,
                Index = index,
                DateTime = new DateTimeValue(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
                Position = new P.Position { X = 100L, Y = 100L },
                Text = new P.Text(text)
            });
            index++;
        }

        var part = slidePart.AddNewPart<SlideCommentsPart>();
        part.CommentList = commentList;
    }

    /// <summary>
    ///     Attaches a modern persona comment part to a slide.
    /// </summary>
    /// <param name="slidePart">The slide part to attach the comments to.</param>
    /// <param name="count">How many comments to write.</param>
    /// <remarks>
    ///     Each comment is given the identifiers the schema names and nothing else. The reader counts
    ///     these comments to report them as present-but-unread, so their bodies and personas are
    ///     deliberately absent: a fixture that supplied them would suggest they are read.
    /// </remarks>
    private static void AddModernComments(SlidePart slidePart, int count)
    {
        var commentList = new O21.CommentList();
        for (var index = 0; index < count; index++)
        {
            commentList.AppendChild(new O21.Comment
            {
                Id = $"{{00000000-0000-0000-0000-00000000000{index}}}",
                AuthorId = "{11111111-1111-1111-1111-111111111111}",
                Created = new DateTimeValue(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc))
            });
        }

        var part = slidePart.AddNewPart<PowerPointCommentPart>();
        part.CommentList = commentList;
    }

    /// <summary>
    ///     Attaches a notes slide carrying the given narration in a body placeholder.
    /// </summary>
    /// <param name="slidePart">The slide part to attach notes to.</param>
    /// <param name="notes">The narration text.</param>
    private static void AddNotes(SlidePart slidePart, string notes)
    {
        var notesPart = slidePart.AddNewPart<NotesSlidePart>();

        var shapeTree = new P.ShapeTree();
        shapeTree.AppendChild(GroupShapeProperties());
        shapeTree.AppendChild(TextShape(2U, "Notes Placeholder", P.PlaceholderValues.Body, [notes]));

        var commonSlideData = new P.CommonSlideData();
        commonSlideData.AppendChild(shapeTree);
        var notesSlide = new P.NotesSlide();
        notesSlide.AppendChild(commonSlideData);
        notesPart.NotesSlide = notesSlide;
    }

    /// <summary>
    ///     Builds the mandatory group-shape properties every shape tree begins with.
    /// </summary>
    /// <returns>The non-visual group-shape properties element.</returns>
    private static P.NonVisualGroupShapeProperties GroupShapeProperties()
    {
        var properties = new P.NonVisualGroupShapeProperties();
        properties.AppendChild(new P.NonVisualDrawingProperties { Id = 1U, Name = string.Empty });
        properties.AppendChild(new P.NonVisualGroupShapeDrawingProperties());
        properties.AppendChild(new P.ApplicationNonVisualDrawingProperties());
        return properties;
    }

    /// <summary>
    ///     Builds a text shape of the given placeholder type carrying the given paragraphs.
    /// </summary>
    /// <param name="id">The shape's non-visual drawing id.</param>
    /// <param name="name">The shape's name.</param>
    /// <param name="placeholder">The placeholder type (title or body).</param>
    /// <param name="paragraphs">The paragraph texts.</param>
    /// <returns>The shape element.</returns>
    private static P.Shape TextShape(uint id, string name, P.PlaceholderValues placeholder, IReadOnlyList<string> paragraphs)
    {
        var applicationProperties = new P.ApplicationNonVisualDrawingProperties();
        applicationProperties.AppendChild(new P.PlaceholderShape { Type = placeholder });

        var nonVisualShapeProperties = new P.NonVisualShapeProperties();
        nonVisualShapeProperties.AppendChild(new P.NonVisualDrawingProperties { Id = id, Name = name });
        nonVisualShapeProperties.AppendChild(new P.NonVisualShapeDrawingProperties());
        nonVisualShapeProperties.AppendChild(applicationProperties);

        var textBody = new P.TextBody();
        textBody.AppendChild(new D.BodyProperties());
        textBody.AppendChild(new D.ListStyle());
        foreach (var paragraph in paragraphs)
        {
            var run = new D.Run();
            run.AppendChild(new D.Text(paragraph));
            var element = new D.Paragraph();
            element.AppendChild(run);
            textBody.AppendChild(element);
        }

        var shape = new P.Shape();
        shape.AppendChild(nonVisualShapeProperties);
        shape.AppendChild(new P.ShapeProperties());
        shape.AppendChild(textBody);
        return shape;
    }
}
