using System.Runtime.ExceptionServices;

namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     Observes resource exhaustion that the code under test raises and then contains, so a document target can
///     report it as the crash it is.
/// </summary>
/// <remarks>
///     <para>
///         The engine converts every backend exception into an <c>Unreadable</c> result and the page-rendering
///         pipeline converts a failed page into a note, by design. An <see cref="OutOfMemoryException"/> raised under
///         the .NET heap limit that the fuzz driver sets (<c>DOTNET_GCHeapHardLimit</c>), or an
///         <see cref="InsufficientExecutionStackException"/> raised by a recursion guard close to a stack overflow, is
///         therefore contained too, and libFuzzer would never see it: its memory limit measures the driver, not the
///         .NET child process. The guard closes that gap without changing DocDown: a first-chance handler records the
///         first such exception raised while a scope is active, and the target throws after the engine returns.
///     </para>
///     <para>
///         The scope is an <see cref="AsyncLocal{T}"/>, so it follows the extraction across awaits and thread-pool
///         continuations and never sees an exception of another, concurrent extraction (for example another test
///         of the same process). The exception is recognized by its type, never by its message. The handler is
///         installed once per process, the first time the type is used; it does nothing outside a scope.
///     </para>
/// </remarks>
internal static class ResourceGuard
{
    /// <summary>The scope of the current execution flow, or null outside <see cref="Observe"/>.</summary>
    private static readonly AsyncLocal<Scope?> Current = new();

    /// <summary>
    ///     Installs the first-chance handler once per process.
    /// </summary>
    static ResourceGuard()
    {
        AppDomain.CurrentDomain.FirstChanceException += OnFirstChanceException;
    }

    /// <summary>
    ///     Runs an action and reports the first resource-exhaustion exception raised during it, contained or not.
    /// </summary>
    /// <param name="action">The action to run; must not be null. An exception it throws propagates unchanged.</param>
    /// <returns>
    ///     A description of the first <see cref="OutOfMemoryException"/> or <see cref="InsufficientExecutionStackException"/>
    ///     raised in the action's execution flow, or null when none was.
    /// </returns>
    internal static string? Observe(Action action)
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

        var first = scope.First;
        return first is null ? null : $"{first.GetType().Name}: {first.Message}";
    }

    /// <summary>
    ///     Records the first resource-exhaustion exception raised while a scope is active.
    /// </summary>
    /// <param name="sender">The application domain; unused.</param>
    /// <param name="e">The exception being raised.</param>
    /// <remarks>
    ///     Allocates nothing: it only keeps a reference to the exception, so it cannot fail under the memory pressure
    ///     it records, and it returns at once for every other exception.
    /// </remarks>
    private static void OnFirstChanceException(object? sender, FirstChanceExceptionEventArgs e)
    {
        if (e.Exception is not (OutOfMemoryException or InsufficientExecutionStackException))
        {
            return;
        }

        Current.Value?.Record(e.Exception);
    }

    /// <summary>
    ///     The record of one observed execution.
    /// </summary>
    /// <remarks>Thread-safe: an extraction may raise exceptions on several threads at once.</remarks>
    private sealed class Scope
    {
        /// <summary>The first resource-exhaustion exception, or null.</summary>
        private Exception? _first;

        /// <summary>Gets the first resource-exhaustion exception, or null when none was raised.</summary>
        public Exception? First => Volatile.Read(ref _first);

        /// <summary>
        ///     Records a resource-exhaustion exception unless one is already recorded.
        /// </summary>
        /// <param name="exception">The exception being raised.</param>
        public void Record(Exception exception) => Interlocked.CompareExchange(ref _first, exception, null);
    }
}
