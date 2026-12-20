namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     The signature of a fuzz target: one function that feeds one input to one real DocDown code path.
/// </summary>
/// <remarks>
///     A target returns normally when the input was handled, including when DocDown reported the input through one
///     of its documented outcomes (an <c>Unreadable</c> extraction with an explanation, a rejected command line, an
///     unknown format). It throws when the input exposed a defect: any exception that DocDown does not document for
///     the input, and any <see cref="FuzzCrashException"/>. A target is stateless between calls (it may cache an
///     immutable engine or configuration) so that an input reproduces the same result in the replay mode, in the
///     libFuzzer mode, and in the replay tests.
/// </remarks>
/// <param name="data">The raw bytes of the input. Valid only for the duration of the call.</param>
internal delegate void FuzzTargetAction(ReadOnlySpan<byte> data);
