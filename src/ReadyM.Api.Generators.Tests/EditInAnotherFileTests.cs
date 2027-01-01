using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace ReadyM.Api.Generators.Tests;

/// <summary>
/// An editor runs the generators again after every edit and keeps what it thinks has not changed. What a type refers to may be in another
/// file than its attribute, and an edit there has to arrive: the second run gives what a run from nothing gives.
/// </summary>
public sealed class EditInAnotherFileTests(ITestOutputHelper output)
{
    private const string Usings = """
        using Friflo.Engine.ECS;
        using ReadyM.Api.Attributes;
        using ReadyM.Api.Generators;
        using ReadyM.Api.Multiplayer.Generators;
        using ReadyM.SDK.Attributes;

        """;

    private const string Bytes = "namespace Mod; public enum Kind : byte { A }";
    private const string Ints = "namespace Mod; public enum Kind : int { A }";

    [Theory]
    [InlineData("[DeriveINetworkedComponent] public partial struct C : IComponent { private Kind _a; }", Bytes, Ints)]
    [InlineData("[DeriveINetworkSerializable] public partial struct C { public Kind A; }", Bytes, Ints)]
    [InlineData("[DeriveSavableComponent] public partial struct C : IComponent { private Kind _a; }", Bytes, Ints)]
    [InlineData("[DeriveSaveSerializable] public partial struct C { private Kind _a; }", Bytes, Ints)]
    [InlineData("public struct C : IComponent { private int _a; }", "[assembly: NativeComponentFor(forType: typeof(Mod.C))]", "[assembly: NativeComponentFor(forType: typeof(Mod.C), bindDelete: true)]")]
    [InlineData("[DeriveNativeBinding] public partial struct C { private nint _a; private D _d; }", "namespace Mod; [DeriveNativeBinding] public partial struct D;", "namespace Mod; [DeriveNativeBinding] public partial struct D { private nint _b; }")]
    [InlineData("[GameEvent(Replication.Anyone, Scope = EventScope.Server)] public partial struct CEvent { public partial Kind A { get; set; } }", Bytes, Ints)]
    [InlineData("[GameEvent(Replication.Anyone, Scope = EventScope.Server, Reject = typeof(Kind))] public partial struct CEvent;", Bytes, Ints)]
    [InlineData("[Service] public sealed partial class C { [EventHandler(Stage.Apply)] public void On(in DEvent e) { } }", "namespace Mod; public partial struct DEvent;", "namespace Mod; [GameEvent(Replication.Anyone, Scope = EventScope.Server)] public partial struct DEvent;")]
    [InlineData("[Archetype] [Include(typeof(M))] public readonly partial struct C;", "namespace Mod; [ArchetypeMixin(Replication.None)] public readonly partial struct M { public partial int X { get; set; } }", "namespace Mod; [ArchetypeMixin(Replication.None)] public readonly partial struct M { public partial long X { get; set; } }")]
    [InlineData("[ArchetypeMixin(Replication.None)] [ExplicitComponent(typeof(D))] public readonly partial struct C { public partial int X { get; } }", "namespace Mod; public struct D : IComponent { public int x; }", "namespace Mod; public struct D : IComponent { public int X; }")]
    [InlineData("[Archetype] public readonly partial struct C;", "namespace Mod;", "namespace Mod; [Archetype] public readonly partial struct D;")]
    [InlineData("[Service] public sealed partial class C;", "namespace Mod;", "namespace Mod; [Service] public sealed partial class D;")]
    [InlineData("[RpcContracts] public static partial class C { [ClientToServer] public static partial void Ping(Kind a); }", "namespace Mod;", "namespace Mod; [RpcContracts] public static partial class D { [ClientToServer] public static partial void Pong(int a); }")]
    public void It_arrives(string marked, string before, string after)
    {
        var first = SourceGeneratorTestHelper.CreateCompilation(
            [("Marked.cs", Usings + "namespace Mod; " + marked), ("Other.cs", Usings + before)], output,
            [typeof(SDK.Attributes.ArchetypeAttribute).Assembly, typeof(SDK.Server.Entities.IEntities).Assembly], GeneratedMod.SdkInternals);
        var other = first.SyntaxTrees.Last();
        var second = first.ReplaceSyntaxTree(other, CSharpSyntaxTree.ParseText(
            Usings + after, (CSharpParseOptions)other.Options, other.FilePath, cancellationToken: TestContext.Current.CancellationToken));

        var driver = NewDriver().RunGenerators(first, TestContext.Current.CancellationToken);
        var written = Written(driver);
        var again = Written(driver.RunGenerators(second, TestContext.Current.CancellationToken));

        Assert.NotEqual(written, again);
        Assert.Equal(Written(NewDriver().RunGenerators(second, TestContext.Current.CancellationToken)), again);
    }

    private static GeneratorDriver NewDriver()
        => CSharpGeneratorDriver.Create(GeneratedMod.AllOf<IIncrementalGenerator>().Select(GeneratorExtensions.AsSourceGenerator));

    private static string Written(GeneratorDriver driver)
    {
        var result = driver.GetRunResult();
        Assert.All(result.Results, generator => Assert.Null(generator.Exception));

        return string.Concat(result.GeneratedTrees.Select(tree => $"{tree.FilePath}\n{tree}\n"))
               + string.Concat(result.Diagnostics.Select(diagnostic => diagnostic.GetMessage() + "\n"));
    }
}
