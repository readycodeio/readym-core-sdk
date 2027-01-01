using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace ReadyM.Api.Generators.Tests;

public sealed class DiagnosticIdTests
{
    /// <summary>An error nobody tests can stop being reported, and nobody would notice.</summary>
    [Fact]
    public void Every_error_a_generator_reports_is_named_in_a_test()
    {
        var tests = Path.GetDirectoryName(ThisFile())!;
        var reported = IdsIn(Path.Combine(tests, "..", "ReadyM.Api.Generators"));
        var tested = IdsIn(tests);

        Assert.NotEmpty(reported);
        Assert.Empty(reported.Except(tested).Order());
    }

    private static HashSet<string> IdsIn(string folder)
        => [.. Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"))
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), "\"([A-Z]{2,}[0-9]{3})\""))
            .Select(match => match.Groups[1].Value)];

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
