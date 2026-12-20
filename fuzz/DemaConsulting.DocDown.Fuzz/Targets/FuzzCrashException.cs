namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     Reports that a fuzz input exposed a defect in DocDown even though no exception escaped the code under test.
/// </summary>
/// <remarks>
///     DocDown contains most failures by design: the engine turns a backend exception into an <c>Unreadable</c>
///     result, and the page-rendering pipeline turns a failed page into a note. That containment is right for a user
///     and leaves the fuzzer blind to a broken contract, so the targets check the contract themselves (the outcome,
///     the explanation, the files written and where, the restored stream position, the reported dimensions, and the
///     type of a contained backend exception) and turn every violation into this exception, which libFuzzer records
///     as a crash.
/// </remarks>
public sealed class FuzzCrashException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="FuzzCrashException"/> class.
    /// </summary>
    /// <param name="message">The description of the defect, including the offending detail.</param>
    public FuzzCrashException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="FuzzCrashException"/> class for a defect that an exception exposed.
    /// </summary>
    /// <param name="message">The description of the defect, including the offending detail.</param>
    /// <param name="innerException">The exception that exposed the defect, kept for its type and stack trace.</param>
    public FuzzCrashException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
