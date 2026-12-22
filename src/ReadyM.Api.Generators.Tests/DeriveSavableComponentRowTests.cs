using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Friflo.Engine.ECS;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Saves;
using ReadyM.Api.Saves.Database;
using ReadyM.Native.Container;
using Xunit;

namespace ReadyM.Api.Generators.Tests;

public sealed class DeriveSavableComponentRowTests(ITestOutputHelper output)
{
    private const string Attributes = """
using System;

namespace ReadyM.Api.Generators.Tests.SaveRows;

internal sealed class DeriveSavableComponentAttribute : Attribute;
internal sealed class SaveIgnoreAttribute : Attribute;
internal sealed class SaveNameAttribute(string name) : Attribute;
internal sealed class DeriveSaveSerializableAttribute : Attribute;
""";

    private const string Components = """
using System;
using System.Numerics;
using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using ReadyM.Api.Saves;
using ReadyM.Api.Saves.Database;
using ReadyM.Native.Container;

namespace ReadyM.Api.Generators.Tests.SaveRows;

public enum Small : byte { A = 1, B = 200 }

public enum Large : int { X = -5, Y = 7 }

// Like FormId: own save code, plus the network methods the JSON save's emitter looks for.
[SaveColumn(SaveColumnType.Int64)]
public struct Id : ISaveSerializable, INetSerializable
{
    public uint Value;

    public void Serialize(NetDataWriter writer) => writer.Put(Value);

    public void Deserialize(NetDataReader reader) => Value = reader.GetUInt();

    public readonly void WriteSave(ISaveWriter writer, ISaveWriteContext context) => writer.Write(Value);

    public void ReadSave(ISaveReader reader, ISaveLoadContext context) => Value = reader.ReadUInt();
}

public struct Pair : ISaveSerializable, INetSerializable
{
    public int A;
    public string B;

    public void Serialize(NetDataWriter writer) { writer.Put(A); writer.Put(B); }

    public void Deserialize(NetDataReader reader) { A = reader.GetInt(); B = reader.GetString(); }

    public readonly void WriteSave(ISaveWriter writer, ISaveWriteContext context)
    {
        writer.BeginObject();
        writer.Name("a");
        writer.Write(A);
        writer.Name("b");
        writer.Write(B);
        writer.EndObject();
    }

    public void ReadSave(ISaveReader reader, ISaveLoadContext context)
    {
        reader.BeginObject();
        reader.Name("a");
        A = reader.ReadInt();
        reader.Name("b");
        B = reader.ReadString();
        reader.EndObject();
    }
}

[DeriveSavableComponent]
public partial struct EveryKind : IComponent
{
    private bool _flag;
    private sbyte _s8;
    private byte _u8;
    private short _s16;
    private ushort _u16;
    private int _s32;
    private uint _u32;
    private long _s64;
    private ulong _u64;
    private float _f32;
    private double _f64;
    private string _text;
    private Small _smallEnum;
    private Large _largeEnum;
    private NativeString64 _name;
    private Vector3 _position;
    private Vector2 _uv;
    private Entity _target;
    private Id _form;
    private Pair _pair;
    [SaveIgnore] private int _ignored;
}

[DeriveSavableComponent]
public partial struct WithCollections : IComponent
{
    private NativeList<int> _numbers;
    private NativeDictionary<NativeString256, float, NativeStringHash256> _map;
}

[DeriveSavableComponent]
public partial struct IntAndPair : IComponent
{
    public int A { readonly get => _a; set => _a = value; }
    public Pair P { readonly get => _p; set => _p = value; }

    private int _a;
    private Pair _p;
}

[DeriveSavableComponent]
public partial struct Tag : IComponent
{
}

[DeriveSavableComponent]
[SaveName("AVeryLongSaveNameForAComponentThatSomeoneWroteWithoutLookingAtTheLimit")]
public partial struct LongName : IComponent
{
    private int _value;
}

public static class RowDriver
{
    public static EveryKind RoundTrip(EveryKind value, ISaveWriteContext write, ISaveLoadContext load, out RowBuffer rows)
    {
        rows = new RowBuffer(value.SaveTable);
        var row = rows.AddRow();
        row.Int64(1);
        value.WriteRow(ref row, write);
        row.End();

        var read = rows.ReadRow(0);
        read.Int64();
        var copy = default(EveryKind);
        copy.ReadRow(ref read, load);
        return copy;
    }

    public static IntAndPair ReadIntAndNullPair(int a, ISaveLoadContext load)
    {
        var rows = new RowBuffer(default(IntAndPair).SaveTable);
        var row = rows.AddRow();
        row.Int64(1);
        row.Int32(a);
        row.Null();
        row.End();

        var read = rows.ReadRow(0);
        read.Int64();
        var value = new IntAndPair { A = -1, P = new Pair { A = 9, B = "kept" } };
        value.ReadRow(ref read, load);
        return value;
    }
}
""";

    private const string Ns = "ReadyM.Api.Generators.Tests.SaveRows.";

    [Fact]
    public void Table_EveryFieldKind_HasItsExactColumns()
    {
        var assembly = Compile(Components);

        Assert.Equal(
        [
            "c_every_kind",
            "entity_id Int64 NOT NULL",
            "flag Boolean NOT NULL",
            "s8 Int16 NOT NULL",
            "u8 Int16 NOT NULL",
            "s16 Int16 NOT NULL",
            "u16 Int32 NOT NULL",
            "s32 Int32 NOT NULL",
            "u32 Int64 NOT NULL",
            "s64 Int64 NOT NULL",
            "u64 Int64 NOT NULL",
            "f32 Float32 NOT NULL",
            "f64 Float64 NOT NULL",
            "text Text NOT NULL",
            "small_enum Int16 NOT NULL",
            "large_enum Int32 NOT NULL",
            "name Text NOT NULL",
            "name_wide Boolean NOT NULL",
            "position_x Float32 NOT NULL",
            "position_y Float32 NOT NULL",
            "position_z Float32 NOT NULL",
            "uv_x Float32 NOT NULL",
            "uv_y Float32 NOT NULL",
            "target Guid NULL",
            "form Int64 NOT NULL",
            "pair Json NULL",
        ], Describe(Table(assembly, "EveryKind")));

        Assert.Equal(["c_with_collections", "entity_id Int64 NOT NULL", "numbers Json NULL", "map Json NULL"],
            Describe(Table(assembly, "WithCollections")));
        Assert.Equal(["c_tag", "entity_id Int64 NOT NULL"], Describe(Table(assembly, "Tag")));
        Assert.Equal(1, Table(assembly, "Tag").KeyCount);
    }

    [Fact]
    public void LongSaveName_IsShortened_ByTheSharedRule()
    {
        var table = Table(Compile(Components), "LongName");

        Assert.Equal(DatabaseNameHelper.ComponentTable("AVeryLongSaveNameForAComponentThatSomeoneWroteWithoutLookingAtTheLimit"), table.Name);
        Assert.Equal(63, table.Name.Length);
        Assert.StartsWith("c_a_very_long_save_name_for_a_component_that_someone_", table.Name);
    }

    [Fact]
    public void Rows_EveryFieldKind_RoundTrip()
    {
        var assembly = Compile(Components);
        var targetId = Guid.NewGuid();
        var contexts = new MapContext(targetId);

        var value = Activator.CreateInstance(assembly.GetType(Ns + "EveryKind")!)!;
        var values = new Dictionary<string, object>
        {
            ["Flag"] = true,
            ["S8"] = sbyte.MinValue,
            ["U8"] = byte.MaxValue,
            ["S16"] = short.MinValue,
            ["U16"] = ushort.MaxValue,
            ["S32"] = int.MinValue,
            ["U32"] = uint.MaxValue,
            ["S64"] = long.MinValue,
            ["U64"] = ulong.MaxValue,
            ["F32"] = -0.5f,
            ["F64"] = double.MaxValue,
            ["Text"] = "ą\"b",
            ["SmallEnum"] = Enum.ToObject(assembly.GetType(Ns + "Small")!, 200),
            ["LargeEnum"] = Enum.ToObject(assembly.GetType(Ns + "Large")!, -5),
            ["Name"] = new NativeString64("Imperial City", true),
            ["Position"] = new Vector3(1, -2, 3.5f),
            ["Uv"] = new Vector2(4, 5),
            ["Form"] = Struct(assembly, "Id", ("Value", uint.MaxValue)),
            ["Pair"] = Struct(assembly, "Pair", ("A", 7), ("B", "x")),
        };
        foreach (var (name, field) in values)
            Field(value, name).SetValue(value, field);
        Field(value, "Ignored").SetValue(value, 99);

        var arguments = new object?[] { value, contexts, contexts, null };
        var copy = assembly.GetType(Ns + "RowDriver")!.GetMethod("RoundTrip")!.Invoke(null, arguments)!;
        var rows = (RowBuffer)arguments[3]!;

        foreach (var (name, field) in values)
            Assert.True(field.Equals(Field(copy, name).GetValue(copy)), $"{name} came back as {Field(copy, name).GetValue(copy)}");
        Assert.Equal(0, Field(copy, "Ignored").GetValue(copy));
        Assert.Equal([targetId], contexts.Resolved);

        Assert.Equal(255, rows.GetInt64(0, Column(rows, "u8")));
        Assert.Equal(-1, rows.GetInt64(0, Column(rows, "u64")));
        Assert.Equal(4294967295L, rows.GetInt64(0, Column(rows, "u32")));
        Assert.Equal(200, rows.GetInt64(0, Column(rows, "small_enum")));
        Assert.Equal("Imperial City", Encoding.UTF8.GetString(rows.GetUtf8(0, Column(rows, "name"))));
        Assert.Equal(1, rows.GetInt64(0, Column(rows, "name_wide")));
        Assert.Equal(targetId, rows.GetGuid(0, Column(rows, "target")));
        Assert.Equal(4294967295L, rows.GetInt64(0, Column(rows, "form")));
        Assert.Equal("""{"a":7,"b":"x"}""", Encoding.UTF8.GetString(rows.GetUtf8(0, Column(rows, "pair"))));
    }

    [Fact]
    public void Rows_NarrowString_AndNoTarget_RoundTrip()
    {
        var assembly = Compile(Components);
        var contexts = new MapContext(null);
        var value = Activator.CreateInstance(assembly.GetType(Ns + "EveryKind")!)!;
        Field(value, "Name").SetValue(value, new NativeString64("narrow", false));
        Field(value, "Text").SetValue(value, "");

        var arguments = new object?[] { value, contexts, contexts, null };
        var copy = assembly.GetType(Ns + "RowDriver")!.GetMethod("RoundTrip")!.Invoke(null, arguments)!;
        var rows = (RowBuffer)arguments[3]!;

        Assert.Equal(new NativeString64("narrow", false), Field(copy, "Name").GetValue(copy));
        Assert.False(((NativeString64)Field(copy, "Name").GetValue(copy)!).IsWide);
        Assert.True(rows.IsNull(0, Column(rows, "target")));
        Assert.True(((Entity)Field(copy, "Target").GetValue(copy)!).IsNull);
        Assert.Empty(contexts.Resolved);
    }

    [Fact]
    public void Rows_NaN_IsRefused()
    {
        var assembly = Compile(Components);
        var contexts = new MapContext(null);
        var value = Activator.CreateInstance(assembly.GetType(Ns + "EveryKind")!)!;
        Field(value, "Text").SetValue(value, "");
        Field(value, "F64").SetValue(value, double.NaN);

        var error = Assert.Throws<TargetInvocationException>(
            () => assembly.GetType(Ns + "RowDriver")!.GetMethod("RoundTrip")!.Invoke(null, [value, contexts, contexts, null]));
        Assert.Equal("Column 'f64' of 'c_every_kind': NaN is not saved.", error.InnerException!.Message);
    }

    [Fact]
    public void JsonColumn_Null_LeavesTheFieldAtItsDefault()
    {
        var assembly = Compile(Components);

        var value = assembly.GetType(Ns + "RowDriver")!.GetMethod("ReadIntAndNullPair")!.Invoke(null, [42, new MapContext(null)])!;

        Assert.Equal(42, Field(value, "A").GetValue(value));
        var pair = Field(value, "P").GetValue(value)!;
        Assert.Equal(9, pair.GetType().GetField("A")!.GetValue(pair));
        Assert.Equal("kept", pair.GetType().GetField("B")!.GetValue(pair));
    }

    [Theory]
    [InlineData("char", "private char _letter;", "_letter")]
    [InlineData("plain struct", "private Plain _value;", "_value")]
    [InlineData("class", "private object _thing;", "_thing")]
    [InlineData("SaveColumn without scalars", "private GuidId _id;", "_id")]
    public void UnmappedFieldType_IsDSC002_NamingTheField(string what, string field, string name)
    {
        var source = """
using System;
using ReadyM.Api.Saves;
using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Generators.Tests.SaveRows;

public struct Plain { public int X; }

[SaveColumn(SaveColumnType.Guid)]
public struct GuidId : ISaveSerializable
{
    public readonly void WriteSave(ISaveWriter writer, ISaveWriteContext context) { }
    public void ReadSave(ISaveReader reader, ISaveLoadContext context) { }
}

[DeriveSavableComponent]
public partial struct Broken : Friflo.Engine.ECS.IComponent
{
    private int _fine;
    FIELD
}
""".Replace("FIELD", field);

        var errors = Errors(source).Where(d => d.Id == "DSC002").ToArray();

        var error = Assert.Single(errors);
        Assert.Contains($"Field '{name}' of 'Broken'", error.GetMessage(CultureInfo.InvariantCulture));
        Assert.Equal("TestInput.cs", Path.GetFileName(error.Location.SourceTree?.FilePath));
        output.WriteLine($"{what}: {error.GetMessage(CultureInfo.InvariantCulture)}");
    }

    [Fact]
    public void FieldOfADerivedSaveSerializable_InTheSameAssembly_IsJson()
    {
        const string source = """
using Friflo.Engine.ECS;
using LiteNetLib.Utils;

namespace ReadyM.Api.Generators.Tests.SaveRows;

// As EntityRefHolder in the server's tests: the network methods are what the JSON save's emitter looks for.
[DeriveSaveSerializable]
public partial struct Holder : INetSerializable
{
    private int _tag;

    public void Serialize(NetDataWriter writer) => writer.Put(_tag);

    public void Deserialize(NetDataReader reader) => _tag = reader.GetInt();
}

[DeriveSavableComponent]
public partial struct HolderComponent : IComponent
{
    private Holder _holder;
}
""";

        var result = Run(source, SourceGeneratorTestHelper.SdkInternalsAssembly);

        Assert.Empty(result.CompilationDiagnostics.Concat(result.OutputDiagnostics).Where(d => d.Severity == DiagnosticSeverity.Error));
        var generated = result.GeneratedSyntaxTrees.Single(t => t.FilePath.EndsWith("HolderComponent.Save.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("new(\"holder\", global::ReadyM.Api.Saves.Database.SaveColumnType.Json, true)", generated);
    }

    [Fact]
    public void TwoFieldsOnOneColumn_IsDSC003_NamingBoth()
    {
        const string source = """
namespace ReadyM.Api.Generators.Tests.SaveRows;

[DeriveSavableComponent]
public partial struct Clash : Friflo.Engine.ECS.IComponent
{
    private int _levelOffset;
    private int _LevelOffset;
}
""";

        var error = Assert.Single(Errors(source), d => d.Id == "DSC003");
        Assert.Equal("Fields '_levelOffset' and '_LevelOffset' of 'Clash' both map to column 'level_offset'.",
            error.GetMessage(CultureInfo.InvariantCulture));
    }

    // Under the name the SDK lets see its internals, as a component's own assembly is; each compile in a load context
    // of its own, since that name loads once per context.
    private Assembly Compile(string components)
    {
        var result = Run(components, SourceGeneratorTestHelper.SdkInternalsAssembly);
        Assert.Empty(result.CompilationDiagnostics.Concat(result.OutputDiagnostics).Where(d => d.Severity == DiagnosticSeverity.Error));

        using var image = new MemoryStream();
        var emitted = result.OutputCompilation.Emit(image);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        image.Position = 0;
        return new AssemblyLoadContext(name: null, isCollectible: true).LoadFromStream(image);
    }

    private static FieldInfo Field(object value, string name)
        => value.GetType().GetField("_" + char.ToLowerInvariant(name[0]) + name.Substring(1), BindingFlags.Instance | BindingFlags.NonPublic)
           ?? throw new MissingFieldException(value.GetType().Name, name);

    // The generator's own diagnostics, then the compiler's over its output.
    private Diagnostic[] Errors(string source)
    {
        var result = Run(source);
        return result.CompilationDiagnostics.Concat(result.OutputDiagnostics).Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    }

    private SourceGeneratorTestHelper.GeneratorRunResult Run(string source, string? assemblyName = null)
        => SourceGeneratorTestHelper.RunGenerators(
            [("Attributes.cs", Attributes), ("TestInput.cs", source)],
            [new DeriveSavableComponentGenerator()],
            output,
            assemblyName: assemblyName);

    private static TableDescriptor Table(Assembly assembly, string type)
    {
        var value = Activator.CreateInstance(assembly.GetType(Ns + type)!)!;
        return (TableDescriptor)value.GetType().GetProperty("SaveTable")!.GetValue(value)!;
    }

    private static string[] Describe(TableDescriptor table)
        => [table.Name, ..table.Columns.Select(c => $"{c.Name} {c.Type} {(c.Nullable ? "NULL" : "NOT NULL")}")];

    private static int Column(RowBuffer rows, string name)
        => rows.Table.Columns.Select((c, i) => (c, i)).Single(x => x.c.Name == name).i;

    private static object Struct(Assembly assembly, string type, params (string Field, object Value)[] fields)
    {
        var value = Activator.CreateInstance(assembly.GetType(Ns + type)!)!;
        foreach (var (field, fieldValue) in fields)
            value.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public)!.SetValue(value, fieldValue);
        return value;
    }

    /// <summary>Hands out one guid for any reference and records what it is asked to resolve; no entity store needed.</summary>
    private sealed class MapContext(Guid? id) : ISaveWriteContext, ISaveLoadContext
    {
        public List<Guid> Resolved { get; } = [];

        public ushort Version => 1;

        public IDimensionSaveNames? DimensionNames => null;

        public Guid? EntityRefId(Entity entity) => id;

        public Entity ResolveEntityRef(Guid guid)
        {
            Resolved.Add(guid);
            return default;
        }

        public void WriteEntityRef(ISaveWriter writer, Entity entity)
            => throw new NotSupportedException("The row path never writes a reference as JSON here.");

        public Entity ReadEntityRef(ISaveReader reader)
            => throw new NotSupportedException("The row path never reads a reference as JSON here.");
    }
}
