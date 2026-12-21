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
///         Every object the walk keeps track of is identified by its object identity when it is stored
///         as a reference, and by its instance only when it is stored directly, because resolving the
///         same reference again may yield a new instance: a resource graph whose forms name one another
///         is therefore recognized as already visited however often its references are resolved. A
///         resource context — what a color-space name resolves through — is identified by the
///         resources' <c>/ColorSpace</c> dictionary, so an image, form, pattern, or soft mask reused from
///         two resource dictionaries is checked in each context whose names could resolve differently.
///         As a backstop the walk visits at most <see cref="MaxNodesVisited"/> nodes; a document that
///         needs more is refused (<see cref="ColorSpaceFinding.TooComplex"/>) rather than checked without
///         a bound.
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

    /// <summary>The most nodes one check visits before it refuses the image or page as too complex to check.</summary>
    /// <remarks>
    ///     A node is a resource dictionary, a resource entry, or a color-space value met on a chain, each
    ///     counted every time it is visited. Real pages visit a few thousand; a million, each a dictionary
    ///     lookup, keeps the check to about a second, while a crafted resource graph that reuses many
    ///     streams across many resource contexts, or fans a color space out across many shared
    ///     definitions, is refused rather than walked without a bound.
    /// </remarks>
    internal const int MaxNodesVisited = 1_000_000;

    /// <summary>The resource category, and the image dictionary key, that names color spaces.</summary>
    private const string ColorSpaceKey = "ColorSpace";

    /// <summary>The dictionary key of the resources a form, tiling pattern, Type 3 font, or page draws with.</summary>
    private const string ResourcesKey = "Resources";

    /// <summary>
    ///     Checks the color spaces of one image: its own, and that of its soft mask.
    /// </summary>
    /// <param name="image">The image PdfKit listed. Must not be null.</param>
    /// <param name="resolver">The resolver of the document the image belongs to. Must not be null.</param>
    /// <returns>
    ///     <see cref="ColorSpaceFinding.Cycle"/> when a color space refers back to itself,
    ///     <see cref="ColorSpaceFinding.TooDeep"/> when a chain takes more than
    ///     <see cref="MaxColorSpaceNesting"/> steps, <see cref="ColorSpaceFinding.TooComplex"/> when the
    ///     check would visit more than <see cref="MaxNodesVisited"/> nodes, otherwise
    ///     <see cref="ColorSpaceFinding.None"/>.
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
        var scope = walker.ScopeOf(Read(() => image.Resources));

        // The image's own color space, as its dictionary stores it (so a reference keeps its identity)
        var stored = Read(() => image.Dictionary.Get(ColorSpaceKey)) ?? Read(() => image.RawColorSpace);
        var finding = walker.Visit(stored, scope, 1);

        // The soft mask's color space, which the decoder resolves when it applies the mask
        if (finding == ColorSpaceFinding.None && Read(() => image.SoftMask) is { } softMask)
        {
            finding = walker.Visit(Read(() => softMask.Dictionary.Get(ColorSpaceKey)), scope, 1);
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
    ///         <see cref="MaxColorSpaceNesting"/>. A resource dictionary is visited once per identity
    ///         (its object identity when stored as a reference), so a cyclic resource graph ends, and
    ///         the whole walk is bounded by <see cref="MaxNodesVisited"/>. Read-only.
    ///     </para>
    /// </remarks>
    internal static ColorSpaceFinding Inspect(PdfPage page, IPdfObjectResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(resolver);

        var walker = new Walker(resolver);
        var pageResources = Read(() => page.Resources);

        // The page's own transparency group color space
        var finding = walker.VisitGroup(Read(() => page.Dictionary.Get("Group")), walker.ScopeOf(pageResources));

        // Every resource dictionary reachable from the page, each once by its stable identity
        var pending = new Queue<ResourceDictionary>();
        var seen = new HashSet<ObjectKey>();
        if (pageResources is not null)
        {
            var stored = Read(() => page.Dictionary.Get(ResourcesKey)) as PdfReference;
            var root = new ResourceDictionary(pageResources, ObjectKey.Of((PdfObject?)stored ?? pageResources, pageResources));
            pending.Enqueue(root);
            seen.Add(root.Identity);
        }

        while (pending.Count > 0 && finding == ColorSpaceFinding.None)
        {
            var resources = pending.Dequeue();
            finding = walker.VisitResources(resources.Dictionary, nested =>
            {
                if (seen.Add(nested.Identity))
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
    ///     One walk over a document's color spaces, holding the on-path set, the memo of definitions found to end,
    ///     and the count of nodes visited.
    /// </summary>
    /// <remarks>Owned by a single call; not thread-safe and never shared.</remarks>
    private sealed class Walker
    {
        /// <summary>The resolver of the document being walked.</summary>
        private readonly IPdfObjectResolver _resolver;

        /// <summary>The definitions on the path currently being followed.</summary>
        private readonly HashSet<ObjectKey> _onPath = [];

        /// <summary>The color-space names on the path currently being followed, each with the context it is looked up in.</summary>
        private readonly HashSet<NameKey> _namesOnPath = [];

        /// <summary>
        ///     The definitions already found to end, per resource context, each with its height: the number
        ///     of steps its longest chain takes, counting itself.
        /// </summary>
        private readonly Dictionary<ContextualKey, int> _verified = [];

        /// <summary>The image, form, pattern, and soft-mask streams already walked, each once per resource context.</summary>
        private readonly HashSet<ContextualKey> _streams = [];

        /// <summary>The number of nodes visited so far, against <see cref="MaxNodesVisited"/>.</summary>
        private int _visited;

        /// <summary>
        ///     Initializes a new instance of the <see cref="Walker"/> class.
        /// </summary>
        /// <param name="resolver">The resolver of the document being walked.</param>
        public Walker(IPdfObjectResolver resolver) => _resolver = resolver;

        /// <summary>
        ///     Describes the resource context of a resource dictionary: the <c>/ColorSpace</c> dictionary its names resolve through.
        /// </summary>
        /// <param name="resources">The resource dictionary; may be null.</param>
        /// <returns>
        ///     The context, identified by the <c>/ColorSpace</c> dictionary's object identity when it is stored
        ///     as a reference, else by its instance; the empty context, shared by every resource dictionary
        ///     that names no color space, when there is none.
        /// </returns>
        /// <remarks>
        ///     Two resource dictionaries that share one <c>/ColorSpace</c> dictionary resolve every name alike,
        ///     so they are one context; any other two are different contexts.
        /// </remarks>
        public Scope ScopeOf(PdfDictionary? resources)
        {
            var stored = resources is null ? null : Read(() => resources.Get(ColorSpaceKey));
            return stored is not null && Resolve(stored) is PdfDictionary colorSpaces
                ? new Scope(colorSpaces, ObjectKey.Of(stored, colorSpaces))
                : default;
        }

        /// <summary>
        ///     Follows one color-space value to its ends.
        /// </summary>
        /// <param name="value">The value as stored: a name, an array, or a reference to either; may be null.</param>
        /// <param name="scope">The resource context names are resolved through.</param>
        /// <param name="level">The step this value is at, starting at 1.</param>
        /// <returns>The finding for this chain.</returns>
        /// <remarks>
        ///     A device or pattern name ends the chain; any other name is looked up in the context's
        ///     <c>/ColorSpace</c> dictionary and counts as a step. An array is a definition and counts as a
        ///     step; its family decides which values it refers to. A name or definition met again on its
        ///     own path is a cycle.
        /// </remarks>
        public ColorSpaceFinding Visit(PdfObject? value, Scope scope, int level) =>
            Visit(value, scope, level, out _);

        /// <summary>
        ///     Follows one color-space value to its ends, reporting how many steps it takes below and including itself.
        /// </summary>
        /// <param name="value">The value as stored: a name, an array, or a reference to either; may be null.</param>
        /// <param name="scope">The resource context names are resolved through.</param>
        /// <param name="level">The step this value is at, starting at 1.</param>
        /// <param name="height">
        ///     When the finding is <see cref="ColorSpaceFinding.None"/>, the number of steps the longest chain
        ///     from this value takes, counting this value: 0 for a value that is not a step (a device or
        ///     pattern name, a missing value), otherwise at least 1. Undefined for any other finding.
        /// </param>
        /// <returns>The finding for this chain.</returns>
        /// <remarks>
        ///     A device or pattern name ends the chain; any other name is looked up in the context's
        ///     <c>/ColorSpace</c> dictionary and counts as a step. A name met again on its own path (names
        ///     that refer to one another in a loop) is a cycle, as is an array met again on its own path.
        ///     The on-path checks come before the step limit, so a loop is always reported as a cycle. Each
        ///     call counts as one node visited.
        /// </remarks>
        private ColorSpaceFinding Visit(PdfObject? value, Scope scope, int level, out int height)
        {
            height = 0;
            if (!TryVisitNode())
            {
                return ColorSpaceFinding.TooComplex;
            }

            switch (Resolve(value))
            {
                case PdfName name when IsTerminalName(name.Value):
                    return ColorSpaceFinding.None;

                case PdfName name:
                    return VisitName(name, scope, level, out height);

                case PdfArray array:
                    return VisitDefinition(value!, array, scope, level, out height);

                default:
                    return ColorSpaceFinding.None;
            }
        }

        /// <summary>
        ///     Counts one node visited, against <see cref="MaxNodesVisited"/>.
        /// </summary>
        /// <returns><see langword="true"/> while the count is within the limit; once past it, <see langword="false"/> on every call.</returns>
        /// <remarks>Side effect: advances the count.</remarks>
        private bool TryVisitNode()
        {
            if (_visited >= MaxNodesVisited)
            {
                return false;
            }

            _visited++;
            return true;
        }

        /// <summary>
        ///     Follows a color-space name through the context's <c>/ColorSpace</c> dictionary.
        /// </summary>
        /// <param name="name">The name, which is not a device or pattern name.</param>
        /// <param name="scope">The resource context the name is resolved through.</param>
        /// <param name="level">The step this name is at.</param>
        /// <param name="height">As for <see cref="Visit(PdfObject?, Scope, int, out int)"/>.</param>
        /// <returns>The finding for this name.</returns>
        /// <remarks>
        ///     A name is identified by the context it is looked up in and its text, so the same name in
        ///     another context is a different step. A name that names nothing ends the chain after one step.
        /// </remarks>
        private ColorSpaceFinding VisitName(PdfName name, Scope scope, int level, out int height)
        {
            height = 0;
            var key = new NameKey(scope.Identity, name.Value);
            if (_namesOnPath.Contains(key))
            {
                return ColorSpaceFinding.Cycle;
            }

            if (level > MaxColorSpaceNesting)
            {
                return ColorSpaceFinding.TooDeep;
            }

            var colorSpaces = scope.ColorSpaces;
            var named = colorSpaces is null ? null : Read(() => colorSpaces.Get(name));
            if (named is null)
            {
                height = 1;
                return ColorSpaceFinding.None;
            }

            // Follow what the name stands for, with the name on the path
            _namesOnPath.Add(key);
            var finding = Visit(named, scope, level + 1, out var below);
            _namesOnPath.Remove(key);
            height = below + 1;
            return finding;
        }

        /// <summary>
        ///     Checks a transparency group's color space.
        /// </summary>
        /// <param name="group">The group dictionary as stored; may be null.</param>
        /// <param name="scope">The resource context its color-space name is resolved through.</param>
        /// <returns>The finding for the group's <c>/CS</c>.</returns>
        public ColorSpaceFinding VisitGroup(PdfObject? group, Scope scope) =>
            Resolve(group) is PdfDictionary dictionary
                ? Visit(Read(() => dictionary.Get("CS")), scope, 1)
                : ColorSpaceFinding.None;

        /// <summary>
        ///     Checks one resource dictionary's color spaces, and hands on the resource dictionaries nested in it.
        /// </summary>
        /// <param name="resources">The resource dictionary.</param>
        /// <param name="enqueue">Receives each nested resource dictionary (forms, tiling patterns, soft-mask groups, Type 3 fonts).</param>
        /// <returns>The first finding.</returns>
        /// <remarks>
        ///     Each image, form, pattern, or soft-mask stream is examined once per resource context, however
        ///     many dictionaries name it. The dictionary and each of its resource entries count as nodes visited.
        /// </remarks>
        public ColorSpaceFinding VisitResources(PdfDictionary resources, Action<ResourceDictionary> enqueue)
        {
            if (!TryVisitNode())
            {
                return ColorSpaceFinding.TooComplex;
            }

            var scope = ScopeOf(resources);

            // Named color spaces
            foreach (var value in Entries(resources, ColorSpaceKey))
            {
                var finding = Visit(value, scope, 1);
                if (finding != ColorSpaceFinding.None)
                {
                    return finding;
                }
            }

            // Image and form XObjects
            foreach (var value in Entries(resources, "XObject"))
            {
                var finding = TryVisitNode() ? VisitXObject(value, scope, enqueue) : ColorSpaceFinding.TooComplex;
                if (finding != ColorSpaceFinding.None)
                {
                    return finding;
                }
            }

            // Patterns, shadings, soft-mask groups, and Type 3 fonts, whose glyph procedures run with resources of their own
            var others = VisitPatterns(resources, scope, enqueue);
            if (others == ColorSpaceFinding.None)
            {
                others = VisitShadings(Entries(resources, "Shading"), scope);
            }

            if (others == ColorSpaceFinding.None)
            {
                others = VisitSoftMaskGroups(resources, scope, enqueue);
            }

            if (others == ColorSpaceFinding.None)
            {
                others = VisitType3Fonts(resources, enqueue);
            }

            return others;
        }

        /// <summary>
        ///     Follows the values one color-space array refers to.
        /// </summary>
        /// <param name="stored">The value as stored, used for its identity.</param>
        /// <param name="array">The resolved array.</param>
        /// <param name="scope">The resource context names are resolved through.</param>
        /// <param name="level">The step this definition is at.</param>
        /// <param name="height">As for <see cref="Visit(PdfObject?, Scope, int, out int)"/>.</param>
        /// <returns>The finding for this definition.</returns>
        /// <remarks>
        ///     <para>
        ///         Checks the on-path set before the step limit, so a definition that refers to itself is
        ///         always reported as a cycle.
        ///     </para>
        ///     <para>
        ///         A definition found to end is remembered per resource context (the names inside it
        ///         resolve through that context) together with its height, the number of steps its
        ///         longest chain takes counting itself. A remembered definition met again is accepted
        ///         only when the step it is met at plus its height, less one, is within
        ///         <see cref="MaxColorSpaceNesting"/>; otherwise the chain through it is too deep. A
        ///         chain is therefore refused however its parts were first reached: walking the tail of
        ///         a long chain first cannot make the whole chain pass. A remembered definition cannot
        ///         lead back onto the current path, because its whole walk ended without meeting itself.
        ///     </para>
        /// </remarks>
        private ColorSpaceFinding VisitDefinition(PdfObject stored, PdfArray array, Scope scope, int level, out int height)
        {
            height = 0;
            var key = ObjectKey.Of(stored, array);
            if (_onPath.Contains(key))
            {
                return ColorSpaceFinding.Cycle;
            }

            if (level > MaxColorSpaceNesting)
            {
                return ColorSpaceFinding.TooDeep;
            }

            var memoKey = new ContextualKey(key, scope.Identity);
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
                finding = Visit(referred, scope, level + 1, out var below);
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
        /// <param name="scope">The resource context it was named in.</param>
        /// <param name="enqueue">Receives a form's own resources.</param>
        /// <returns>The finding.</returns>
        /// <remarks>
        ///     An image is walked once per context it is named in, because its color-space names resolve
        ///     there; a form once per context its group color space resolves in (its own resources, or the
        ///     naming context when it has none).
        /// </remarks>
        private ColorSpaceFinding VisitXObject(PdfObject value, Scope scope, Action<ResourceDictionary> enqueue)
        {
            if (Resolve(value) is not PdfStream stream)
            {
                return ColorSpaceFinding.None;
            }

            var dictionary = stream.Dictionary;
            var subtype = (Resolve(Read(() => dictionary.Get("Subtype"))) as PdfName)?.Value;
            if (subtype == "Image")
            {
                if (!_streams.Add(new ContextualKey(ObjectKey.Of(value, stream), scope.Identity)))
                {
                    return ColorSpaceFinding.None;
                }

                var finding = Visit(Read(() => dictionary.Get(ColorSpaceKey)), scope, 1);
                if (finding == ColorSpaceFinding.None && Read(() => dictionary.Get<PdfStream>("SMask", _resolver)) is { } mask)
                {
                    finding = Visit(Read(() => mask.Dictionary.Get(ColorSpaceKey)), scope, 1);
                }

                return finding;
            }

            return subtype == "Form" ? VisitForm(value, stream, scope, enqueue) : ColorSpaceFinding.None;
        }

        /// <summary>
        ///     Checks a form's group color space and hands on its resources, once per resource context the group resolves in.
        /// </summary>
        /// <param name="stored">The form as stored, used for its identity.</param>
        /// <param name="form">The form stream.</param>
        /// <param name="inherited">The context of the content that draws it, used when the form has no resources of its own.</param>
        /// <param name="enqueue">Receives the form's own resources.</param>
        /// <returns>The finding for the group color space.</returns>
        private ColorSpaceFinding VisitForm(PdfObject stored, PdfStream form, Scope inherited, Action<ResourceDictionary> enqueue)
        {
            var own = ResourcesOf(form.Dictionary);
            var scope = own is { } resources ? ScopeOf(resources.Dictionary) : inherited;
            if (!_streams.Add(new ContextualKey(ObjectKey.Of(stored, form), scope.Identity)))
            {
                return ColorSpaceFinding.None;
            }

            if (own is { } nested)
            {
                enqueue(nested);
            }

            return VisitGroup(Read(() => form.Dictionary.Get("Group")), scope);
        }

        /// <summary>
        ///     Checks the patterns of a resource dictionary: a tiling pattern's resources, a shading pattern's shading.
        /// </summary>
        /// <param name="resources">The resource dictionary.</param>
        /// <param name="scope">Its resource context, which a shading pattern's color-space names resolve through.</param>
        /// <param name="enqueue">Receives a tiling pattern's resources.</param>
        /// <returns>The first finding.</returns>
        /// <remarks>
        ///     A tiling pattern is walked once per resource context of its own resources, which are all it
        ///     draws with; each pattern entry counts as a node visited.
        /// </remarks>
        private ColorSpaceFinding VisitPatterns(PdfDictionary resources, Scope scope, Action<ResourceDictionary> enqueue)
        {
            foreach (var value in Entries(resources, "Pattern"))
            {
                if (!TryVisitNode())
                {
                    return ColorSpaceFinding.TooComplex;
                }

                var resolved = Resolve(value);
                if (resolved is PdfStream tiling)
                {
                    var own = ResourcesOf(tiling.Dictionary);
                    var ownScope = own is { } ownResources ? ScopeOf(ownResources.Dictionary) : scope;
                    if (_streams.Add(new ContextualKey(ObjectKey.Of(value, tiling), ownScope.Identity)) && own is { } nested)
                    {
                        enqueue(nested);
                    }
                }
                else if (resolved is PdfDictionary shadingPattern)
                {
                    var finding = VisitShadings([Read(() => shadingPattern.Get("Shading"))], scope);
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
        /// <param name="scope">The resource context color-space names are resolved through.</param>
        /// <returns>The first finding.</returns>
        private ColorSpaceFinding VisitShadings(IEnumerable<PdfObject?> shadings, Scope scope)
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

                var finding = Visit(Read(() => dictionary.Get(ColorSpaceKey)), scope, 1);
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
        /// <param name="scope">Its resource context, which a group without resources of its own resolves through.</param>
        /// <param name="enqueue">Receives each group form's resources.</param>
        /// <returns>The first finding.</returns>
        /// <remarks>Each graphics state counts as a node visited; a group is walked as a form is.</remarks>
        private ColorSpaceFinding VisitSoftMaskGroups(PdfDictionary resources, Scope scope, Action<ResourceDictionary> enqueue)
        {
            foreach (var value in Entries(resources, "ExtGState"))
            {
                if (!TryVisitNode())
                {
                    return ColorSpaceFinding.TooComplex;
                }

                if (Resolve(value) is not PdfDictionary state
                    || Read(() => state.Get<PdfDictionary>("SMask", _resolver)) is not { } softMask
                    || Read(() => softMask.Get("G")) is not { } groupValue
                    || Resolve(groupValue) is not PdfStream group)
                {
                    continue;
                }

                var finding = VisitForm(groupValue, group, scope, enqueue);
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
        /// <returns><see cref="ColorSpaceFinding.TooComplex"/> once the walk has visited too many nodes; otherwise <see cref="ColorSpaceFinding.None"/>.</returns>
        /// <remarks>Each font entry counts as a node visited.</remarks>
        private ColorSpaceFinding VisitType3Fonts(PdfDictionary resources, Action<ResourceDictionary> enqueue)
        {
            foreach (var value in Entries(resources, "Font"))
            {
                if (!TryVisitNode())
                {
                    return ColorSpaceFinding.TooComplex;
                }

                if (Resolve(value) is PdfDictionary font
                    && (Resolve(Read(() => font.Get("Subtype"))) as PdfName)?.Value == "Type3"
                    && ResourcesOf(font) is { } own)
                {
                    enqueue(own);
                }
            }

            return ColorSpaceFinding.None;
        }

        /// <summary>
        ///     Reads the resources a form, tiling pattern, or Type 3 font draws with, with their stable identity.
        /// </summary>
        /// <param name="owner">The dictionary that holds the <c>/Resources</c> entry.</param>
        /// <returns>The resources, or <see langword="null"/> when absent or unreadable.</returns>
        private ResourceDictionary? ResourcesOf(PdfDictionary owner)
        {
            var stored = Read(() => owner.Get(ResourcesKey));
            return stored is not null && Resolve(stored) is PdfDictionary resources
                ? new ResourceDictionary(resources, ObjectKey.Of(stored, resources))
                : null;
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
    ///     The stable identity of one object in the walk: its object identity when stored as a reference, else the instance.
    /// </summary>
    /// <param name="Id">The referenced object's identity, when the value was stored as a reference.</param>
    /// <param name="Instance">The direct object, compared by reference, when the value was stored directly.</param>
    /// <remarks>
    ///     A reference is identified by its object identity, so an object reached again through any
    ///     reference to it is recognized even if the object model returns a new instance; a direct object
    ///     can only be reached through its container, so its instance identifies it. The default value,
    ///     with neither, identifies "no object" (for example the empty resource context).
    /// </remarks>
    private readonly record struct ObjectKey(PdfObjectId? Id, object? Instance)
    {
        /// <summary>
        ///     Creates the identity of a value as stored.
        /// </summary>
        /// <param name="stored">The value as stored.</param>
        /// <param name="direct">The direct object it resolved to.</param>
        /// <returns>The identity.</returns>
        public static ObjectKey Of(PdfObject stored, PdfObject direct) =>
            stored is PdfReference reference ? new ObjectKey(reference.Id, null) : new ObjectKey(null, direct);

        /// <summary>Compares two identities: object identities by value, instances by reference.</summary>
        /// <param name="other">The identity to compare with.</param>
        /// <returns><see langword="true"/> when both name the same object.</returns>
        public bool Equals(ObjectKey other) =>
            Nullable.Equals(Id, other.Id) && ReferenceEquals(Instance, other.Instance);

        /// <summary>Returns a hash code consistent with <see cref="Equals(ObjectKey)"/>.</summary>
        /// <returns>The hash code.</returns>
        public override int GetHashCode() => HashCode.Combine(
            Id,
            Instance is null ? 0 : RuntimeHelpers.GetHashCode(Instance));
    }

    /// <summary>
    ///     The identity of one object within one resource context, for the memo and the set of walked streams.
    /// </summary>
    /// <param name="Object">The object's identity.</param>
    /// <param name="Context">The identity of the resource context it was walked in.</param>
    private readonly record struct ContextualKey(ObjectKey Object, ObjectKey Context);

    /// <summary>
    ///     The identity of one color-space name on a path: the resource context it is looked up in and its text.
    /// </summary>
    /// <param name="Context">The identity of the resource context.</param>
    /// <param name="Name">The name, without its slash, compared by ordinal comparison.</param>
    private readonly record struct NameKey(ObjectKey Context, string Name)
    {
        /// <summary>Compares two identities: contexts by identity, names by ordinal comparison.</summary>
        /// <param name="other">The identity to compare with.</param>
        /// <returns><see langword="true"/> when both are the same name in the same context.</returns>
        public bool Equals(NameKey other) =>
            Context.Equals(other.Context) && string.Equals(Name, other.Name, StringComparison.Ordinal);

        /// <summary>Returns a hash code consistent with <see cref="Equals(NameKey)"/>.</summary>
        /// <returns>The hash code.</returns>
        public override int GetHashCode() => HashCode.Combine(Context, StringComparer.Ordinal.GetHashCode(Name));
    }

    /// <summary>
    ///     A resource context: the <c>/ColorSpace</c> dictionary color-space names resolve through, and its identity.
    /// </summary>
    /// <param name="ColorSpaces">The <c>/ColorSpace</c> dictionary; null for the empty context, where no name resolves.</param>
    /// <param name="Identity">The dictionary's stable identity; the default value for the empty context.</param>
    private readonly record struct Scope(PdfDictionary? ColorSpaces, ObjectKey Identity);

    /// <summary>
    ///     A resource dictionary to walk, with its stable identity.
    /// </summary>
    /// <param name="Dictionary">The resource dictionary.</param>
    /// <param name="Identity">Its object identity when stored as a reference, else its instance.</param>
    private readonly record struct ResourceDictionary(PdfDictionary Dictionary, ObjectKey Identity);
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
    TooDeep,

    /// <summary>The check would visit more than <see cref="PdfColorSpaceGuard.MaxNodesVisited"/> nodes, so it fails closed.</summary>
    TooComplex
}
