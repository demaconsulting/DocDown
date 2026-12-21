namespace DemaConsulting.DocDown.TestSupport;

/// <summary>
///     The place in a page where <see cref="ColorSpaceCyclePdf.CycleInContext"/> puts a self-referencing color space.
/// </summary>
/// <remarks>
///     One value per context the color-space guard's requirements list, so a parameterized test can prove each
///     context is walked. In every fixture the cycle is the same indexed space whose base is itself.
/// </remarks>
public enum ColorSpaceCycleContext
{
    /// <summary>A form XObject's own resources name the cyclic space, and the form fills in it.</summary>
    FormResources,

    /// <summary>A form XObject's transparency group (<c>/Group /CS</c>) is the cyclic space.</summary>
    FormGroup,

    /// <summary>A tiling pattern's own resources name the cyclic space, and the pattern cell fills in it.</summary>
    TilingPatternResources,

    /// <summary>A named pattern color space (<c>[/Pattern …]</c>) has the cyclic space as its underlying space.</summary>
    PatternUnderlyingSpace,

    /// <summary>A shading pattern's shading has the cyclic space as its color space.</summary>
    ShadingPattern,

    /// <summary>A shading named in the page's <c>/Shading</c> resources, painted with <c>sh</c>, has the cyclic space.</summary>
    Shading,

    /// <summary>A graphics state's soft-mask group (<c>/SMask /G</c>) has the cyclic space as its group color space.</summary>
    SoftMaskGroup,

    /// <summary>A Type 3 font's own resources name the cyclic space, and its glyph procedure fills in it.</summary>
    Type3FontResources,

    /// <summary>The page's own transparency group (<c>/Group /CS</c>) is the cyclic space.</summary>
    PageGroup,

    /// <summary>A drawn image's soft mask has the cyclic space as its color space; the image itself is DeviceGray.</summary>
    ImageSoftMask
}
