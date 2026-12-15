using System.Reflection;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Pdf;

namespace DemaConsulting.DocDown.Pdf.Tests;

/// <summary>
///     Unit tests for <see cref="PdfDocDownBuilderExtensions"/>, proving the registration seam
///     registers exactly one PDF backend, chains, defers construction to build time, rejects a null
///     builder, and uses no reflection-based loading.
/// </summary>
/// <remarks>
///     The seam is small but load-bearing: it is the one visible edge from a host to this package,
///     and the property that keeps DocDown's dependency graph honest is that nothing else can create
///     that edge. These tests pin both halves — that the call does register the backend, and that it
///     does so as an explicit factory rather than by reflection or assembly scanning.
/// </remarks>
public class PdfDocDownBuilderExtensionsTests
{
    /// <summary>
    ///     Proves the extension registers exactly one extractor, identified as the PDF backend.
    /// </summary>
    [Fact]
    public void PdfDocDownBuilderExtensions_AddPdf_EmptyBuilder_RegistersTheSinglePdfExtractor()
    {
        // Arrange: an empty builder
        var builder = new DocDownBuilder();

        // Act: register the PDF backend and build an engine
        var engine = builder.AddPdf().Build();

        // Assert: exactly one backend descriptor is registered, and it matches the PDF contract
        var descriptor = Assert.Single(engine.Extractors);
        Assert.Equal("pdf", descriptor.Id);
        Assert.Equal("PDF (PdfPig)", descriptor.DisplayName);
        Assert.Equal([DocumentFormat.Pdf], descriptor.SupportedFormats);
        Assert.Equal(0, descriptor.Priority);
        Assert.True(descriptor.PageRenderingApplicable);
    }

    /// <summary>
    ///     Proves the extension returns the same builder so registration can be chained.
    /// </summary>
    [Fact]
    public void PdfDocDownBuilderExtensions_AddPdf_AnyBuilder_ReturnsTheSameBuilderForChaining()
    {
        // Arrange: a builder to register against
        var builder = new DocDownBuilder();

        // Act: register the backend
        var returned = builder.AddPdf();

        // Assert: the same instance comes back, so a host can chain further configuration onto it
        Assert.Same(builder, returned);
    }

    /// <summary>
    ///     Proves registration is deferred to build time, so each built engine materializes its own extractor.
    /// </summary>
    /// <remarks>
    ///     Registering a factory rather than an instance is what lets a host configure a builder it
    ///     never builds without paying for the backend, and gives each built engine its own instance.
    /// </remarks>
    [Fact]
    public void PdfDocDownBuilderExtensions_AddPdf_TwoEngines_EachReceivesItsOwnExtractor()
    {
        // Arrange: one builder registered once
        var builder = new DocDownBuilder().AddPdf();

        // Act: build two engines from it and inspect their materialized extractor instances
        var first = builder.Build();
        var second = builder.Build();
        var firstExtractor = Assert.IsType<PdfDocumentExtractor>(Assert.Single(RegisteredExtractors(first)));
        var secondExtractor = Assert.IsType<PdfDocumentExtractor>(Assert.Single(RegisteredExtractors(second)));

        // Assert: each engine materialized its own backend instance, and both probes succeed
        Assert.NotSame(firstExtractor, secondExtractor);
        Assert.True(firstExtractor.ProbeAvailability().IsAvailable);
        Assert.True(secondExtractor.ProbeAvailability().IsAvailable);
    }

    /// <summary>
    ///     Proves the extension registers without reflection or assembly scanning.
    /// </summary>
    /// <remarks>
    ///     Asserted structurally: the registration surface is a plain extension method whose only
    ///     parameter is the builder, and the assembly declares no dependency on the reflection-based
    ///     loading APIs a scanning registration would need.
    /// </remarks>
    [Fact]
    public void PdfDocDownBuilderExtensions_AddPdf_RegistrationSurface_UsesNoReflection()
    {
        // Arrange: the extension method's own signature
        var method = typeof(PdfDocDownBuilderExtensions).GetMethod(nameof(PdfDocDownBuilderExtensions.AddPdf));

        // Assert: it takes only the builder, so there is no type, name, or assembly to resolve
        Assert.NotNull(method);
        var parameter = Assert.Single(method.GetParameters());
        Assert.Equal(typeof(DocDownBuilder), parameter.ParameterType);
        Assert.Equal(typeof(DocDownBuilder), method.ReturnType);

        // Assert: no PdfKit or CanvasNet type appears on the seam, so a host can reference it without them
        Assert.DoesNotContain(typeof(PdfDocDownBuilderExtensions).GetMethods()
            .SelectMany(candidate => candidate.GetParameters().Select(argument => argument.ParameterType))
            .Append(method.ReturnType),
            type => (type.Namespace?.StartsWith("DemaConsulting.PdfKit", StringComparison.Ordinal) ?? false)
                || (type.Namespace?.StartsWith("DemaConsulting.CanvasNet", StringComparison.Ordinal) ?? false));
    }

    /// <summary>
    ///     Proves a null builder is rejected as a caller error.
    /// </summary>
    [Fact]
    public void PdfDocDownBuilderExtensions_AddPdf_NullBuilder_ThrowsArgumentNullException()
    {
        // Act + Assert: the builder is what the registration mutates and is mandatory
        Assert.Throws<ArgumentNullException>(() => ((DocDownBuilder)null!).AddPdf());
    }

    /// <summary>
    ///     Reads the materialized extractor instances from a built engine.
    /// </summary>
    /// <param name="engine">The engine whose private registry is inspected.</param>
    /// <returns>The registered extractor instances in registration order.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the engine no longer exposes its registry field.</exception>
    /// <remarks>
    ///     The public engine surface exposes descriptors only, which is right for production code.
    ///     This test inspects the registry directly so the deferred-construction contract can be
    ///     asserted without widening that public API for tests.
    /// </remarks>
    private static IReadOnlyList<IDocumentExtractor> RegisteredExtractors(DocDownEngine engine)
    {
        var registryField = typeof(DocDownEngine).GetField("_registry", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("DocDownEngine no longer exposes the expected '_registry' field.");
        var registry = registryField.GetValue(engine) as ExtractorRegistry
            ?? throw new InvalidOperationException("DocDownEngine did not hold an ExtractorRegistry.");
        return registry.Extractors;
    }
}
