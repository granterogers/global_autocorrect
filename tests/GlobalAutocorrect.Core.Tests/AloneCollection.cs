using Xunit;

namespace GlobalAutocorrect.Core.Tests;

/// <summary>
/// Tests that measure wall-clock time run after the rest, not beside it: under the parallel run the thread pool is busy, and
/// a 100 ms timeout fired after 9.5 s (UpdateTests.R13_3), a failure of the machine, not of the code.
/// </summary>
[CollectionDefinition("Alone", DisableParallelization = true)]
public sealed class AloneCollection;
