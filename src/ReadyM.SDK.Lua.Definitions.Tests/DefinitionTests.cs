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
    public void Game_events_expose_partial_properties_and_keep_the_former_declaration_and_policy()
    {
        var sdk = Build("Game", """
            public enum Replication { OwnershipBased }
            [System.Obsolete] public enum Policy { SubjectOwner }
            public interface IGameEvent {}
            public interface INetworkedEvent : IGameEvent {}
            public interface IGameEvents { void Raise<T>(T change) where T : struct, IGameEvent; }
            public struct FlashEvent : IGameEvent {}
            public partial struct HealthChangedEvent : INetworkedEvent {
                public partial float Amount { get; set; }
            }
            public partial struct HealthChangedEvent {
                private float amount;
                public partial float Amount { get => amount; set => amount = value; }
            }
            """);
        string result = Generate(sdk);
        Assert.Contains("function GameEvent(name, options) end", result);
        Assert.Contains("function NetworkedEvent(name, options) end", result);
        Assert.DoesNotContain("\nNetworkedEvent = ", result);
        Assert.Contains("---@field OwnershipBased Replication", result);
        Assert.Contains("---@field SubjectOwner Policy", result);
        Assert.Contains("---@field Raise fun(self:GameEvents, change:any)", result);
        Assert.Contains("---@class HealthChangedEvent\n---@field Amount number", result);
        Assert.Contains("---@field [__ReadyMType_HealthChangedEvent] fun(stage:Stage, handler:fun(event:HealthChangedEvent, context:EventContext), options?:__ReadyMEventOptions):fun()", result);
        Assert.Contains("---@field [__ReadyMType_FlashEvent] fun(stage:Stage, handler:fun(event:FlashEvent, context:EventContext), options?:__ReadyMEventOptions):fun()", result);
        Assert.Contains("---@type __ReadyMGameEvents\ngameEvents = {}", result);
    }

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
        Assert.DoesNotContain("__ReadyMService<", result);
        Assert.DoesNotContain("__ReadyMAdapter", result);
    }

    [Fact]
    public void Bare_queries_offer_the_generated_view_while_Entities_returns_handles()
    {
        var sdk = Build("Views", """
            public interface IEntities {}
            namespace ReadyM.SDK.Archetypes {
                public interface IArchetypeQueryable {}
                public struct Npc : IArchetypeQueryable {}
                public readonly ref struct NpcView { public Npc Keep() => default; }
            }
            """);
        string result = Generate(sdk);
        Assert.Contains("---@class __ReadyMQuery_Npc\n---@overload fun():NpcView\n", result);
        Assert.Contains("---@class __ReadyMScopedQuery_Npc\n---@overload fun():NpcView\n", result);
        Assert.Contains("---@field Entities fun(self:__ReadyMQuery_Npc):fun():Npc\n", result);
        Assert.Contains("---@field Keep fun(self:NpcView):Npc\n", result);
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
        Assert.DoesNotContain("function inject(", result);
    }

    [Fact]
    public void Service_tokens_cover_arbitrary_interfaces_and_the_service_controller()
    {
        var sdk = Build("Interfaces", """
            public interface IStorage { bool Ready { get; } }
            public interface IServices { void Enable<T>(); void Disable<T>(); bool IsEnabled<T>(); }
            """);
        var result = Generate(sdk);
        Assert.Contains("---@field [__ReadyMType_Storage] Storage\n", result);
        Assert.Contains("---@field Enable fun(self:Services, service:table)", result);
        Assert.Contains("---@field Disable fun(self:Services, service:table)", result);
        Assert.Contains("---@field IsEnabled fun(self:Services, service:table):boolean", result);
        Assert.DoesNotContain("---@field Enable fun(self:Services)", result);
    }

    [Fact]
    public void Client_callbacks_and_registrations_have_lifetime_helpers()
    {
        var sdk = Build("ReadyM.SDK.Client", "public delegate void Handler(string data);");
        string result = Generate(sdk);
        Assert.Contains("---@return fun()\nfunction track(registration) end", result);
        Assert.Contains("function callback(delegateType, handler) end", result);
        Assert.Contains("---@overload fun(delegateType:__ReadyMType_Handler, handler:fun(data:string)):fun(data:string)", result);
    }

    [Fact]
    public void Callback_only_advertises_void_delegates_with_ordinary_inputs()
    {
        var sdk = Build("CallbackContracts", """
            public delegate void Notify(int value);
            public delegate bool Predicate(int value);
            public delegate void Edit(ref int value);
            public delegate void Produce(out int value);
            public delegate void Read(in int value);
            public delegate void View(System.Span<int> values);
            """);
        string result = Generate(sdk);
        var overload = Assert.Single(result.Split('\n'), line => line.StartsWith("---@overload fun(delegateType:"));
        Assert.Contains("__ReadyMType_Notify,", overload);
        Assert.Contains("---@class __ReadyMType_Predicate", result);
    }

    [Fact]
    public void Service_and_catalog_share_one_token_and_no_code_runs()
    {
        var sdk = Build("Fixture", """
            public interface IBase { int Count { get; } }
            public interface IItems : IBase {
                event System.Action<int, string> Added;
                event System.Action<int> Removed;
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
        Assert.Contains("---@field Added __ReadyMEvent<integer,string>", result);
        Assert.Contains("---@field Removed __ReadyMEvent<integer,nil>", result);
        Assert.Contains("---@param handler fun(arg1:T1, arg2:T2)", result);
        Assert.Contains("function subscribe(event, handler) end", result);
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
        Assert.Contains("---@field [__ReadyMType_Seeding] __ReadyMSeeding", Generate(server));
        Assert.DoesNotContain("Seeding", Generate(client));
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
