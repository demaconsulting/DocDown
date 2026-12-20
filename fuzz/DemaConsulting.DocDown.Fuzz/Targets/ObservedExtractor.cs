using DemaConsulting.DocDown.Core;

namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     Wraps a backend registered by a document target and records the exception it throws, so the target can judge
///     an exception that the engine contains as an <c>Unreadable</c> result.
/// </summary>
/// <remarks>
///     <para>
///         The engine catches every exception a backend throws (other than cancellation) and records only a prose
///         failure, by design; the harness cannot tell a malformed document from a defect in that prose without
///         reading message text. This decorator sits between the engine and the backend, records the exception that
///         escapes <see cref="IDocumentExtractor.ExtractAsync"/> together with whether cancellation was requested, and
///         rethrows it unchanged, so the engine behaves exactly as without it. It only uses the public
///         <see cref="IDocumentExtractor"/> contract: DocDown is not changed.
///     </para>
///     <para>
///         The record lives in an <see cref="AsyncLocal{T}"/> scope opened by <see cref="Observe"/>, so it follows the
///         extraction across awaits and never sees the exception of another, concurrent extraction. Outside a scope
///         the decorator records nothing. Every member other than <see cref="ExtractAsync"/> forwards to the wrapped
///         backend, so the selection of the backend is unchanged. Thread-safe.
///     </para>
/// </remarks>
internal sealed class ObservedExtractor : IDocumentExtractor
{
    /// <summary>The scope of the current execution flow, or null outside <see cref="Observe"/>.</summary>
    private static readonly AsyncLocal<Scope?> Current = new();

    /// <summary>The wrapped backend.</summary>
    private readonly IDocumentExtractor _inner;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ObservedExtractor"/> class.
    /// </summary>
    /// <param name="inner">The backend to wrap; must not be null.</param>
    public ObservedExtractor(IDocumentExtractor inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    /// <inheritdoc />
    public string Id => _inner.Id;

    /// <inheritdoc />
    public string DisplayName => _inner.DisplayName;

    /// <inheritdoc />
    public IReadOnlyCollection<Core.DocumentFormat> SupportedFormats => _inner.SupportedFormats;

    /// <inheritdoc />
    public int Priority => _inner.Priority;

    /// <inheritdoc />
    public bool PageRenderingApplicable => _inner.PageRenderingApplicable;

    /// <inheritdoc />
    public ExtractorAvailability ProbeAvailability() => _inner.ProbeAvailability();

    /// <inheritdoc />
    public async ValueTask<ExtractionOutcome> ExtractAsync(DocumentSource source, IExtractionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            return await _inner.ExtractAsync(source, context).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // Record what the engine is about to contain, then let it continue to the engine unchanged
            Current.Value?.Record(new Fault(exception, context.CancellationToken.IsCancellationRequested));
            throw;
        }
    }

    /// <summary>
    ///     Runs an action and reports the first exception that a wrapped backend threw during it.
    /// </summary>
    /// <param name="action">The action to run; must not be null. An exception it throws propagates unchanged.</param>
    /// <returns>The first exception that escaped a wrapped backend in the action's execution flow, or null when none did.</returns>
    internal static Fault? Observe(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var previous = Current.Value;
        var scope = new Scope();
        Current.Value = scope;
        try
        {
            action();
        }
        finally
        {
            Current.Value = previous;
        }

        return scope.First;
    }

    /// <summary>
    ///     An exception that a wrapped backend threw.
    /// </summary>
    /// <param name="Exception">The exception, as the engine received it.</param>
    /// <param name="CancellationRequested">Whether cancellation was requested for the extraction when it was thrown.</param>
    internal sealed record Fault(Exception Exception, bool CancellationRequested);

    /// <summary>
    ///     The record of one observed execution.
    /// </summary>
    /// <remarks>Thread-safe: only the first fault is kept.</remarks>
    private sealed class Scope
    {
        /// <summary>The first fault, or null.</summary>
        private Fault? _first;

        /// <summary>Gets the first fault, or null when no wrapped backend threw.</summary>
        public Fault? First => Volatile.Read(ref _first);

        /// <summary>
        ///     Records a fault unless one is already recorded.
        /// </summary>
        /// <param name="fault">The fault.</param>
        public void Record(Fault fault) => Interlocked.CompareExchange(ref _first, fault, null);
    }
}
