using Xunit;

namespace ReadyM.Api.Generators.Tests;

/// <summary>Compares the whole of a generated C++ header, every line in order, without regard to indentation and blank lines.</summary>
internal static class CppText
{
    /// <summary>The run generated this one header and nothing else.</summary>
    public static void AssertOnly(string expected, SourceGeneratorTestHelper.GeneratorRunResult result)
        => AssertSame(expected, Of(Assert.Single(result.GeneratedSyntaxTrees).ToString()));

    public static void AssertSame(string expected, string actual)
    {
        var wanted = LinesOf(Commentable(expected));
        var written = LinesOf(actual);

        for (var i = 0; i < Math.Max(wanted.Length, written.Length); i++)
        {
            var (want, got) = (wanted.ElementAtOrDefault(i), written.ElementAtOrDefault(i));

            if (want != got)
                Assert.Fail($"Line {i + 1} differs.\nexpected: {want ?? "<the end>"}\nwritten:  {got ?? "<the end>"}\n\nThe whole of it:\n{actual}");
        }
    }

    /// <summary>The header in a generated C# file, which holds it inside a comment.</summary>
    private static string Of(string generated)
    {
        Assert.StartsWith("/*", generated);
        Assert.EndsWith("*/", generated.TrimEnd());

        return generated.Trim()[2..^2];
    }

    /// <summary>As the generator writes the comments of a header that is inside a comment itself.</summary>
    private static string Commentable(string header) => header.Replace("/*", "(*").Replace("*/", "*)");

    private static string[] LinesOf(string text)
        => [.. text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)];
}
