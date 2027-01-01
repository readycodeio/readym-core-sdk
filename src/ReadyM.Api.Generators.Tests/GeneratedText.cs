using Xunit;

namespace ReadyM.Api.Generators.Tests;

/// <summary>Compares the whole of a generated file, every line in order, without regard to indentation and blank lines.</summary>
internal static class GeneratedText
{
    public static void AssertSame(string expected, string actual)
    {
        var wanted = LinesOf(expected);
        var written = LinesOf(actual);

        for (var i = 0; i < Math.Max(wanted.Length, written.Length); i++)
        {
            var (want, got) = (wanted.ElementAtOrDefault(i), written.ElementAtOrDefault(i));

            if (want != got)
                Assert.Fail($"Line {i + 1} differs.\nexpected: {want ?? "<the end>"}\nwritten:  {got ?? "<the end>"}\n\nThe whole of it:\n{actual}");
        }
    }

    private static string[] LinesOf(string text)
        => [.. text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)];
}
