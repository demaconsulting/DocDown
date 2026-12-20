using System.Text;

namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     Helpers shared by the fuzz targets.
/// </summary>
/// <remarks>Stateless and thread-safe.</remarks>
internal static class TargetSupport
{
    /// <summary>
    ///     Decodes fuzz bytes as UTF-8 text, replacing invalid sequences, so every input is some text.
    /// </summary>
    /// <param name="data">The bytes to decode.</param>
    /// <returns>The decoded text.</returns>
    internal static string Decode(ReadOnlySpan<byte> data) => Encoding.UTF8.GetString(data);

    /// <summary>
    ///     Determines whether an exception is resource exhaustion, which must end a replay instead of being
    ///     reported per input.
    /// </summary>
    /// <param name="exception">The exception to classify; must not be null.</param>
    /// <returns>True for <see cref="OutOfMemoryException"/> and <see cref="InsufficientExecutionStackException"/>.</returns>
    /// <remarks>
    ///     Continuing to replay under memory or stack pressure would make every later input fail for a reason that
    ///     is not its own, so such an exception propagates and stops the process, which is the crash it is.
    /// </remarks>
    internal static bool IsResourceFatal(Exception exception) =>
        exception is OutOfMemoryException or InsufficientExecutionStackException;
}
