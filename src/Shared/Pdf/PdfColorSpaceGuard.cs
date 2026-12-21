using System.Runtime.CompilerServices;
using DemaConsulting.PdfKit;
using DemaConsulting.PdfKit.Objects;

namespace DemaConsulting.DocDown.Pdf.Shared;

/// <summary>
///     Checks, before DocDown hands an image or a page to CanvasNet, that every color space it would
///     resolve ends within a bounded number of steps.
/// </summary>
/// <remarks>
///     <para>
///         A PDF color space can name another one: an ICC-based space its alternate, an indexed space
///         its base, a separation or DeviceN space its alternate, a pattern space its underlying space.
///         A document can make that chain refer back to itself, or nest it without end, and a decoder
///         that follows it without a bound recurses until the process's stack is exhausted, which no
///         exception handler can catch. CanvasNet bounds its own walk, but this check is DocDown's own
///         defense in depth: it costs one pass over the color-space definitions, and it lets DocDown
///         state a fixed reason instead of depending on how a dependency fails.
///     </para>
///     <para>
///         The walk follows PdfKit's object model — references, arrays, dictionaries, and resource
///         names — with an on-path set of definitions and of names (one met again on its own path is
///         a cycle), a limit of <see cref="MaxColorSpaceNesting"/> steps, and a memo of definitions
///         already found to end, each with the number of steps below it, so a sub-space shared by
///         many images or resources is walked once per resource context and a chain is measured in
///         full however its parts were first reached. The
///         page walk visits each resource dictionary once, iteratively, so a chain of nested forms
///         cannot exhaust the stack either. Damaged objects are treated as ends of the chain: whatever
///         cannot be read cannot be followed, and the renderer reports such damage itself.
///     </para>
///     <para>
///         The file is compiled into <c>DemaConsulting.DocDown.Pdf</c> and
///         <c>DemaConsulting.DocDown.Pdf.Rendering</c> as an internal type (a linked source file), so
///         both hand-off points share one implementation without either publishing it as API. All
///         members are static and stateless between calls; each call owns its own sets, so concurrent
///         calls on distinct documents are safe.
///     </para>
/// </remarks>
internal static class PdfColorSpaceGuard
{
    /// <summary>The largest number of steps a color-space chain may take before it is refused as too deep.</summary>
    /// <remarks>
    ///     The same bound PdfKit's own color-space reader applies. Real documents nest at most a few
    ///     levels (for example an indexed space over an ICC-based space over DeviceRGB), so eight leaves
    ///     a wide margin while keeping the walk, and anything handed on, small.
    /// </remarks>
    internal const int MaxColorSpaceNesting = 8;

    /// <summary>The resource category, and the image dictionary key, that names color spaces.</summary>
    private const string ColorSpaceKey = "ColorSpace";

    /// <summary>
    ///     Checks the color spaces of one image: its own, and that of its soft mask.
    /// </summary>
    /// <param name="image">The image PdfKit listed. Must not be null.</param>
    /// <param name="resolver">The resolver of the document the image belongs to. Must not be null.</param>
    /// <returns>
    ///     <see cref="ColorSpaceFinding.Cycle"/> when a color space refers back to itself,
    ///     <see cref="ColorSpaceFinding.TooDeep"/> when a chain takes more than
    ///     <see cref="MaxColorSpaceNesting"/> steps, otherwise <see cref="ColorSpaceFinding.None"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="image"/> or <paramref name="resolver"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the document has been disposed.</exception>
    /// <remarks>
    ///     Names are resolved through the resources the image was drawn with. The soft mask is included
    ///     because the decoder resolves its color space too when it applies the mask. Read-only.
    /// </remarks>
    internal static ColorSpaceFinding Inspect(PdfPageImage image, IPdfObjectResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(resolver);

        var walker = new Walker(resolver);
        var resources = Read(() => image.Resources);

        // The image's own color space, as its dictionary stores it (so a reference keeps its identity)
        var stored = Read(() => image.Dictionary.Get(ColorSpaceKey)) ?? Read(() => image.RawColorSpace);
        var finding = walker.Visit(stored, resources, 1);

        // The soft mask's color space, which the decoder resolves when it applies the mask
        if (finding == ColorSpaceFinding.None && Read(() => image.SoftMask) is { } softMask)
        {
            finding = walker.Visit(Read(() => softMask.Dictionary.Get(ColorSpaceKey)), resources, 1);
        }

        return finding;
    }

    /// <summary>
    ///     Checks every color space a page's content can resolve.
    /// </summary>
    /// <param name="page">The page to check. Must not be null.</param>
    /// <param name="resolver">The resolver of the document the page belongs to. Must not be null.</param>
    /// <returns>The first finding, as for <see cref="Inspect(PdfPageImage, IPdfObjectResolver)"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="page"/> or <paramref name="resolver"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">Thrown when the document has been disposed.</exception>
    /// <remarks>
    ///     <para>
    ///         Walks the page's resource tree, each resource dictionary once: the named color spaces;
    ///         image XObjects (their color space and their soft mask's); form XObjects (their group color
    ///         space and their own resources); patterns (a tiling pattern's resources, a shading
    ///         pattern's shading); shadings; the soft-mask groups of graphics states; the resources of
    ///         Type 3 fonts; and the page's own group color space. Annotation appearances are not walked,
    ///         because the renderer does not draw them.
    ///     </para>
    ///     <para>
    ///         Iterative over resource dictionaries, so the depth of form nesting does not consume the
    ///         stack; only a single color-space chain recurses, and that is bounded by
    ///         <see cref="MaxColorSpaceNesting"/>. Read-only.
    ///     </para>
    /// </remarks>
    internal static ColorSpaceFinding Inspect(PdfPage page, IPdfObjectResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(resolver);

        var walker = new Walker(resolver);
        var pageResources = Read(() => page.Resources);

        // The page's own transparency group color space
        var finding = walker.VisitGroup(Read(() => page.Dictionary.Get("Group")), pageResources);

        // Every resource dictionary reachable from the page, each once
        var pending = new Queue<PdfDictionary>();
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        if (pageResources is not null)
        {
            pending.Enqueue(pageResources);
            seen.Add(pageResources);
        }

        while (pending.Count > 0 && finding == ColorSpaceFinding.None)
        {
            var resources = pending.Dequeue();
            finding = walker.VisitResources(resources, nested =>
            {
                if (seen.Add(nested))
                {
                    pending.Enqueue(nested);
                }
            });
        }

        return finding;
    }

    /// <summary>
    ///     Reads a value from PdfKit's object model, treating damage as absence.
    /// </summary>
    /// <typeparam name="T">The type of the value read.</typeparam>
    /// <param name="read">The read to attempt.</param>
    /// <returns>The value, or <see langword="null"/> when the object model could not supply it.</returns>
    /// <exception cref="ObjectDisposedException">Rethrown: a closed document is the caller's error, not damage.</exception>
    /// <remarks>
    ///     A damaged object cannot be followed, so it ends the chain; the renderer reports damage on
    ///     its own terms. Only <see cref="ObjectDisposedException"/> and cancellation propagate.
    /// </remarks>
    private static T? Read<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
#pragma warning disable CA1031 // Damage anywhere in the object model ends the chain; the renderer reports it
        catch (Exception exception) when (exception is not (ObjectDisposedException or OperationCanceledException))
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>
    ///     One walk over a document's color spaces, holding the on-path set and the memo of definitions found to end.
    /// </summary>
    /// <remarks>Owned by a single call; not thread-safe and never shared.</remarks>
    private sealed class Walker
    {
        /// <summary>The resolver of the document being walked.</summary>
        private readonly IPdfObjectResolver _resolver;

        /// <summary>The definitions on the path currently being followed.</summary>
        private readonly HashSet<NodeKey> _onPath = [];

        /// <summary>The color-space names on the path currently being followed, each with the resources it is looked up in.</summary>
        private readonly HashSet<NameKey> _namesOnPath = [];

        /// <summary>
        ///     The definitions already found to end, per resource context, each with its height: the number
        ///     of steps its longest chain takes, counting itself.
        /// </summary>
        private readonly Dictionary<NodeKey, int> _verified = [];

        /// <summary>The image, form, and pattern streams already walked, so each is walked once.</summary>
        private readonly HashSet<NodeKey> _streams = [];

        /// <summary>
        ///     Initializes a new instance of the <see cref="Walker"/> class.
        /// </summary>
        /// <param name="resolver">The resolver of the document being walked.</param>
        public Walker(IPdfObjectResolver resolver) => _resolver = resolver;

        /// <summary>
        ///     Follows one color-space value to its ends.
        /// </summary>
        /// <param name="value">The value as stored: a name, an array, or a reference to either; may be null.</param>
        /// <param name="resources">The resources names are resolved through; may be null.</param>
        /// <param name="level">The step this value is at, starting at 1.</param>
        /// <returns>The finding for this chain.</returns>
        /// <remarks>
        ///     A device or pattern name ends the chain; any other name is looked up in the resources'
        ///     <c>/ColorSpace</c> dictionary and counts as a step. An array is a definition and counts as a
        ///     step; its family decides which values it refers to. A name or definition met again on its
        ///     own path is a cycle.
        /// </remarks>
        public ColorSpaceFinding Visit(PdfObject? value, PdfDictionary? resources, int level) =>
            Visit(value, resources, level, out _);

        /// <summary>
        ///     Follows one color-space value to its ends, reporting how many steps it takes below and including itself.
        /// </summary>
        /// <param name="value">The value as stored: a name, an array, or a reference to either; may be null.</param>
        /// <param name="resources">The resources names are resolved through; may be null.</param>
        /// <param name="level">The step this value is at, starting at 1.</param>
        /// <param name="height">
        ///     When the finding is <see cref="ColorSpaceFinding.None"/>, the number of steps the longest chain
        ///     from this value takes, counting this value: 0 for a value that is not a step (a device or
        ///     pattern name, a missing value), otherwise at least 1. Undefined for any other finding.
        /// </param>
        /// <returns>The finding for this chain.</returns>
        /// <remarks>
        ///     A device or pattern name ends the chain; any other name is looked up in the resources'
        ///     <c>/ColorSpace</c> dictionary and counts as a step. A name met again on its own path (names
        ///     that refer to one another in a loop) is a cycle, as is an array met again on its own path.
        ///     The on-path checks come before the step limit, so a loop is always reported as a cycle.
        /// </remarks>
        private ColorSpaceFinding Visit(PdfObject? value, PdfDictionary? resources, int level, out int height)
        {
            height = 0;
            switch (Resolve(value))
            {
                case PdfName name when IsTerminalName(name.Value):
                    return ColorSpaceFinding.None;

                case PdfName name:
                    return VisitName(name, resources, level, out height);

                case PdfArray array:
                    return VisitDefinition(value!, array, resources, level, out height);

                default:
                    return ColorSpaceFinding.None;
            }
        }

        /// <summary>
        ///     Follows a color-space name through the resources' <c>/ColorSpace</c> dictionary.
        /// </summary>
        /// <param name="name">The name, which is not a device or pattern name.</param>
        /// <param name="resources">The resources the name is resolved through; may be null.</param>
        /// <param name="level">The step this name is at.</param>
        /// <param name="height">As for <see cref="Visit(PdfObject?, PdfDictionary?, int, out int)"/>.</param>
        /// <returns>The finding for this name.</returns>
        /// <remarks>
        ///     A name is identified by the resource dictionary it is looked up in and its text, so the same
        ///     name in another resource context is a different step. A name that names nothing ends the
        ///     chain after one step.
        /// </remarks>
        private ColorSpaceFinding VisitName(PdfName name, PdfDictionary? resources, int level, out int height)
        {
            height = 0;
            var key = new NameKey(resources, name.Value);
            if (_namesOnPath.Contains(key))
            {
                return ColorSpaceFinding.Cycle;
            }

            if (level > MaxColorSpaceNesting)
            {
                return ColorSpaceFinding.TooDeep;
            }

            var named = Read(() => resources?.Get<PdfDictionary>(ColorSpaceKey, _resolver)?.Get(name));
            if (named is null)
            {
                height = 1;
                return ColorSpaceFinding.None;
            }

            // Follow what the name stands for, with the name on the path
            _namesOnPath.Add(key);
            var finding = Visit(named, resources, level + 1, out var below);
            _namesOnPath.Remove(key);
            height = below + 1;
            return finding;
        }

        /// <summary>
        ///     Checks a transparency group's color space.
        /// </summary>
        /// <param name="group">The group dictionary as stored; may be null.</param>
        /// <param name="resources">The resources its color-space name is resolved through.</param>
        /// <returns>The finding for the group's <c>/CS</c>.</returns>
        public ColorSpaceFinding VisitGroup(PdfObject? group, PdfDictionary? resources) =>
            Resolve(group) is PdfDictionary dictionary
                ? Visit(Read(() => dictionary.Get("CS")), resources, 1)
                : ColorSpaceFinding.None;

        /// <summary>
        ///     Checks one resource dictionary's color spaces, and hands on the resource dictionaries nested in it.
        /// </summary>
        /// <param name="resources">The resource dictionary.</param>
        /// <param name="enqueue">Receives each nested resource dictionary (forms, tiling patterns, Type 3 fonts).</param>
        /// <returns>The first finding.</returns>
        /// <remarks>Each image, form, or pattern stream is examined once per walk, however many dictionaries name it.</remarks>
        public ColorSpaceFinding VisitResources(PdfDictionary resources, Action<PdfDictionary> enqueue)
        {
            // Named color spaces
            foreach (var value in Entries(resources, ColorSpaceKey))
            {
                var finding = Visit(value, resources, 1);
                if (finding != ColorSpaceFinding.None)
                {
                    return finding;
                }
            }

            // Image and form XObjects
            foreach (var value in Entries(resources, "XObject"))
            {
                var finding = VisitXObject(value, resources, enqueue);
                if (finding != ColorSpaceFinding.None)
                {
                    return finding;
                }
            }

            // Patterns, shadings, and soft-mask groups
            var others = VisitPatterns(resources, enqueue);
            if (others == ColorSpaceFinding.None)
            {
                others = VisitShadings(Entries(resources, "Shading"), resources);
            }

            if (others == ColorSpaceFinding.None)
            {
                others = VisitSoftMaskGroups(resources, enqueue);
            }

            // Type 3 fonts, whose glyph procedures run with resources of their own
            VisitType3Fonts(resources, enqueue);
            return others;
        }

        /// <summary>
        ///     Follows the values one color-space array refers to.
        /// </summary>
        /// <param name="stored">The value as stored, used for its identity.</param>
        /// <param name="array">The resolved array.</param>
        /// <param name="resources">The resources names are resolved through.</param>
        /// <param name="level">The step this definition is at.</param>
        /// <param name="height">As for <see cref="Visit(PdfObject?, PdfDictionary?, int, out int)"/>.</param>
        /// <returns>The finding for this definition.</returns>
        /// <remarks>
        ///     <para>
        ///         Checks the on-path set before the step limit, so a definition that refers to itself is
        ///         always reported as a cycle.
        ///     </para>
        ///     <para>
        ///         A definition found to end is remembered per resource context (the names inside it
        ///         resolve through those resources) together with its height, the number of steps its
        ///         longest chain takes counting itself. A remembered definition met again is accepted
        ///         only when the step it is met at plus its height, less one, is within
        ///         <see cref="MaxColorSpaceNesting"/>; otherwise the chain through it is too deep. A
        ///         chain is therefore refused however its parts were first reached: walking the tail of
        ///         a long chain first cannot make the whole chain pass. A remembered definition cannot
        ///         lead back onto the current path, because its whole walk ended without meeting itself.
        ///     </para>
        /// </remarks>
        private ColorSpaceFinding VisitDefinition(PdfObject stored, PdfArray array, PdfDictionary? resources, int level, out int height)
        {
            height = 0;
            var key = NodeKey.Of(stored, array);
            if (_onPath.Contains(key))
            {
                return ColorSpaceFinding.Cycle;
            }

            if (level > MaxColorSpaceNesting)
            {
                return ColorSpaceFinding.TooDeep;
            }

            var memoKey = key with { Context = resources };
            if (_verified.TryGetValue(memoKey, out var remembered))
            {
                height = remembered;
                return level + remembered - 1 > MaxColorSpaceNesting ? ColorSpaceFinding.TooDeep : ColorSpaceFinding.None;
            }

            // Follow every value this definition refers to, with it on the path
            _onPath.Add(key);
            var finding = ColorSpaceFinding.None;
            var deepest = 0;
            foreach (var referred in Referred(array))
            {
                finding = Visit(referred, resources, level + 1, out var below);
                if (finding != ColorSpaceFinding.None)
                {
                    break;
                }

                deepest = Math.Max(deepest, below);
            }

            _onPath.Remove(key);
            if (finding == ColorSpaceFinding.None)
            {
                height = deepest + 1;
                _verified[memoKey] = height;
            }

            return finding;
        }

        /// <summary>
        ///     Lists the color-space values one color-space array refers to, by its family.
        /// </summary>
        /// <param name="array">The color-space array.</param>
        /// <returns>The values as stored, possibly references; empty for a family that refers to nothing.</returns>
        /// <remarks>
        ///     ICC-based: the stream's <c>/Alternate</c>. Indexed: the base. Pattern: the underlying space.
        ///     Separation: the alternate. DeviceN: the alternate, the <c>/Colorants</c> values, and the
        ///     <c>/Process</c> color space. Every other family refers to nothing. Reads leniently: a missing
        ///     or damaged entry is simply not listed.
        /// </remarks>
        private List<PdfObject> Referred(PdfArray array)
        {
            var referred = new List<PdfObject>();
            var family = (Resolve(At(array, 0)) as PdfName)?.Value;
            switch (family)
            {
                case "ICCBased":
                    AddIfPresent(referred, Read(() => (Resolve(At(array, 1)) as PdfStream)?.Dictionary.Get("Alternate")));
                    break;

                case "Indexed" or "I" or "Pattern":
                    AddIfPresent(referred, At(array, 1));
                    break;

                case "Separation":
                    AddIfPresent(referred, At(array, 2));
                    break;

                case "DeviceN":
                    AddIfPresent(referred, At(array, 2));
                    AddDeviceNAttributes(referred, Resolve(At(array, 4)) as PdfDictionary);
                    break;
            }

            return referred;
        }

        /// <summary>
        ///     Adds the color spaces a DeviceN attributes dictionary refers to.
        /// </summary>
        /// <param name="referred">The list to add to.</param>
        /// <param name="attributes">The attributes dictionary; may be null.</param>
        /// <remarks>The <c>/Colorants</c> values are separation spaces; <c>/Process</c> names the process space.</remarks>
        private void AddDeviceNAttributes(List<PdfObject> referred, PdfDictionary? attributes)
        {
            if (attributes is null)
            {
                return;
            }

            if (Read(() => attributes.Get<PdfDictionary>("Colorants", _resolver)?.Values) is { } colorants)
            {
                referred.AddRange(colorants);
            }

            AddIfPresent(referred, Read(() => attributes.Get<PdfDictionary>("Process", _resolver)?.Get(ColorSpaceKey)));
        }

        /// <summary>
        ///     Checks one XObject: an image's color space and soft mask, or a form's group and resources.
        /// </summary>
        /// <param name="value">The XObject as stored.</param>
        /// <param name="resources">The resources it was named in.</param>
        /// <param name="enqueue">Receives a form's own resources.</param>
        /// <returns>The finding.</returns>
        private ColorSpaceFinding VisitXObject(PdfObject value, PdfDictionary resources, Action<PdfDictionary> enqueue)
        {
            if (Resolve(value) is not PdfStream stream || !_streams.Add(NodeKey.Of(value, stream)))
            {
                return ColorSpaceFinding.None;
            }

            var dictionary = stream.Dictionary;
            var subtype = (Resolve(Read(() => dictionary.Get("Subtype"))) as PdfName)?.Value;
            if (subtype == "Image")
            {
                var finding = Visit(Read(() => dictionary.Get(ColorSpaceKey)), resources, 1);
                if (finding == ColorSpaceFinding.None && Read(() => dictionary.Get<PdfStream>("SMask", _resolver)) is { } mask)
                {
                    finding = Visit(Read(() => mask.Dictionary.Get(ColorSpaceKey)), resources, 1);
                }

                return finding;
            }

            return subtype == "Form" ? VisitForm(stream, resources, enqueue) : ColorSpaceFinding.None;
        }

        /// <summary>
        ///     Checks a form's group color space and hands on its resources.
        /// </summary>
        /// <param name="form">The form stream.</param>
        /// <param name="inherited">The resources of the content that draws it, used when the form has none.</param>
        /// <param name="enqueue">Receives the form's own resources.</param>
        /// <returns>The finding for the group color space.</returns>
        private ColorSpaceFinding VisitForm(PdfStream form, PdfDictionary? inherited, Action<PdfDictionary> enqueue)
        {
            var own = Read(() => form.Dictionary.Get<PdfDictionary>("Resources", _resolver));
            if (own is not null)
            {
                enqueue(own);
            }

            return VisitGroup(Read(() => form.Dictionary.Get("Group")), own ?? inherited);
        }

        /// <summary>
        ///     Checks the patterns of a resource dictionary: a tiling pattern's resources, a shading pattern's shading.
        /// </summary>
        /// <param name="resources">The resource dictionary.</param>
        /// <param name="enqueue">Receives a tiling pattern's resources.</param>
        /// <returns>The first finding.</returns>
        private ColorSpaceFinding VisitPatterns(PdfDictionary resources, Action<PdfDictionary> enqueue)
        {
            foreach (var value in Entries(resources, "Pattern"))
            {
                var resolved = Resolve(value);
                if (resolved is PdfStream tiling && _streams.Add(NodeKey.Of(value, tiling)))
                {
                    if (Read(() => tiling.Dictionary.Get<PdfDictionary>("Resources", _resolver)) is { } own)
                    {
                        enqueue(own);
                    }
                }
                else if (resolved is PdfDictionary shadingPattern)
                {
                    var finding = VisitShadings([Read(() => shadingPattern.Get("Shading"))], resources);
                    if (finding != ColorSpaceFinding.None)
                    {
                        return finding;
                    }
                }
            }

            return ColorSpaceFinding.None;
        }

        /// <summary>
        ///     Checks the color spaces of shadings.
        /// </summary>
        /// <param name="shadings">The shadings as stored (dictionaries or streams); null entries are skipped.</param>
        /// <param name="resources">The resources color-space names are resolved through.</param>
        /// <returns>The first finding.</returns>
        private ColorSpaceFinding VisitShadings(IEnumerable<PdfObject?> shadings, PdfDictionary resources)
        {
            foreach (var value in shadings)
            {
                var dictionary = Resolve(value) switch
                {
                    PdfStream stream => stream.Dictionary,
                    PdfDictionary plain => plain,
                    _ => null
                };
                if (dictionary is null)
                {
                    continue;
                }

                var finding = Visit(Read(() => dictionary.Get(ColorSpaceKey)), resources, 1);
                if (finding != ColorSpaceFinding.None)
                {
                    return finding;
                }
            }

            return ColorSpaceFinding.None;
        }

        /// <summary>
        ///     Checks the soft-mask groups of a resource dictionary's graphics states.
        /// </summary>
        /// <param name="resources">The resource dictionary.</param>
        /// <param name="enqueue">Receives each group form's resources.</param>
        /// <returns>The first finding.</returns>
        private ColorSpaceFinding VisitSoftMaskGroups(PdfDictionary resources, Action<PdfDictionary> enqueue)
        {
            foreach (var value in Entries(resources, "ExtGState"))
            {
                if (Resolve(value) is not PdfDictionary state
                    || Read(() => state.Get<PdfDictionary>("SMask", _resolver)) is not { } softMask
                    || Read(() => softMask.Get("G")) is not { } groupValue
                    || Resolve(groupValue) is not PdfStream group
                    || !_streams.Add(NodeKey.Of(groupValue, group)))
                {
                    continue;
                }

                var finding = VisitForm(group, resources, enqueue);
                if (finding != ColorSpaceFinding.None)
                {
                    return finding;
                }
            }

            return ColorSpaceFinding.None;
        }

        /// <summary>
        ///     Hands on the resources of a resource dictionary's Type 3 fonts, whose glyph procedures draw content.
        /// </summary>
        /// <param name="resources">The resource dictionary.</param>
        /// <param name="enqueue">Receives each Type 3 font's resources.</param>
        private void VisitType3Fonts(PdfDictionary resources, Action<PdfDictionary> enqueue)
        {
            foreach (var value in Entries(resources, "Font"))
            {
                if (Resolve(value) is PdfDictionary font
                    && (Resolve(Read(() => font.Get("Subtype"))) as PdfName)?.Value == "Type3"
                    && Read(() => font.Get<PdfDictionary>("Resources", _resolver)) is { } own)
                {
                    enqueue(own);
                }
            }
        }

        /// <summary>
        ///     Lists the values of one category of a resource dictionary, as stored.
        /// </summary>
        /// <param name="resources">The resource dictionary.</param>
        /// <param name="category">The category, such as <c>ColorSpace</c> or <c>XObject</c>.</param>
        /// <returns>The values, possibly references; empty when the category is absent or unreadable.</returns>
        private ICollection<PdfObject> Entries(PdfDictionary resources, string category) =>
            Read(() => resources.Get<PdfDictionary>(category, _resolver)?.Values) ?? [];

        /// <summary>
        ///     Follows a value's references to the direct object it stands for.
        /// </summary>
        /// <param name="value">The value; may be null.</param>
        /// <returns>The direct object, or <see langword="null"/> when absent or unreadable.</returns>
        private PdfObject? Resolve(PdfObject? value) =>
            value is null ? null : Read(() => _resolver.Resolve(value));

        /// <summary>
        ///     Reads one element of an array as stored, or null when the array is too short.
        /// </summary>
        /// <param name="array">The array.</param>
        /// <param name="index">The zero-based index.</param>
        /// <returns>The element, possibly a reference, or <see langword="null"/>.</returns>
        private static PdfObject? At(PdfArray array, int index) => index < array.Count ? array[index] : null;

        /// <summary>
        ///     Adds a value to a list when it is present.
        /// </summary>
        /// <param name="list">The list.</param>
        /// <param name="value">The value; skipped when null.</param>
        private static void AddIfPresent(List<PdfObject> list, PdfObject? value)
        {
            if (value is not null)
            {
                list.Add(value);
            }
        }

        /// <summary>
        ///     Tells whether a color-space name ends a chain without a resource lookup.
        /// </summary>
        /// <param name="name">The name, without its slash.</param>
        /// <returns><see langword="true"/> for the device spaces, their inline-image abbreviations, and <c>Pattern</c>.</returns>
        private static bool IsTerminalName(string name) => name is
            "DeviceGray" or "DeviceRGB" or "DeviceCMYK" or "Pattern" or "G" or "RGB" or "CMYK";
    }

    /// <summary>
    ///     The identity of one object in the walk: its object identity when stored as a reference, else the instance.
    /// </summary>
    /// <param name="Id">The referenced object's identity, when the value was stored as a reference.</param>
    /// <param name="Instance">The direct object, compared by reference, when the value was stored directly.</param>
    /// <param name="Context">The resource dictionary a memo entry belongs to, compared by reference; null otherwise.</param>
    /// <remarks>
    ///     A reference is identified by its object identity, so a definition reached again through any
    ///     reference to it is recognized even if the object model returns a new instance; a direct object
    ///     can only be reached through its container, so its instance identifies it.
    /// </remarks>
    private readonly record struct NodeKey(PdfObjectId? Id, object? Instance, object? Context)
    {
        /// <summary>
        ///     Creates the identity of a value as stored.
        /// </summary>
        /// <param name="stored">The value as stored.</param>
        /// <param name="direct">The direct object it resolved to.</param>
        /// <returns>The identity.</returns>
        public static NodeKey Of(PdfObject stored, PdfObject direct) =>
            stored is PdfReference reference ? new NodeKey(reference.Id, null, null) : new NodeKey(null, direct, null);

        /// <summary>Compares two identities: object identities by value, instances and contexts by reference.</summary>
        /// <param name="other">The identity to compare with.</param>
        /// <returns><see langword="true"/> when both name the same object in the same context.</returns>
        public bool Equals(NodeKey other) =>
            Nullable.Equals(Id, other.Id) && ReferenceEquals(Instance, other.Instance) && ReferenceEquals(Context, other.Context);

        /// <summary>Returns a hash code consistent with <see cref="Equals(NodeKey)"/>.</summary>
        /// <returns>The hash code.</returns>
        public override int GetHashCode() => HashCode.Combine(
            Id,
            Instance is null ? 0 : RuntimeHelpers.GetHashCode(Instance),
            Context is null ? 0 : RuntimeHelpers.GetHashCode(Context));
    }

    /// <summary>
    ///     The identity of one color-space name on a path: the resource dictionary it is looked up in and its text.
    /// </summary>
    /// <param name="Resources">The resource dictionary, compared by reference; null when there are none.</param>
    /// <param name="Name">The name, without its slash, compared by ordinal comparison.</param>
    private readonly record struct NameKey(PdfDictionary? Resources, string Name)
    {
        /// <summary>Compares two identities: resources by reference, names by ordinal comparison.</summary>
        /// <param name="other">The identity to compare with.</param>
        /// <returns><see langword="true"/> when both are the same name in the same resource dictionary.</returns>
        public bool Equals(NameKey other) =>
            ReferenceEquals(Resources, other.Resources) && string.Equals(Name, other.Name, StringComparison.Ordinal);

        /// <summary>Returns a hash code consistent with <see cref="Equals(NameKey)"/>.</summary>
        /// <returns>The hash code.</returns>
        public override int GetHashCode() => HashCode.Combine(
            Resources is null ? 0 : RuntimeHelpers.GetHashCode(Resources),
            StringComparer.Ordinal.GetHashCode(Name));
    }
}

/// <summary>
///     What <see cref="PdfColorSpaceGuard"/> found in the color spaces it walked.
/// </summary>
/// <remarks>Each value other than <see cref="None"/> maps to one fixed reason in the caller's note.</remarks>
internal enum ColorSpaceFinding
{
    /// <summary>Every color-space chain ends within the limit.</summary>
    None,

    /// <summary>A color space refers back to itself.</summary>
    Cycle,

    /// <summary>A color-space chain takes more than <see cref="PdfColorSpaceGuard.MaxColorSpaceNesting"/> steps.</summary>
    TooDeep
}
