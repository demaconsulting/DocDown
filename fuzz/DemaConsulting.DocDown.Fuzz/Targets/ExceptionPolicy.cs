using System.Diagnostics;
using System.IO.Compression;
using System.IO.Packaging;
using System.Reflection;
using System.Xml;
using DemaConsulting.DocDown.Excel.OpenXml;
using DemaConsulting.DocDown.PowerPoint.OpenXml;
using DemaConsulting.DocDown.Visio.OpenXml;
using DemaConsulting.DocDown.Word.OpenXml;
using DemaConsulting.PdfKit;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;

namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     Decides whether an exception that a backend threw, and the engine contained as an <c>Unreadable</c> result, is a
///     documented response to a malformed document or a defect that the fuzzer must report as a crash.
/// </summary>
/// <remarks>
///     <para>
///         The policy is an allow-list. The exception the engine contained must be on the list, and so must every
///         exception in its chain of inner exceptions, except for a cause that the list accepts under a named parent
///         (<see cref="AllowedCauses"/>). A separate, narrow list holds known defects of third-party libraries
///         (<see cref="KnownUpstreamDefects"/>), accepted until they are fixed upstream. <see cref="AggregateException"/> and <see cref="TargetInvocationException"/>
///         only carry other exceptions, so they are not judged themselves; their inner exceptions are. Everything else,
///         in particular the exception types of programming defects (<see cref="NullReferenceException"/>,
///         <see cref="IndexOutOfRangeException"/>, <see cref="InvalidCastException"/>, <see cref="KeyNotFoundException"/>,
///         an <see cref="ArgumentException"/> that DocDown provoked, and so on), is a crash. A malformed-input
///         exception that wraps a defect is a crash too, so a library cannot hide a defect behind a format exception.
///     </para>
///     <para>
///         The decision uses the exception type and, for the entries qualified by the code that raised the exception,
///         the thrower: the method of the first frame of the exception's own stack trace outside the .NET runtime
///         library (<c>System.Private.CoreLib</c>), whose throw helpers, collections, and encodings raise exceptions on
///         behalf of their caller. An entry decides by the type that declares that method: a named type, a base type,
///         or an assembly. The message is never read. An entry qualified by the thrower stops matching when the library moves the throw,
///         which makes the input a crash again for review rather than silently widening the list.
///     </para>
///     <para>
///         <see cref="OperationCanceledException"/> is a documented outcome only when cancellation was requested. The
///         harness never requests it, so for the fuzz targets it is always a crash.
///     </para>
///     <para>
///         Every entry is reviewed: an entry hides every matching exception from the fuzzer. The design of the harness
///         (<c>docs/design/ots/tools/sharpfuzz.md</c>) records the list and the reason for each entry. Stateless and
///         thread-safe.
///     </para>
/// </remarks>
internal static class ExceptionPolicy
{
    /// <summary>The .NET runtime library, whose frames are skipped when the thrower of an exception is read.</summary>
    private static readonly Assembly RuntimeLibrary = typeof(object).Assembly;

    /// <summary>
    ///     The malformed-input exception types accepted from any thrower; a type derived from one of them is accepted too.
    /// </summary>
    /// <remarks>
    ///     <list type="bullet">
    ///         <item><see cref="XmlException"/>: a part that is not well-formed XML.</item>
    ///         <item><see cref="InvalidDataException"/>: damaged compressed or archive data, and DocDown's own report of
    ///         a PDF that cannot be read (encrypted, unsupported, or without a recoverable page).</item>
    ///         <item><see cref="FileFormatException"/>: <c>System.IO.Packaging</c>'s report of a damaged package.</item>
    ///         <item><see cref="OpenXmlPackageException"/>, <see cref="InvalidMCContentException"/>, and
    ///         <see cref="NamespaceNotUnderstandException"/>: the Open XML SDK's reports of a package or a markup
    ///         compatibility declaration it cannot accept.</item>
    ///         <item><see cref="PdfException"/>: PdfKit's family of malformed, encrypted, unsupported, and licensing
    ///         reports (<see cref="PdfFormatException"/>, <see cref="PdfPasswordException"/>,
    ///         <see cref="PdfUnsupportedFeatureException"/>, <see cref="PdfFontLicenseException"/>).</item>
    ///         <item>The Office backends' own reports of a document they cannot read
    ///         (<see cref="WordExtractionException"/>, <see cref="ExcelExtractionException"/>,
    ///         <see cref="PowerPointExtractionException"/>, <see cref="VisioExtractionException"/>).</item>
    ///     </list>
    /// </remarks>
    private static readonly Type[] AllowedFromAnyThrower =
    [
        typeof(XmlException),
        typeof(InvalidDataException),
        typeof(FileFormatException),
        typeof(OpenXmlPackageException),
        typeof(InvalidMCContentException),
        typeof(NamespaceNotUnderstandException),
        typeof(PdfException),
        typeof(WordExtractionException),
        typeof(ExcelExtractionException),
        typeof(PowerPointExtractionException),
        typeof(VisioExtractionException)
    ];

    /// <summary>
    ///     The exception types accepted only from a named thrower; the exact type is required, not a derived one.
    /// </summary>
    /// <remarks>
    ///     <list type="bullet">
    ///         <item><see cref="InvalidOperationException"/> thrown by the Open XML SDK's <see cref="OpenXmlPart"/>: the
    ///         SDK's report that a relationship of a part targets a part that the package does not contain, raised when
    ///         the relationships of the part are first loaded.</item>
    ///         <item><see cref="ArgumentException"/> thrown by <c>System.IO.Packaging</c>'s <c>ContentType</c> and
    ///         <see cref="PackUriHelper"/>: their report of a content type or a part name, read from the package, that
    ///         breaks the Open Packaging Conventions grammar.</item>
    ///         <item><see cref="NotSupportedException"/> thrown by <c>System.IO.Compression</c>: its report of a zip
    ///         entry encrypted with a method it does not support.</item>
    ///         <item><see cref="FormatException"/> and <see cref="OverflowException"/> thrown by an Open XML SDK simple
    ///         value type (<see cref="OpenXmlSimpleType"/>, for example <c>EnumValue&lt;T&gt;</c> or
    ///         <see cref="Int32Value"/>), and <see cref="FormatException"/> thrown by <see cref="XmlConvert"/>, which
    ///         some of those types parse with: the SDK's report, when a typed attribute is read, that its text is not a
    ///         valid value of its schema type. Such a document is schema-invalid, and reporting it as unreadable is the
    ///         documented outcome.</item>
    ///     </list>
    /// </remarks>
    private static readonly Thrower[] AllowedFromThrower =
    [
        new(typeof(InvalidOperationException), declaring => declaring == typeof(OpenXmlPart)),
        new(typeof(ArgumentException), declaring => IsNamed(declaring, typeof(Package).Assembly, "System.IO.Packaging.ContentType")),
        new(typeof(ArgumentException), declaring => declaring == typeof(PackUriHelper)),
        new(typeof(NotSupportedException), declaring => declaring.Assembly == typeof(ZipArchive).Assembly),
        new(typeof(FormatException), declaring => typeof(OpenXmlSimpleType).IsAssignableFrom(declaring)),
        new(typeof(OverflowException), declaring => typeof(OpenXmlSimpleType).IsAssignableFrom(declaring)),
        new(typeof(FormatException), declaring => declaring == typeof(XmlConvert))
    ];

    /// <summary>
    ///     The inner exceptions accepted as the cause of a named allowed parent, although not allowed on their own.
    /// </summary>
    /// <remarks>
    ///     <list type="bullet">
    ///         <item>An <see cref="ArgumentException"/> or a <see cref="NotSupportedException"/> thrown by the XML reader
    ///         under an <see cref="XmlException"/>: the reader's report of an encoding, named in an XML declaration, that
    ///         .NET does not know or does not support (UTF-7), which wraps the exception of the encoding lookup.</item>
    ///     </list>
    /// </remarks>
    private static readonly (Type Parent, Thrower Cause)[] AllowedCauses =
    [
        (typeof(XmlException), new(typeof(ArgumentException), declaring => declaring.Assembly == typeof(XmlReader).Assembly)),
        (typeof(XmlException), new(typeof(NotSupportedException), declaring => declaring.Assembly == typeof(XmlReader).Assembly))
    ];

    /// <summary>
    ///     Defects of third-party libraries that a fuzz input reaches, accepted until they are fixed upstream so the
    ///     fuzzer can explore past them; each entry is as narrow as its thrower allows and is written up for reporting.
    /// </summary>
    /// <remarks>
    ///     <list type="bullet">
    ///         <item><see cref="ArgumentOutOfRangeException"/> thrown by <c>System.IO.Packaging</c>'s internal
    ///         <c>PackageXmlStringTable</c>: the core-properties parser looks up an element it does not know in its
    ///         name table without a range check, instead of reporting the damaged part with a
    ///         <see cref="XmlException"/>. The engine contains it as an <c>Unreadable</c> result. Kept by
    ///         <c>regression-core-properties-id-range.seed</c> in the Word corpus.</item>
    ///         <item><see cref="ArgumentException"/> thrown by <c>System.IO.Packaging</c>'s internal
    ///         <c>ZipPackage.ContentTypeHelper</c>: a <c>[Content_Types].xml</c> that names the same part in two
    ///         <c>Override</c> elements reaches an unchecked dictionary insertion, instead of a
    ///         <see cref="FileFormatException"/>. The engine contains it as an <c>Unreadable</c> result. Kept by
    ///         <c>regression-duplicate-content-type-override.seed</c> in the Visio corpus.</item>
    ///     </list>
    /// </remarks>
    private static readonly Thrower[] KnownUpstreamDefects =
    [
        new(typeof(ArgumentOutOfRangeException), declaring => IsNamed(declaring, typeof(Package).Assembly, "System.IO.Packaging.PackageXmlStringTable")),
        new(typeof(ArgumentException), declaring => IsNamed(declaring, typeof(Package).Assembly, "System.IO.Packaging.ZipPackage+ContentTypeHelper"))
    ];

    /// <summary>
    ///     Determines whether an exception that a backend threw is a documented response to a malformed document.
    /// </summary>
    /// <param name="exception">The exception; must not be null.</param>
    /// <param name="cancellationRequested">Whether cancellation was requested for the extraction that threw it.</param>
    /// <returns>
    ///     True when the exception and its whole chain are accepted by the policy; false when any part is not, which
    ///     makes the input a crash.
    /// </returns>
    internal static bool IsDocumentedOutcome(Exception exception, bool cancellationRequested)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return IsAccepted(exception, null, cancellationRequested);
    }

    /// <summary>
    ///     Describes the thrower of an exception, for a report.
    /// </summary>
    /// <param name="exception">The exception; must not be null.</param>
    /// <returns>The declaring type and name of the thrower, or <c>unknown</c> when the exception has no such frame.</returns>
    internal static string DescribeThrower(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var thrower = ThrowerOf(exception);
        return thrower is null ? "unknown" : $"{thrower.DeclaringType?.FullName}.{thrower.Name}";
    }

    /// <summary>
    ///     Gets the thrower of an exception: the method of the first frame of its own stack trace outside the .NET
    ///     runtime library.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <returns>The method, or null when the exception was never thrown or every frame is in the runtime library.</returns>
    private static MethodBase? ThrowerOf(Exception exception) =>
        new StackTrace(exception, fNeedFileInfo: false).GetFrames()
            .Select(frame => frame.GetMethod())
            .FirstOrDefault(method => method?.DeclaringType is { } declaring && declaring.Assembly != RuntimeLibrary);

    /// <summary>
    ///     Determines whether an exception, and recursively its inner exceptions, is accepted.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <param name="parent">The exception that holds it as its inner exception, or null for the contained exception.</param>
    /// <param name="cancellationRequested">Whether cancellation was requested.</param>
    /// <returns>True when the exception and its inner exceptions are accepted.</returns>
    private static bool IsAccepted(Exception exception, Exception? parent, bool cancellationRequested)
    {
        switch (exception)
        {
            // Wrappers only carry other exceptions: judge what they carry as if it had been thrown directly
            case AggregateException aggregate:
                return aggregate.InnerExceptions.All(inner => IsAccepted(inner, null, cancellationRequested));

            case TargetInvocationException { InnerException: { } inner }:
                return IsAccepted(inner, null, cancellationRequested);

            case OperationCanceledException when !cancellationRequested:
                return false;

            case OperationCanceledException:
                break;

            default:
                if (!IsAllowed(exception) && !IsAllowedCause(exception, parent))
                {
                    return false;
                }

                break;
        }

        return exception.InnerException is not { } next || IsAccepted(next, exception, cancellationRequested);
    }

    /// <summary>
    ///     Determines whether a single exception, without its inner exceptions, is on the allow-list or is a known
    ///     upstream defect.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <returns>True when it is accepted on its own.</returns>
    private static bool IsAllowed(Exception exception) =>
        Array.Exists(AllowedFromAnyThrower, allowed => allowed.IsInstanceOfType(exception))
        || Array.Exists(AllowedFromThrower, entry => entry.Matches(exception))
        || Array.Exists(KnownUpstreamDefects, entry => entry.Matches(exception));

    /// <summary>
    ///     Determines whether an inner exception is accepted as the cause of its parent.
    /// </summary>
    /// <param name="exception">The inner exception.</param>
    /// <param name="parent">Its parent, or null for the contained exception.</param>
    /// <returns>True when the list accepts it under that parent.</returns>
    private static bool IsAllowedCause(Exception exception, Exception? parent) =>
        parent is not null
        && Array.Exists(AllowedCauses, entry => entry.Parent.IsInstanceOfType(parent) && entry.Cause.Matches(exception));

    /// <summary>
    ///     Determines whether a type is the internal type of an assembly with a given full name.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <param name="assembly">The assembly that must declare it.</param>
    /// <param name="fullName">The full name it must have; used for internal types, which cannot be named with <c>typeof</c>.</param>
    /// <returns>True when both match.</returns>
    private static bool IsNamed(Type type, Assembly assembly, string fullName) =>
        type.Assembly == assembly && string.Equals(type.FullName, fullName, StringComparison.Ordinal);

    /// <summary>
    ///     An exception type qualified by the code that throws it.
    /// </summary>
    /// <param name="Exception">The exact exception type.</param>
    /// <param name="Declares">Decides whether the type that declares the thrower is the expected code.</param>
    private sealed record Thrower(Type Exception, Func<Type, bool> Declares)
    {
        /// <summary>
        ///     Determines whether an exception has exactly this type and was thrown by this code.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <returns>True when the type matches and the thrower is declared by the expected type.</returns>
        public bool Matches(Exception exception) =>
            exception.GetType() == Exception
            && ThrowerOf(exception)?.DeclaringType is { } declaring
            && Declares(declaring);
    }
}
