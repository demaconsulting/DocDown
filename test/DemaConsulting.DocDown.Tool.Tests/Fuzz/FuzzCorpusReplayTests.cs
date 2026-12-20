using System.Globalization;
using System.IO.Compression;
using System.Text;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Fuzz.Targets;
using DemaConsulting.DocDown.Pdf;

namespace DemaConsulting.DocDown.Tool.Tests.Fuzz;

/// <summary>
///     Replays the committed seed corpora of the fuzz harness through its targets on every test run.
/// </summary>
/// <remarks>
///     <para>
///         The fuzz harness (<c>fuzz/DemaConsulting.DocDown.Fuzz</c>) drives eight targets, each a real DocDown code
///         path, with inputs that SharpFuzz instruments and libFuzzer mutates. This class compiles the same target
///         source files into the test assembly and runs every committed input once, so a defect that the fuzzer once
///         found (kept as a <c>regression-*.seed</c> file) cannot return unnoticed, and the targets themselves cannot
///         silently rot. Nothing here depends on SharpFuzz, libFuzzer, the network, or the clock.
///     </para>
///     <para>
///         The seeds are read from <c>fuzz/corpus</c> under the repository root, located by walking up from the test
///         output to <c>DocDown.slnx</c>, so <c>build.ps1</c> maps <c>fuzz/corpus/</c> to this test project in its
///         <c>$RuntimeReads</c>. These tests are also the evidence of the SharpFuzz and libFuzzer requirements: a seed
///         is exactly the kind of file that libFuzzer saves for a crashing, hanging, or memory-hungry input, and
///         replaying it exercises the code that the instrumentation makes visible to the fuzzer. An empty or missing
///         corpus fails, so a target without inputs is never a silent pass.
///     </para>
/// </remarks>
public class FuzzCorpusReplayTests
{
    /// <summary>
    ///     How long one seed may take in a target before the replay reports a hang. A seed is a few kilobytes and a
    ///     target handles it in well under a second, so the deadline is generous (the fuzzer itself calls a hang after
    ///     30 seconds) and only a real hang, never a slow machine, reaches it.
    /// </summary>
    private static readonly TimeSpan SeedDeadline = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     Verifies that every input of the command-line corpus is handled by the command-line target.
    /// </summary>
    [Fact]
    public void FuzzCorpus_Replay_Cli_EveryInputIsHandled() => ReplayCorpus("cli");

    /// <summary>
    ///     Verifies that every input of the Word corpus is handled by the Word target.
    /// </summary>
    [Fact]
    public void FuzzCorpus_Replay_Docx_EveryInputIsHandled() => ReplayCorpus("docx");

    /// <summary>
    ///     Verifies that every input of the raster header corpus is handled by the image dimensions target.
    /// </summary>
    [Fact]
    public void FuzzCorpus_Replay_ImageDimensions_EveryInputIsHandled() => ReplayCorpus("image-dimensions");

    /// <summary>
    ///     Verifies that every input of the PDF corpus is handled by the PDF target.
    /// </summary>
    [Fact]
    public void FuzzCorpus_Replay_Pdf_EveryInputIsHandled() => ReplayCorpus("pdf");

    /// <summary>
    ///     Verifies that every input of the PowerPoint corpus is handled by the PowerPoint target.
    /// </summary>
    [Fact]
    public void FuzzCorpus_Replay_Pptx_EveryInputIsHandled() => ReplayCorpus("pptx");

    /// <summary>
    ///     Verifies that every input of the format detection corpus is handled by the sniff target.
    /// </summary>
    [Fact]
    public void FuzzCorpus_Replay_Sniff_EveryInputIsHandled() => ReplayCorpus("sniff");

    /// <summary>
    ///     Verifies that every input of the Visio corpus is handled by the Visio target.
    /// </summary>
    [Fact]
    public void FuzzCorpus_Replay_Vsdx_EveryInputIsHandled() => ReplayCorpus("vsdx");

    /// <summary>
    ///     Verifies that every input of the Excel corpus is handled by the Excel target.
    /// </summary>
    [Fact]
    public void FuzzCorpus_Replay_Xlsx_EveryInputIsHandled() => ReplayCorpus("xlsx");

    /// <summary>
    ///     Verifies that every target has at least one seed, so that no target is replayed over nothing.
    /// </summary>
    [Fact]
    public void FuzzCorpus_Seeds_EveryTarget_HasAtLeastOneSeed()
    {
        // Arrange: the targets without a seed
        var withoutSeed = FuzzTargets.Names.Where(name => Seeds(name).Count == 0).ToList();

        // Assert: every target has a seed
        Assert.True(withoutSeed.Count == 0, $"Targets without a seed: {string.Join(", ", withoutSeed)}");
    }

    /// <summary>
    ///     Verifies that every file of the corpus folders is a seed (<c>*.seed</c>), so a regression input committed
    ///     under another name (for example the <c>crash-*</c> name libFuzzer gives it) cannot be skipped by the replay.
    /// </summary>
    [Fact]
    public void FuzzCorpus_Seeds_EveryCorpusFile_HasSeedExtension()
    {
        // Arrange: the corpus folder of the repository
        var corpusRoot = CorpusRoot();
        Assert.True(Directory.Exists(corpusRoot), $"The corpus folder '{corpusRoot}' does not exist");

        // Act: find every file whose extension is not exactly .seed
        var misnamed = Directory.EnumerateFiles(corpusRoot, "*", SearchOption.AllDirectories)
            .Where(file => !string.Equals(Path.GetExtension(file), ".seed", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(corpusRoot, file))
            .Order(StringComparer.Ordinal)
            .ToList();

        // Assert: there is none
        Assert.True(misnamed.Count == 0, $"Corpus files that are not *.seed and would not be replayed: {string.Join(", ", misnamed)}");
    }

    /// <summary>
    ///     Verifies that every corpus folder belongs to a registered target and every target has a corpus folder, so
    ///     a renamed target cannot silently leave its seeds out of the replay.
    /// </summary>
    [Fact]
    public void FuzzCorpus_Registry_EveryTarget_IsRegistered()
    {
        // Arrange: the corpus folders of the repository
        var corpusRoot = CorpusRoot();
        var folders = Directory.Exists(corpusRoot)
            ? Directory.GetDirectories(corpusRoot).Select(folder => Path.GetFileName(folder)).Order(StringComparer.Ordinal).ToList()
            : [];

        // Assert: the registry and the corpus folders name the same targets, and the registry is not empty
        Assert.NotEmpty(FuzzTargets.Names);
        Assert.Equal(FuzzTargets.Names, folders);
    }

    /// <summary>
    ///     Verifies that the replay deadline reports a target that never returns as a failure that names the seed,
    ///     and that a target that returns in time, or throws, is reported as before.
    /// </summary>
    [Fact]
    public void FuzzCorpus_Deadline_HangingTarget_IsReportedAsFailure()
    {
        // Arrange: a seed file, a target that blocks until released, a quick target, and a throwing target
        using var release = new ManualResetEventSlim(false);
        var seed = Seeds("cli")[0];
        FuzzTargetAction hanging = _ => release.Wait();
        FuzzTargetAction quick = _ => { };
        FuzzTargetAction throwing = _ => throw new InvalidOperationException("boom");

        try
        {
            // Act: replay the seed through each target
            var hangResult = Replay(hanging, seed, TimeSpan.FromMilliseconds(200));
            var quickResult = Replay(quick, seed, SeedDeadline);
            var throwResult = Replay(throwing, seed, SeedDeadline);

            // Assert: the hang names the seed and the deadline; the other two behave as without a deadline
            Assert.NotNull(hangResult);
            Assert.StartsWith(Path.GetFileName(seed), hangResult, StringComparison.Ordinal);
            Assert.Contains("did not finish within 0.2 seconds (a hang)", hangResult, StringComparison.Ordinal);
            Assert.Null(quickResult);
            Assert.Equal($"{Path.GetFileName(seed)}: InvalidOperationException: boom", throwResult);
        }
        finally
        {
            // Let the blocked thread finish; it is a background thread, so it could not hold the process either way
            release.Set();
        }
    }

    /// <summary>
    ///     Verifies that the containment check of the document targets reports a file written outside the scratch
    ///     folder of a real extraction as a crash.
    /// </summary>
    [Fact]
    public async Task FuzzCorpus_Sandbox_FileOutsideScratch_IsReportedAsCrash()
    {
        // Arrange: a real extraction of a PDF seed into a sandbox, then a stray file beside the scratch folder
        var engine = new DocDownBuilder().AddPdf().Build();
        var ct = TestContext.Current.CancellationToken;
        using var sandbox = FuzzSandbox.Create("pdf", await File.ReadAllBytesAsync(Seeds("pdf")[0], ct));
        var result = await engine.ExtractAsync(sandbox.InputPath, sandbox.ScratchPath, null, ct);
        sandbox.AssertContained(result);
        await File.WriteAllTextAsync(Path.Join(sandbox.Box, "escaped.txt"), "outside", ct);

        // Act: check the containment again
        var crash = Assert.Throws<FuzzCrashException>(() => sandbox.AssertContained(result));

        // Assert: the stray file is named
        Assert.Contains("escaped.txt", crash.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Verifies that the containment check of the document targets covers the whole per-process folder, so a file
    ///     written three levels above the scratch folder is reported as a crash too.
    /// </summary>
    [Fact]
    public async Task FuzzCorpus_Sandbox_FileInProcessFolder_IsReportedAsCrash()
    {
        // Arrange: a real extraction of a PDF seed into a sandbox, then a stray file in the per-process folder
        var engine = new DocDownBuilder().AddPdf().Build();
        var ct = TestContext.Current.CancellationToken;
        using var sandbox = FuzzSandbox.Create("pdf", await File.ReadAllBytesAsync(Seeds("pdf")[0], ct));
        var result = await engine.ExtractAsync(sandbox.InputPath, sandbox.ScratchPath, null, ct);
        sandbox.AssertContained(result);
        var stray = Path.Join(Path.GetDirectoryName(sandbox.Root)!, $"escaped-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(stray, "outside", ct);

        try
        {
            // Act: check the containment again
            var crash = Assert.Throws<FuzzCrashException>(() => sandbox.AssertContained(result));

            // Assert: the stray file is named
            Assert.Contains(Path.GetFileName(stray), crash.Message, StringComparison.Ordinal);
        }
        finally
        {
            // Remove the stray file so no other execution of this process reports it
            File.Delete(stray);
        }
    }

    /// <summary>
    ///     Verifies that the resource guard reports an out-of-memory exception that the code under test caught, and
    ///     reports nothing for an ordinary contained exception.
    /// </summary>
    [Fact]
    public void FuzzCorpus_ResourceGuard_ContainedOutOfMemory_IsReportedAsCrash()
    {
        // Arrange: an action that contains a real allocation failure, and one that contains an ordinary failure
        static void ContainedOutOfMemory()
        {
            try
            {
                // An array longer than the largest array .NET allows fails at once with OutOfMemoryException
                _ = new byte[int.MaxValue];
            }
            catch (OutOfMemoryException)
            {
                // Contained, as the engine contains a backend exception
            }
        }

        static void ContainedOrdinaryFailure()
        {
            try
            {
                throw new InvalidDataException("damaged");
            }
            catch (InvalidDataException)
            {
                // Contained, as the engine contains a backend exception
            }
        }

        // Act: observe both actions
        var exhaustion = ResourceGuard.Observe(ContainedOutOfMemory);
        var ordinary = ResourceGuard.Observe(ContainedOrdinaryFailure);

        // Assert: only the allocation failure is reported
        Assert.NotNull(exhaustion);
        Assert.StartsWith(nameof(OutOfMemoryException), exhaustion, StringComparison.Ordinal);
        Assert.Null(ordinary);
    }

    /// <summary>
    ///     Verifies that the resource guard reports a stack-exhaustion exception that the code under test caught,
    ///     without exhausting the stack of the test process.
    /// </summary>
    [Fact]
    public void FuzzCorpus_ResourceGuard_ContainedStackExhaustion_IsReportedAsCrash()
    {
        // Arrange: an action that contains the exception a recursion guard raises close to a stack overflow, thrown
        // directly so the test never comes near a real overflow (which would end the process)
        static void ContainedStackExhaustion()
        {
            try
            {
                throw new InsufficientExecutionStackException("deep");
            }
            catch (InsufficientExecutionStackException)
            {
                // Contained, as the engine contains a backend exception
            }
        }

        // Act: observe the action
        var exhaustion = ResourceGuard.Observe(ContainedStackExhaustion);

        // Assert: the stack exhaustion is reported by its type, and it is fatal to a replay
        Assert.NotNull(exhaustion);
        Assert.StartsWith(nameof(InsufficientExecutionStackException), exhaustion, StringComparison.Ordinal);
        Assert.True(TargetSupport.IsResourceFatal(new InsufficientExecutionStackException()));
    }

    /// <summary>
    ///     Verifies that a document target reports a defect-class exception that a backend threw, and the engine
    ///     contained as an unreadable result, as a crash, and accepts a malformed-input exception as a documented
    ///     outcome.
    /// </summary>
    [Fact]
    public void FuzzCorpus_ExceptionPolicy_ContainedDefectException_IsReportedAsCrash()
    {
        // Arrange: two text targets on the real engine, whose backend throws a defect and a malformed-input exception
        var defect = new DocumentTarget("txt", false, false, () => new ThrowingExtractor(() => new NullReferenceException("bug")));
        var malformed = new DocumentTarget("txt", false, false, () => new ThrowingExtractor(() => new InvalidDataException("damaged")));
        var input = Encoding.UTF8.GetBytes("plain text");

        // Act: run both targets
        var crash = Assert.Throws<FuzzCrashException>(() => defect.Run(input));
        var accepted = Record.Exception(() => malformed.Run(input));

        // Assert: the defect is a crash that carries the backend's exception; the malformed input is not
        Assert.IsType<NullReferenceException>(crash.InnerException);
        Assert.Contains(typeof(NullReferenceException).FullName!, crash.Message, StringComparison.Ordinal);
        Assert.Null(accepted);
    }

    /// <summary>
    ///     Verifies that the exception policy judges the whole chain of inner exceptions by type and thrower, not only
    ///     the outer exception, and accepts a cancellation only when it was requested.
    /// </summary>
    [Fact]
    public void FuzzCorpus_ExceptionPolicy_InnerExceptionsAndThrower_AreJudged()
    {
        // Arrange: exceptions raised by real code, so each carries the stack trace the policy reads
        using var package = System.IO.Packaging.Package.Open(new MemoryStream(), FileMode.Create, FileAccess.ReadWrite);
        var packagingGrammar = Capture(() => package.GetPart(new Uri("no-leading-slash.xml", UriKind.Relative)));
        var packageMissingPart = Capture(() => package.GetPart(new Uri("/missing.xml", UriKind.Relative)));
        var ownArgument = Capture(() => throw new ArgumentException("raised by the code under test"));

        // Act: judge allowed and defect chains
        var allowedChain = ExceptionPolicy.IsDocumentedOutcome(
            new InvalidDataException("damaged", new System.Xml.XmlException("bad")), false);
        var wrappedDefect = ExceptionPolicy.IsDocumentedOutcome(
            new DemaConsulting.DocDown.Word.OpenXml.WordExtractionException("unreadable", new NullReferenceException()), false);
        var aggregateDefect = ExceptionPolicy.IsDocumentedOutcome(
            new AggregateException(new InvalidDataException("damaged"), new IndexOutOfRangeException()), false);
        var listedThrower = ExceptionPolicy.IsDocumentedOutcome(packagingGrammar, false);
        var unlistedThrower = ExceptionPolicy.IsDocumentedOutcome(packageMissingPart, false);
        var ownThrower = ExceptionPolicy.IsDocumentedOutcome(ownArgument, false);
        var unrequestedCancel = ExceptionPolicy.IsDocumentedOutcome(new OperationCanceledException(), false);
        var requestedCancel = ExceptionPolicy.IsDocumentedOutcome(new OperationCanceledException(), true);

        // Assert: a defect anywhere in the chain is a crash; a type listed for a named thrower passes only from that
        // thrower; a cancellation passes only when it was requested
        Assert.True(allowedChain);
        Assert.False(wrappedDefect);
        Assert.False(aggregateDefect);
        Assert.IsType<ArgumentException>(packagingGrammar);
        Assert.True(listedThrower);
        Assert.IsType<InvalidOperationException>(packageMissingPart);
        Assert.False(unlistedThrower);
        Assert.IsType<ArgumentException>(ownArgument);
        Assert.False(ownThrower);
        Assert.False(unrequestedCancel);
        Assert.True(requestedCancel);
    }

    /// <summary>
    ///     Verifies that the command-line target never opens the log file a fuzzed command line names, so the fuzzer
    ///     cannot create files.
    /// </summary>
    [Fact]
    public void FuzzCorpus_Cli_LogOption_WritesNoFile()
    {
        // Arrange: a command line that names a log file in a folder that does not exist
        var folder = Path.Join(Path.GetTempPath(), $"docdown-fuzz-cli-{Guid.NewGuid():N}");
        var log = Path.Join(folder, "run.log");
        var input = Encoding.UTF8.GetBytes($"--silent\n--log\n{log}");

        // Act: run the target
        FuzzTargets.Get("cli")(input);

        // Assert: neither the folder nor the file was created, and the option was replaced by one that only records
        Assert.False(Directory.Exists(folder), "the cli target created the log folder");
        Assert.Equal(["--silent", "--results", log], CliTarget.Arguments(input));
    }

    /// <summary>
    ///     Verifies that the checksum repair of the Office targets gives an edited stored zip entry the CRC-32 of its
    ///     new content, so a mutation of the XML reaches the parsers instead of failing the checksum.
    /// </summary>
    [Fact]
    public void FuzzCorpus_ZipCrcRepair_EditedStoredEntry_GetsItsChecksum()
    {
        // Arrange: a stored Word seed with one byte of its text changed, which leaves the recorded checksum stale
        var bytes = File.ReadAllBytes(Seeds("docx").First(seed => Path.GetFileName(seed) == "clean.seed"));
        var text = Encoding.Latin1.GetString(bytes);
        var edit = text.IndexOf("</w:t>", StringComparison.Ordinal) - 1;
        Assert.True(edit > 0, "the seed holds no text run");
        bytes[edit] = (byte)(bytes[edit] == (byte)'Z' ? 'Y' : 'Z');

        // Act: repair the checksums
        var repaired = ZipCrcRepair.Repair(bytes);

        // Assert: every entry records the checksum the zip writer computes for its content
        using var archive = new ZipArchive(new MemoryStream(repaired), ZipArchiveMode.Read);
        foreach (var entry in archive.Entries)
        {
            using var content = new MemoryStream();
            using (var stream = entry.Open())
            {
                stream.CopyTo(content);
            }

            Assert.Equal(ExpectedCrc32(content.ToArray()), entry.Crc32);
        }
    }

    /// <summary>
    ///     Verifies that the checksum repair returns every input shorter than the 22-byte end of central directory
    ///     record unchanged, including the empty input, instead of searching it at a negative offset.
    /// </summary>
    [Fact]
    public void FuzzCorpus_ZipCrcRepair_InputShorterThanEndRecord_IsReturnedUnchanged()
    {
        // Arrange: every length from 0 to 21 bytes, filled with the end record signature so a search would match
        byte[] signature = [0x50, 0x4B, 0x05, 0x06];
        var inputs = Enumerable.Range(0, 22)
            .Select(length => Enumerable.Range(0, length).Select(index => signature[index % signature.Length]).ToArray())
            .ToList();

        // Act: repair each input
        var repaired = inputs.Select(input => ZipCrcRepair.Repair(input)).ToList();

        // Assert: each comes back as an equal copy
        for (var index = 0; index < inputs.Count; index++)
        {
            Assert.Equal(inputs[index], repaired[index]);
        }
    }

    /// <summary>
    ///     Verifies that the checksum repair accepts a package whose central directory is truncated, for every
    ///     truncation of the directory, and changes at most the two checksum fields of the entry.
    /// </summary>
    [Fact]
    public void FuzzCorpus_ZipCrcRepair_TruncatedCentralDirectory_ReturnsTheBytes()
    {
        // Arrange: a one-entry stored package with a stale checksum, then every cut of its central directory that
        // keeps the end record, which still points at the directory and still claims one entry
        var package = StoredPackage();
        var end = package.Length - 22;
        var directory = (int)BitConverter.ToUInt32(package, end + 16);
        var inputs = Enumerable.Range(0, end - directory)
            .Select(kept => package[..(directory + kept)].Concat(package[end..]).ToArray())
            .ToList();

        // Act: repair each truncated package; an out-of-range read would throw here
        var repaired = inputs.Select(input => ZipCrcRepair.Repair(input)).ToList();

        // Assert: each comes back as a copy of the same length that differs at most in the two checksum fields
        for (var index = 0; index < inputs.Count; index++)
        {
            Assert.Equal(MaskChecksums(inputs[index], directory), MaskChecksums(repaired[index], directory));
        }
    }

    /// <summary>
    ///     Verifies that the checksum repair returns a package unchanged when its directory offset, its local header
    ///     offset, the name length of its local header, or its entry size points outside the input.
    /// </summary>
    [Fact]
    public void FuzzCorpus_ZipCrcRepair_BogusOffsets_AreReturnedUnchanged()
    {
        // Arrange: a one-entry stored package with a stale checksum, which the repair does change, and copies with
        // one field pointing outside the input
        var package = StoredPackage();
        Assert.NotEqual(package, ZipCrcRepair.Repair(package));
        var end = package.Length - 22;
        var directory = (int)BitConverter.ToUInt32(package, end + 16);
        var inputs = new List<byte[]>
        {
            WithField(package, end + 16, 4, uint.MaxValue),                 // directory offset far past the end
            WithField(package, end + 16, 4, (uint)(package.Length - 4)),    // directory offset at the last bytes
            WithField(package, directory + 42, 4, uint.MaxValue - 8),       // local header offset far past the end
            WithField(package, directory + 42, 4, (uint)(package.Length - 10)), // local header offset at the last bytes
            WithField(package, 26, 2, ushort.MaxValue),                     // local name length past the end
            WithField(WithField(package, directory + 20, 4, int.MaxValue), directory + 24, 4, int.MaxValue) // data size
        };

        // Act: repair each damaged package
        var repaired = inputs.Select(input => ZipCrcRepair.Repair(input)).ToList();

        // Assert: none had an entry wholly inside the input, so each comes back unchanged
        for (var index = 0; index < inputs.Count; index++)
        {
            Assert.Equal(inputs[index], repaired[index]);
        }
    }

    /// <summary>
    ///     Builds a stored zip package with one entry whose recorded CRC-32 is stale, so a repair that follows the
    ///     entry changes the bytes and a repair that gives up does not.
    /// </summary>
    /// <returns>The bytes of the package; it has no archive comment, so its last 22 bytes are the end record.</returns>
    private static byte[] StoredPackage()
    {
        using var buffer = new MemoryStream();
        using (var writer = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var stream = writer.CreateEntry("entry.xml", CompressionLevel.NoCompression).Open();
            stream.Write(Encoding.ASCII.GetBytes("<root>content</root>"));
        }

        // Invert the checksum in both the local header and the central directory header
        var bytes = buffer.ToArray();
        var directory = (int)BitConverter.ToUInt32(bytes, bytes.Length - 22 + 16);
        WriteField(bytes, 14, 4, ~BitConverter.ToUInt32(bytes, 14));
        WriteField(bytes, directory + 16, 4, ~BitConverter.ToUInt32(bytes, directory + 16));
        return bytes;
    }

    /// <summary>
    ///     Returns a copy of a package with the checksum fields of its first local header and of the central directory
    ///     header at a given offset zeroed, where they lie inside the bytes.
    /// </summary>
    /// <param name="bytes">The bytes of the package; not modified.</param>
    /// <param name="directory">The offset of the central directory header.</param>
    /// <returns>The copy with the checksum fields zeroed.</returns>
    private static byte[] MaskChecksums(byte[] bytes, int directory)
    {
        var copy = (byte[])bytes.Clone();
        foreach (var field in new[] { 14, directory + 16 }.Where(field => field + 4 <= copy.Length))
        {
            WriteField(copy, field, 4, 0);
        }

        return copy;
    }

    /// <summary>
    ///     Returns a copy of bytes with one little-endian field replaced.
    /// </summary>
    /// <param name="bytes">The bytes; not modified.</param>
    /// <param name="offset">The offset of the field.</param>
    /// <param name="size">The size of the field: 2 or 4 bytes.</param>
    /// <param name="value">The new value, truncated to the size.</param>
    /// <returns>The modified copy.</returns>
    private static byte[] WithField(byte[] bytes, int offset, int size, long value)
    {
        var copy = (byte[])bytes.Clone();
        WriteField(copy, offset, size, value);
        return copy;
    }

    /// <summary>
    ///     Writes one little-endian field in place.
    /// </summary>
    /// <param name="bytes">The bytes to modify.</param>
    /// <param name="offset">The offset of the field.</param>
    /// <param name="size">The size of the field: 2 or 4 bytes.</param>
    /// <param name="value">The new value, truncated to the size.</param>
    private static void WriteField(byte[] bytes, int offset, int size, long value)
    {
        for (var index = 0; index < size; index++)
        {
            bytes[offset + index] = (byte)(value >> (8 * index));
        }
    }

    /// <summary>
    ///     Runs an action that throws and returns its exception, with the stack trace of the throw.
    /// </summary>
    /// <param name="action">The action; it must throw.</param>
    /// <returns>The exception the action threw.</returns>
    private static Exception Capture(Action action) =>
        Record.Exception(action) ?? throw new InvalidOperationException("The action did not throw.");

    /// <summary>
    ///     Gets the CRC-32 the .NET zip writer records for some content, as an oracle independent of the repair.
    /// </summary>
    /// <param name="content">The content of an entry.</param>
    /// <returns>The checksum recorded for the content.</returns>
    private static uint ExpectedCrc32(byte[] content)
    {
        using var buffer = new MemoryStream();
        using (var writer = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var stream = writer.CreateEntry("entry", CompressionLevel.NoCompression).Open();
            stream.Write(content);
        }

        buffer.Position = 0;
        using var reader = new ZipArchive(buffer, ZipArchiveMode.Read);
        return reader.Entries[0].Crc32;
    }

    /// <summary>
    ///     Replays every seed of a target and fails with the name of each seed that exposed a defect.
    /// </summary>
    /// <param name="target">The name of the target.</param>
    private static void ReplayCorpus(string target)
    {
        // Arrange: an empty corpus would replay nothing and pass vacuously
        var seeds = Seeds(target);
        Assert.NotEmpty(seeds);
        var action = FuzzTargets.Get(target);

        // Act: every seed is replayed so that all defects are reported at once
        var failures = seeds.Select(seed => Replay(action, seed, SeedDeadline)).Where(failure => failure != null).ToList();

        // Assert: no seed exposed a defect
        Assert.True(failures.Count == 0, $"Seeds of target '{target}' that exposed a defect:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    /// <summary>
    ///     Gets the seed files of a target, in ordinal order.
    /// </summary>
    /// <param name="target">The name of the target.</param>
    /// <returns>The paths of the seed files; empty when the corpus folder does not exist.</returns>
    private static List<string> Seeds(string target)
    {
        var folder = Path.Join(CorpusRoot(), target);
        return Directory.Exists(folder)
            ? [.. Directory.EnumerateFiles(folder, "*.seed").Order(StringComparer.Ordinal)]
            : [];
    }

    /// <summary>
    ///     Gets the folder of the committed seed corpora, <c>fuzz/corpus</c> under the repository root.
    /// </summary>
    /// <returns>The absolute path of the corpus folder.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the repository root cannot be found.</exception>
    private static string CorpusRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Join(directory.FullName, "DocDown.slnx")))
        {
            directory = directory.Parent;
        }

        var root = directory?.FullName
            ?? throw new InvalidOperationException("Could not locate the repository root from the test output folder.");
        return Path.Join(root, "fuzz", "corpus");
    }

    /// <summary>
    ///     Runs one seed through a target on a background task and gives up on it after a deadline, so that a target
    ///     that hangs fails the test instead of hanging the whole test run.
    /// </summary>
    /// <remarks>
    ///     The task runs on a thread-pool thread, which is a background thread: a target that never returns keeps its
    ///     thread, but cannot keep the test process alive. Only a time deadline is enforced here; memory exhaustion is
    ///     found by the scheduled libFuzzer runs, which cap the memory of the process.
    /// </remarks>
    /// <param name="action">The target.</param>
    /// <param name="seed">The path of the seed file.</param>
    /// <param name="deadline">How long the target may take.</param>
    /// <returns>A description of the defect the seed exposed, or null when the target handled it.</returns>
    private static string? Replay(FuzzTargetAction action, string seed, TimeSpan deadline)
    {
        var name = Path.GetFileName(seed);
        var data = File.ReadAllBytes(seed);
        var task = Task.Run(() => action(data));
        try
        {
            return task.Wait(deadline, TestContext.Current.CancellationToken)
                ? null
                : $"{name}: did not finish within {deadline.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)} seconds (a hang)";
        }
        // Any exception that escapes a target is the defect this test reports. The task wraps it in an
        // AggregateException, whose base exception is the one the target threw.
        catch (AggregateException ex)
        {
            var inner = ex.GetBaseException();
            return $"{name}: {inner.GetType().Name}: {inner.Message}";
        }
    }

    /// <summary>
    ///     A backend for the plain-text format that throws a given exception, standing in for a defective or a
    ///     rejecting backend in the harness self-tests.
    /// </summary>
    /// <param name="create">Creates the exception to throw.</param>
    private sealed class ThrowingExtractor(Func<Exception> create) : IDocumentExtractor
    {
        /// <inheritdoc />
        public string Id => "fuzz.selftest.throwing";

        /// <inheritdoc />
        public string DisplayName => "Fuzz self-test throwing backend";

        /// <inheritdoc />
        public IReadOnlyCollection<Core.DocumentFormat> SupportedFormats { get; } = [Core.DocumentFormat.Text];

        /// <inheritdoc />
        public int Priority => 0;

        /// <inheritdoc />
        public ExtractorAvailability ProbeAvailability() => ExtractorAvailability.Available();

        /// <inheritdoc />
        public ValueTask<ExtractionOutcome> ExtractAsync(DocumentSource source, IExtractionContext context) =>
            throw create();
    }
}
