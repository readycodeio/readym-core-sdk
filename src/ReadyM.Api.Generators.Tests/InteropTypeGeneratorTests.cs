using Xunit;

namespace ReadyM.Api.Generators.Tests;

/// <summary>
/// An [InteropType] event is only marked: its id is its index in the native component registry, so nothing about it is
/// generated beyond the marker.
/// </summary>
public class InteropTypeGeneratorTests(ITestOutputHelper output)
{
    private const string Source = """
        namespace ReadyM.Api.Interop.Registry
        {
            internal interface IInteropType;

            internal class InteropTypeAttribute : System.Attribute;
        }

        namespace Mod
        {
            using ReadyM.Api.Interop.Registry;

            [InteropType]
            public partial struct Ping;
        }
        """;

    private string Generated()
    {
        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Ping.cs", Source)],
            [new InteropTypeGenerator()],
            output);

        return string.Concat(result.GeneratedSyntaxTrees.Select(tree => tree.ToString()));
    }

    [Fact]
    public void An_interop_type_is_marked_and_carries_no_id_of_its_own()
    {
        var generated = Generated();

        Assert.Contains("partial struct Ping : IInteropType", generated);
        Assert.DoesNotContain("static int Id", generated);
        Assert.DoesNotContain("GetClassId", generated);
    }
}
