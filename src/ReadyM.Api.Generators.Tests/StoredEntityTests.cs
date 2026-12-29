using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Native.Container;
using ReadyM.Native.LowLevel;
using ReadyM.SDK.TestHarness;
using Xunit;
using static ReadyM.Api.Generators.Tests.DeriveTestAssert;

namespace ReadyM.Api.Generators.Tests;

/// <summary>A component's stored entities: a field, a list item and a dictionary value, sent, saved and mirrored in C++.</summary>
public sealed class StoredEntityTests(ITestOutputHelper output)
{
    private const string Source = """
using Friflo.Engine.ECS;
using ReadyM.Api.Multiplayer.Generators;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Native.Container;
using ReadyM.Native.LowLevel;

namespace Mod;

[DeriveINetworkedComponent]
public partial struct AimComponent(AllocatorKind kind) : INetworkedComponent
{
    private RawEntity _target;
    private NativeList<RawEntity> _seen = new(2, kind);
    private NativeDictionary<byte, RawEntity, ByteHash> _slots = new(2, kind);
}
""";

    private static readonly NetworkId FirstId = new(PlayerId.Server, 3);
    private static readonly NetworkId SecondId = new(PlayerId.Server, 4);

    // Each side has its own entity for the same network id
    private static readonly RawEntity First = RawEntities.From(12, 2);
    private static readonly RawEntity Second = RawEntities.From(13, 1);
    private static readonly RawEntity FirstThere = RawEntities.From(40, 1);
    private static readonly RawEntity SecondThere = RawEntities.From(41, 5);

    private readonly ErrorRecordingLogger _log = new();

    private NetworkSerializationContext Side(RawEntity first, RawEntity second)
    {
        var entities = new FakeNetworkedEntities();
        entities.Add(FirstId, first);
        entities.Add(SecondId, second);
        return new NetworkSerializationContext(new NoInternedStrings(), entities, _log, "AimComponent");
    }

    [Theory]
    [InlineData("WriteNetwork", "TryReadNetwork")]
    [InlineData("WriteDelta", "TryReadDelta")]
    public void Every_stored_entity_arrives_as_the_receivers_own(string write, string read)
    {
        var type = Component();
        var sent = Activator.CreateInstance(type, AllocatorKind.Default)!;
        SetProperty(sent, "Target", First);
        Invoke(sent, "AddSeen", Second);
        var slots = new NativeDictionary<byte, RawEntity, ByteHash>(2, AllocatorKind.Default);
        slots.Add(5, First);
        Invoke(sent, 1, "SetSlots", slots);

        var writer = new NetDataWriter();
        Invoke(sent, write, writer, Side(First, Second));
        var reader = new NetDataReader(writer.CopyData());
        var received = Activator.CreateInstance(type, AllocatorKind.Default)!;
        Invoke(received, read, reader, Side(FirstThere, SecondThere));

        Assert.True(reader.EndOfData);
        Assert.Empty(_log.Errors);
        AssertPropertyValue(received, "Target", FirstThere);
        Assert.Equal(SecondThere, Assert.Single(GetField<NativeList<RawEntity>>(received, "_seen")));
        var slot = Assert.Single(GetField<NativeDictionary<byte, RawEntity, ByteHash>>(received, "_slots"));
        Assert.Equal((5, FirstThere), (slot.Key, slot.Value));
    }

    [Fact]
    public void Storing_the_same_entity_again_sends_nothing_and_another_revision_does()
    {
        var component = Activator.CreateInstance(Component(), AllocatorKind.Default)!;
        SetProperty(component, "Target", First);
        Invoke(component, "ClearDirty");

        SetProperty(component, "Target", First);
        AssertPropertyValue(component, "IsDirty", false);

        SetProperty(component, "Target", RawEntities.From(First.Id, (short)(First.Revision + 1)));
        AssertPropertyValue(component, "IsDirty", true);
    }

    [Fact]
    public void A_stored_entity_writes_and_reads_itself_in_a_save()
    {
        var result = SourceGeneratorTestHelper.RunGenerators(
            [("TestInput.cs", """
                using Friflo.Engine.ECS;
                using ReadyM.Api.Generators;
                using ReadyM.Api.Saves;

                namespace Mod;

                [DeriveSavableComponent]
                public partial struct AimComponent
                {
                    private RawEntity _target;
                }
                """)],
            [new DeriveSavableComponentGenerator()], output, assemblyName: "ReadyM.Api.Tests");

        var generated = string.Concat(result.GeneratedSyntaxTrees);
        Assert.Contains("_target.WriteSave(writer, in context);", generated);
        Assert.Contains("_target.ReadSave(reader, in context);", generated);
        Assert.DoesNotContain(result.OutputDiagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void The_native_mirror_holds_the_native_raw_entity()
    {
        var result = SourceGeneratorTestHelper.RunGenerator<DeriveCppNativeComponentGenerator>("""
            using Friflo.Engine.ECS;
            using ReadyM.Api.Attributes;
            using ReadyM.Api.Multiplayer.Generators;
            using System.Runtime.InteropServices;

            namespace ReadyM.Api.Generators.Tests.TestTypes;

            [DeriveINetworkedComponent, NativeComponent]
            [StructLayout(LayoutKind.Sequential)]
            public partial struct AimComponent : IComponent
            {
                private RawEntity _target;
            }
            """, output);

        var generated = string.Concat(result.GeneratedSyntaxTrees);
        Assert.Contains("Friflo::Engine::ECS::RawEntity _target = {};", generated);
        Assert.Contains("if (_target != value)", generated);
    }

    private Type Component()
    {
        var result = SourceGeneratorTestHelper.RunGenerator<DeriveINetworkedComponentGenerator>(Source, output);
        return SourceGeneratorTestHelper.EmitToAssembly(result.OutputCompilation, output).GetType("Mod.AimComponent")!;
    }
}
