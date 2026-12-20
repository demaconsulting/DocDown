using System.IO.Packaging;
using DemaConsulting.DocDown.Office.Tests.Word.TestData;

namespace DemaConsulting.DocDown.Office.Tests;

/// <summary>
///     Unit tests for <see cref="OfficePackageGuard"/>, measuring packages synthesized at test time.
/// </summary>
/// <remarks>
///     The guard's only collaborator is <c>System.IO.Packaging</c>, a documented dependency, which the
///     tests also use to inspect a rewritten package. No Open XML SDK reader is involved, so each test
///     observes exactly what the guard hands on.
/// </remarks>
public class OfficePackageGuardTests
{
    /// <summary>
    ///     Proves an ordinary package is returned byte-for-byte with no notes, so documents that need no
    ///     protection read exactly as before.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_ShallowPackage_ReturnsPackageUnchangedWithoutNotes()
    {
        // Arrange: an ordinary document with a header, a table, and an image
        var package = DocxFixtures.CleanDocument();

        // Act: prepare it
        var prepared = OfficePackageGuard.Prepare(package, "document");

        // Assert: the very same bytes come back with nothing to report
        Assert.Same(package, prepared.Bytes);
        Assert.Empty(prepared.Notes);
    }

    /// <summary>
    ///     Proves a main part and a secondary part nested exactly at the limit are both kept, so the
    ///     boundary is inclusive.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_PartAtDepthLimit_IsKept()
    {
        // Arrange: one document whose body, and one whose header, nests exactly to the limit
        var deepBody = DocxFixtures.DocumentWithBodyDepth(OfficePackageGuard.MaxElementDepth);
        var deepHeader = DocxFixtures.DocumentWithHeaderDepth(OfficePackageGuard.MaxElementDepth);

        // Act: prepare both
        var preparedBody = OfficePackageGuard.Prepare(deepBody, "document");
        var preparedHeader = OfficePackageGuard.Prepare(deepHeader, "document");

        // Assert: neither is changed nor reported
        Assert.Same(deepBody, preparedBody.Bytes);
        Assert.Empty(preparedBody.Notes);
        Assert.Same(deepHeader, preparedHeader.Bytes);
        Assert.Empty(preparedHeader.Notes);
    }

    /// <summary>
    ///     Proves a secondary part one level past the limit is emptied in a rewritten copy and reported
    ///     by its role, never by its part name.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_SecondaryPartBeyondDepthLimit_BlanksPartAndReturnsRoleNote()
    {
        // Arrange: a document whose header nests one level past the limit
        var package = DocxFixtures.DocumentWithHeaderDepth(OfficePackageGuard.MaxElementDepth + 1);

        // Act: prepare it
        var prepared = OfficePackageGuard.Prepare(package, "document");

        // Assert: one note names the header by role and states the limit, without the part name
        var note = Assert.Single(prepared.Notes);
        Assert.Equal(
            "1 header part was not read because its XML nests more than 256 levels deep, beyond what DocDown reads safely.",
            note);
        Assert.DoesNotContain(".xml", note, StringComparison.Ordinal);

        // Assert: the rewritten header holds only its empty root, and the copy needs no further change
        Assert.NotSame(package, prepared.Bytes);
        Assert.Equal("<w:hdr", ReadHeaderXml(prepared.Bytes)[..6]);
        Assert.DoesNotContain("<d:n", ReadHeaderXml(prepared.Bytes), StringComparison.Ordinal);
        var again = OfficePackageGuard.Prepare(prepared.Bytes, "document");
        Assert.Empty(again.Notes);
    }

    /// <summary>
    ///     Proves a main part one level past the limit refuses the whole package with an explanation
    ///     that names the document noun and the limit.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_MainPartBeyondDepthLimit_ThrowsInvalidDataException()
    {
        // Arrange: a document whose main part nests one level past the limit
        var package = DocxFixtures.DocumentWithBodyDepth(OfficePackageGuard.MaxElementDepth + 1);

        // Act: prepare it
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.Prepare(package, "workbook"));

        // Assert: the explanation is plain and names the limit
        Assert.Equal(
            "The workbook's main part nests its XML more than 256 levels deep, beyond what DocDown reads safely, "
            + "so the workbook cannot be read.",
            exception.Message);
    }

    /// <summary>
    ///     Proves bytes that are not a package at all are handed on unchanged, so the SDK reports its
    ///     usual error rather than one the guard invented.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_NonPackageBytes_ReturnsPackageUnchanged()
    {
        // Arrange: bytes that are not a Zip package
        var package = "This is not a package."u8.ToArray();

        // Act: prepare them
        var prepared = OfficePackageGuard.Prepare(package, "document");

        // Assert: the very same bytes come back with nothing to report
        Assert.Same(package, prepared.Bytes);
        Assert.Empty(prepared.Notes);
    }

    /// <summary>
    ///     Proves a relationship to a part the package does not contain is removed in a rewritten copy and
    ///     reported in one note that names neither the part nor the relationship type.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_RelationshipToMissingPart_RemovesItAndReturnsNote()
    {
        // Arrange: an ordinary document whose main part declares an image relationship to a missing part
        var package = DocxFixtures.DocumentWithRelationshipToMissingPart();

        // Act: prepare it
        var prepared = OfficePackageGuard.Prepare(package, "document");

        // Assert: one plain note, naming no part path
        var note = Assert.Single(prepared.Notes);
        Assert.Equal(
            "1 relationship in the package points to a part that is missing, so that item was skipped.",
            note);
        Assert.DoesNotContain("missing.png", note, StringComparison.Ordinal);

        // Assert: the dangling relationship is gone from the copy, and the copy needs no further change
        Assert.DoesNotContain(MainPartRelationshipTargets(prepared.Bytes), target => target.EndsWith("missing.png", StringComparison.Ordinal));
        Assert.Contains(MainPartRelationshipTargets(package), target => target.EndsWith("missing.png", StringComparison.Ordinal));
        Assert.Empty(OfficePackageGuard.Prepare(prepared.Bytes, "document").Notes);
    }

    /// <summary>
    ///     Proves an external relationship, whose target is never a part of the package, is left alone.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_ExternalRelationship_IsKept()
    {
        // Arrange: an ordinary document whose main part declares an external hyperlink
        var package = DocxFixtures.DocumentWithExternalRelationship();

        // Act: prepare it
        var prepared = OfficePackageGuard.Prepare(package, "document");

        // Assert: the very same bytes come back with nothing to report
        Assert.Same(package, prepared.Bytes);
        Assert.Empty(prepared.Notes);
    }

    /// <summary>
    ///     Proves a package with a document type declaration in one of its parts is identified as
    ///     carrying a DTD.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ContainsDtd_PartWithDoctype_ReturnsTrue()
    {
        // Arrange: a document whose main part opens with a DTD
        var package = DocxFixtures.DocumentWithDtd();

        // Act: look for a DTD
        var found = OfficePackageGuard.ContainsDtd(package);

        // Assert: it is found
        Assert.True(found);
    }

    /// <summary>
    ///     Proves an ordinary package, and bytes that are not a package, are not identified as carrying
    ///     a DTD, so another fault is never mislabeled as a DTD refusal.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ContainsDtd_NoDoctype_ReturnsFalse()
    {
        // Arrange: an ordinary document and bytes that are not a package
        var ordinary = DocxFixtures.CleanDocument();
        var notPackage = "This is not a package."u8.ToArray();

        // Act: look for a DTD in each
        var foundInOrdinary = OfficePackageGuard.ContainsDtd(ordinary);
        var foundInNotPackage = OfficePackageGuard.ContainsDtd(notPackage);

        // Assert: none is found
        Assert.False(foundInOrdinary);
        Assert.False(foundInNotPackage);
    }

    /// <summary>
    ///     Lists the targets of the relationships the main part of a document package declares.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <returns>The original target strings, internal and external.</returns>
    private static List<string> MainPartRelationshipTargets(byte[] package)
    {
        using var stream = new MemoryStream(package, writable: false);
        using var opened = Package.Open(stream, FileMode.Open, FileAccess.Read);
        var main = opened.GetParts().Single(part => part.ContentType.EndsWith("document.main+xml", StringComparison.Ordinal));
        return main.GetRelationships().Select(relationship => relationship.TargetUri.OriginalString).ToList();
    }

    /// <summary>
    ///     Reads the text of the single header part of a document package.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <returns>The header part's XML text, without any XML declaration.</returns>
    private static string ReadHeaderXml(byte[] package)
    {
        using var stream = new MemoryStream(package, writable: false);
        using var opened = Package.Open(stream, FileMode.Open, FileAccess.Read);
        var header = opened.GetParts().Single(part => part.ContentType.EndsWith("header+xml", StringComparison.Ordinal));
        using var reader = new StreamReader(header.GetStream(FileMode.Open, FileAccess.Read));
        var xml = reader.ReadToEnd();
        var start = xml.IndexOf("<w:", StringComparison.Ordinal);
        return xml[start..];
    }
}
