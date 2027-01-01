using Xunit;

namespace ReadyM.Api.Generators.Tests;

/// <summary>Compares the whole of a generated C++ header, as <see cref="GeneratedText"/> does any generated file.</summary>
internal static class CppText
{
    /// <summary>The run generated this one header and nothing else.</summary>
    public static void AssertOnly(string expected, SourceGeneratorTestHelper.GeneratorRunResult result)
        => AssertSame(expected, Of(Assert.Single(result.GeneratedSyntaxTrees).ToString()));

    public static void AssertSame(string expected, string actual) => GeneratedText.AssertSame(Commentable(expected), actual);

    /// <summary>The header in a generated C# file, which holds it inside a comment.</summary>
    private static string Of(string generated)
    {
        Assert.StartsWith("/*", generated);
        Assert.EndsWith("*/", generated.TrimEnd());

        return generated.Trim()[2..^2];
    }

    /// <summary>As the generator writes the comments of a header that is inside a comment itself.</summary>
    private static string Commentable(string header) => header.Replace("/*", "(*").Replace("*/", "*)");
}
