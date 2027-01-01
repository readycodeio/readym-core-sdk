using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace ReadyM.SDK.Lua.Definitions.Tests;

public sealed class DefinitionTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("readym-luals-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Build(string name, string source, params string[] references)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(documentationMode: DocumentationMode.Diagnose));
        var compilation = CSharpCompilation.Create(name, [tree],
            references.Prepend(typeof(object).Assembly.Location).Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        string path = Path.Combine(_folder, name + ".dll");
        using var dll = File.Create(path);
        using var xml = File.Create(Path.ChangeExtension(path, ".xml"));
        var result = compilation.Emit(dll, xmlDocumentationStream: xml);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return path;
    }

    private static string Generate(params string[] roots) => new LuaDefinitions().Render(SdkMetadata.Read(roots, []));

    [Fact]
    public void Trailing_out_parameters_form_an_additional_result_signature()
    {
        var sdk = Build("Outputs", """
            public interface IStorage {
                bool TryFind(string key, out int id, out string name);
                void Get(out int id);
                bool Middle(out int id, string key);
            }
            """);
        string result = Generate(sdk);
        Assert.Contains("fun(self:Storage, key:string, id:integer, name:string):boolean", result);
        Assert.Contains("fun(self:Storage, key:string):boolean,integer,string", result);
        Assert.Contains("fun(self:Storage):integer", result);
        Assert.Contains("---@field Middle fun(self:Storage, id:integer, key:string):boolean\n", result);
    }

    [Theory]
    [InlineData("Client", false)]
    [InlineData("Server", true)]
    public void Scoped_queries_offer_views_and_handles_but_cannot_be_narrowed_again(string side, bool dimensions)
    {
        var sdk = Build("ReadyM.SDK." + side, $$"""
            namespace ReadyM.SDK.Archetypes {
                public interface IArchetypeQueryable {}
                public struct Character : IArchetypeQueryable {}
            }
            namespace ReadyM.SDK.{{side}}.Entities {
                using ReadyM.SDK.Archetypes;
                public interface IEntities { EntityQuery<T> Query<T>(); }
                public interface IPlayers { ScopedQuery<Character> AreaPlayers { get; } }
                public struct DimensionId {}
                public struct ScopedQuery<T> {}
                public struct EntityQuery<T> {
                    public ScopedQuery<T> InScope(object scope) => default;
                    {{(dimensions ? "public ScopedQuery<T> InDimension(DimensionId id) => default;" : "")}}
                }
            }
            """);
        string result = Generate(sdk);
        Assert.Contains("---@field AreaPlayers __ReadyMScopedQuery_Character\n", result);
        Assert.Contains("---@class __ReadyMScopedQuery_Character\n---@overload fun():Character\n" +
            "---@field Entities fun(self:__ReadyMScopedQuery_Character):fun():Character\n\n", result);
        Assert.Contains("---@field Entities fun(self:__ReadyMQuery_Character):fun():Character\n", result);
        Assert.Contains("---@field InScope fun(self:__ReadyMQuery_Character, within:__ReadyMScope):__ReadyMScopedQuery_Character\n", result);
        Assert.Equal(dimensions, result.Contains("---@field InDimension fun(self:__ReadyMQuery_Character, inside:DimensionId):__ReadyMScopedQuery_Character\n"));
    }

    [Fact]
    public void Only_typed_services_offer_entity_queries()
    {
        var sdk = Build("QueryContracts", """
            public interface IEntities {}
            namespace ReadyM.SDK.Archetypes {
                public interface IArchetypeQueryable {}
                public struct Npc : IArchetypeQueryable {}
            }
            """);
        string result = Generate(sdk);
        Assert.Contains("---@field [__ReadyMType_Entities] Entities\n", result);
        Assert.Contains("---@field Query Queries\n", result);
        Assert.Contains("---@class Queries\n---@field [__ReadyMType_Npc] __ReadyMQuery_Npc\n", result);
        Assert.Contains("---@class __ReadyMQuery_Npc\n---@overload fun():Npc\n", result);
        Assert.Contains("---@field [__ReadyMType_Npc] fun(self:any):Npc\n", result);
        Assert.DoesNotContain("__ReadyMService<Entities>", result);
        Assert.DoesNotContain("__ReadyMAdapter", result);
    }

    [Fact]
    public void Entity_lifecycle_callbacks_are_global_and_typed_by_shape()
    {
        var sdk = Build("Lifecycle", """
            public interface IEntities {}
            namespace ReadyM.SDK.Archetypes {
                public interface IArchetypeQueryable {}
                public struct Npc : IArchetypeQueryable {}
            }
            """);
        string result = Generate(sdk);
        Assert.Contains("---@type __ReadyMEntityEvents\nentityEvents = {}\n", result);
        Assert.Contains("---@class __ReadyMEntityEvents\n---@field OnCreated __ReadyMWatch\n---@field OnDeleted __ReadyMWatch\n", result);
        Assert.Contains("---@field [__ReadyMType_Npc] fun(handler:fun(shape:Npc)):fun()\n", result);
        Assert.Equal(1, result.Split("---@field OnCreated ").Length - 1);
        Assert.Equal(1, result.Split("---@field OnDeleted ").Length - 1);
    }

    [Fact]
    public void Services_index_maps_an_interface_token_to_its_instance_type()
    {
        var sdk = Build("Contracts", """
            public interface IEntities {}
            public interface IServices {}
            public class services {}
            public struct EntityId {}
            """);
        string result = Generate(sdk);
        Assert.Contains("---@field [__ReadyMType_Entities] Entities\n", result);
        Assert.Contains("---@field [__ReadyMType_Services] Services\n", result);
        Assert.DoesNotContain("---@field [__ReadyMType_EntityId]", result);
        Assert.Contains("---@type __ReadyMServices\nservices = {}", result);
        Assert.Equal(1, result.Split("\nservices = ").Length - 1);
        Assert.Contains("function inject(service) end", result);
    }

    [Fact]
    public void Service_and_catalog_share_one_token_and_no_code_runs()
    {
        var sdk = Build("Fixture", """
            public interface IBase { int Count { get; } }
            public interface IItems : IBase {
                event System.Action<int, string> Added;
                string? Search(int id);
            }
            public static class Items {
                public static int Gold => throw new System.Exception();
            }
            internal class PrivateThing { }
            public class Generic<T> { }
            public sealed class NoteAttribute : System.Attribute { }
            public static class Helpers {
                public static bool Contains(this IItems items, string key) => false;
            }
            """);
        string result = Generate(sdk);
        Assert.Equal(1, result.Split("\nItems = ").Length - 1);
        Assert.Contains("---@field Count integer", result);
        Assert.Contains("---@field Gold integer", result);
        Assert.Contains("---@field Added fun(self:Items, handler:fun(", result);
        Assert.Contains("---@field Contains fun(self:Items, key:string):boolean", result);
        Assert.Contains("---@field Search fun(self:Items, id:integer):string|nil", result);
        Assert.DoesNotContain("PrivateThing", result);
        Assert.DoesNotContain("Generic =", result);
        Assert.DoesNotContain("NoteAttribute", result);
        Assert.DoesNotContain("Helpers =", result);
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == "Fixture");
    }

    [Fact]
    public void Reads_inherited_documentation_and_follows_core_references_in_stable_order()
    {
        var common = Build("ReadyM.Shared", """
            public struct Source {
                /// <summary>Current <c>health</c>.</summary>
                public float Hp;
            }
            """);
        var game = Build("Game", """
            public struct Hero {
                public Source Source;
                /// <inheritdoc cref="Source.Hp"/>
                public float Hp;
            }
            """, common);
        string result = Generate(game);
        Assert.Contains("---@field Hp number Current health.", result.Split("---@class Hero\n")[1]);
        Assert.Contains("---@class Source", result);
        Assert.Equal(result, Generate(game, common));
        Assert.Equal(result, Generate(common, game));
    }

    [Fact]
    public void Parameters_accept_implicit_conversions_but_results_keep_the_declared_type()
    {
        var sdk = Build("Conversions", """
            public struct Key { }
            public struct Value {
                public static implicit operator Value(Key key) => new();
            }
            public interface IStorage {
                Value Put(Value value);
                void Transform(System.Func<Key, Value> factory, bool replace = false);
            }
            """);
        var result = Generate(sdk);
        Assert.Contains("---@field Put fun(self:Storage, value:Value|Key):Value\n", result);
        Assert.Contains("factory:(fun(arg:Key):Value), replace?:boolean", result);
    }

    [Fact]
    public void Generated_collections_select_indexed_accessors_and_dictionary_keys()
    {
        var sdk = Build("Collections", """
            public interface IInventory {
                int ItemsCount { get; }
                object GetItems();
                string GetItems(int index);
                int PricesCount { get; }
                bool TryGetPricesValue(string name, out float value);
            }
            """);
        var result = Generate(sdk);
        Assert.Contains("---@field Items table<integer, string>", result);
        Assert.Contains("---@field Prices table<string, number>", result);
    }

    [Fact]
    public void Lua_declaration_functions_take_precedence_over_a_matching_sdk_interface()
    {
        var sdk = Build("Common", "public interface IArchetype {}");
        var result = Generate(sdk);
        Assert.Contains("function Archetype(name, options)", result);
        Assert.DoesNotContain("\nArchetype = ", result);
    }

    [Fact]
    public void Search_paths_resolve_references_without_exporting_unrelated_dll_files()
    {
        var core = Build("ReadyM.Shared", "public enum Team { Red, Blue }");
        var game = Build("Game", "public struct Character { public Team Team; }", core);
        var library = Directory.CreateDirectory(Path.Combine(_folder, "refs")).FullName;
        File.Move(core, Path.Combine(library, Path.GetFileName(core)));
        Build("Unused", "public class NotReferenced {}");
        Assert.Throws<FileNotFoundException>(() => Generate(game));
        var result = new LuaDefinitions().Render(SdkMetadata.Read([game], [library]));
        Assert.Contains("---@field Team Team", result);
        Assert.Contains("---@field Red Team", result);
        Assert.DoesNotContain("NotReferenced", result);
    }

    [Fact]
    public void Metadata_only_generation_works_without_xml_and_does_not_rewrite_identical_output()
    {
        var target = Build("Game", "public class Character { public int Level; }");
        File.Delete(Path.ChangeExtension(target, ".xml"));
        var output = Path.Combine(_folder, "lua", "sdk.d.lua");
        Assert.Equal(0, Program.Main(["--output", output, target]));
        Assert.Contains("---@field Level integer", File.ReadAllText(output));
        File.SetLastWriteTimeUtc(output, DateTime.UnixEpoch);
        Assert.Equal(0, Program.Main(["--output", output, target]));
        Assert.Equal(DateTime.UnixEpoch, File.GetLastWriteTimeUtc(output));
    }

    [Fact]
    public void Separate_runs_expose_only_the_requested_side()
    {
        var server = Build("ReadyM.SDK.Server", "public interface IServerEvents {}");
        var client = Build("ReadyM.SDK.Client", "public interface IClientEvents {}");
        Assert.DoesNotContain("ClientEvents", Generate(server));
        Assert.DoesNotContain("ServerEvents", Generate(client));
        Assert.Throws<InvalidOperationException>(() => Generate(server, client));
    }

    [Fact]
    public void Ambiguous_global_is_omitted_and_reported()
    {
        var first = Build("One", "namespace A { public struct Conflict {} }");
        var second = Build("Two", "namespace B { public struct Conflict {} }");
        var metadata = SdkMetadata.Read([first, second], []);
        Assert.DoesNotContain("\nConflict =", new LuaDefinitions().Render(metadata));
        Assert.Contains(metadata.Warnings, warning => warning.Contains("A.Conflict") && warning.Contains("B.Conflict"));
    }

    [Fact]
    public void Failed_generation_preserves_the_previous_library()
    {
        string path = Path.Combine(_folder, "sdk.d.lua");
        File.WriteAllText(path, "previous");
        Assert.NotEqual(0, Program.Main(["--output", path, Path.Combine(_folder, "Missing.dll")]));
        Assert.Equal("previous", File.ReadAllText(path));
    }
}
