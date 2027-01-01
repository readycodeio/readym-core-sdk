using System.Text;
using Microsoft.CodeAnalysis;

namespace ReadyM.SDK.Lua.Definitions;

/// <summary>LuaLS metadata for one SDK side. Type tokens are distinct from the instances a mod operates on.</summary>
internal sealed class LuaDefinitions
{
    private static readonly string[] Declarations = ["Archetype", "Mixin", "Struct", "GameEvent", "NetworkedEvent", "Enum", "Rpc"];
    private static readonly string[] Constructors = ["ClientToServer", "ClientToClients", "ServerToClient", "List", "Dictionary"];
    private readonly StringBuilder _output = new();
    private SdkMetadata _sdk = null!;
    private int _eventArity;

    public string Render(SdkMetadata sdk)
    {
        _sdk = sdk;
        _output.Clear();
        _output.AppendLine("""
            ---@meta
            -- Generated from SDK metadata for Lua Language Server. Do not execute.

            ---@class __ReadyMShape<T,V>

            ---@param registration any A CLR IDisposable to release when the mod stops.
            ---@return fun()
            function track(registration) end

            ---@type any CLR namespaces are resolved dynamically.
            clr = nil

            ---@class __ReadyMEventOptions
            ---@field After? string
            ---@field SkipOnRaisingClient? boolean

            ---@class __ReadyMGameEvents
            ---@field On __ReadyMGameHandlers

            ---@type __ReadyMGameEvents
            gameEvents = {}

            ---@generic T
            ---@param defaults T
            ---@return T
            function Config(defaults) end

            ---@generic T
            ---@param value T
            ---@return T
            function clone(value) end

            ---@param register function
            function ClientMappings(register) end

            ---@param name string
            ---@param options? table
            ---@return table
            function Service(name, options) end

            ---@type string
            ModDirectory = ""

            """);
        Subscriptions();
        foreach (var global in Declarations)
            _output.AppendLine($"---@param name string\n---@param options table\n---@return table\nfunction {global}(name, options) end\n");
        foreach (var global in Constructors)
            _output.AppendLine($"---@return table\nfunction {global}(...) end\n");
        var seeding = sdk.Types.ContainsKey("ServerEvents");
        if (seeding)
        {
            _output.AppendLine("---@class __ReadyMSeeding");
            foreach (var kind in new[] { "World", "Dimension", "Area", "Cell" })
                Field("On" + kind, $"fun(self:__ReadyMSeeding, handler:fun(shape:{kind})):fun()");
            _output.AppendLine("\n---@class __ReadyMType_Seeding\nSeeding = {}\n");
        }
        var shapes = sdk.Types.Where(p => Shape(p.Value)).ToArray();
        _output.AppendLine("---@class __ReadyMServices");
        if (seeding) Field($"[{Token("Seeding")}]", "__ReadyMSeeding");
        foreach (var (name, type) in sdk.Types)
            if (type.TypeKind == TypeKind.Interface && !Reserved(name))
                Field($"[{Token(name)}]", name);
        _output.AppendLine("\n---@type __ReadyMServices\nservices = {}\n");

        _output.AppendLine("---@class __ReadyMGameHandlers");
        foreach (var (name, type) in sdk.Types)
            if (type.TypeKind == TypeKind.Struct && type.AllInterfaces.Any(i => i.Name == "INetworkedEvent"))
                Field($"[{Token(name)}]", $"fun(stage:Stage, handler:fun(event:{name}, context:EventContext), options?:__ReadyMEventOptions):fun()");
        _output.AppendLine();

        if (shapes.Length != 0) Queries(shapes);
        foreach (var (name, type) in sdk.Types)
        {
            var catalog = sdk.Catalogs.GetValueOrDefault(name, type);
            var doc = sdk.Summary(type);
            if (!type.IsStatic)
            {
                if (doc.Length > 0) _output.AppendLine("--- " + doc);
                _output.AppendLine($"---@class {name}");
                Members(type, false);
                _output.AppendLine();
            }
            // LuaGlobals.OnIndex resolves a type only when the script environment has no such key.
            if (Reserved(name)) continue;
            if (doc.Length > 0) _output.AppendLine("--- " + doc);
            var token = Token(name);
            _output.AppendLine($"---@class {token}");
            Members(catalog, true);
            if (!type.IsStatic && !type.IsAbstract && type.TypeKind is TypeKind.Class or TypeKind.Struct)
            {
                foreach (var method in type.InstanceConstructors.Where(Visible).OrderBy(m => m.ToDisplayString(), StringComparer.Ordinal))
                    _output.AppendLine("---@overload " + LuaNames.Signature(method, sdk, null, false));
                _output.AppendLine($"---@overload fun(fields:table):{name}");
            }
            // LuaLS infers generic arguments from a direct type, but loses them through inheritance.
            // Keep the nominal token too so indexers and static catalog members still resolve.
            if (Shape(type))
                _output.AppendLine($"---@type __ReadyMShape<{name},{View(name)}>|{token}");
            // A service may also carry static catalog fields. An empty table would claim to initialize them.
            var initializer = sdk.Catalogs.ContainsKey(name) ? "nil" : "{}";
            _output.AppendLine($"{name} = {initializer}\n");
        }
        return _output.ToString().ReplaceLineEndings("\n");
    }

    internal static bool Shape(INamedTypeSymbol type) => type.TypeKind == TypeKind.Struct &&
        type.AllInterfaces.Any(i => i.ToDisplayString() == "ReadyM.SDK.Archetypes.IArchetypeQueryable");

    private static bool Reserved(string name) => Declarations.Contains(name) || Constructors.Contains(name) ||
        name is "Service" or "services" or "entityEvents" or "gameEvents" or "subscribe" or "track" or "callback" or "clr" or "Config" or "ClientMappings" or "ModDirectory" or "Seeding";

    private static string Token(string name) => "__ReadyMType_" + name;

    private void Subscriptions()
    {
        foreach (var (name, type) in _sdk.Types)
        {
            // callback() requires void, and LuaDelegates passes each argument through object storage.
            if (type.DelegateInvokeMethod is not { ReturnsVoid: true } invoke ||
                invoke.Parameters.Any(p => p.RefKind != RefKind.None || p.Type.IsRefLikeType ||
                    p.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer))
                continue;
            var signature = LuaNames.Signature(invoke, _sdk, null, false, delegateSignature: true);
            _output.AppendLine($"---@overload fun(delegateType:{Token(name)}, handler:{signature}):{signature}");
        }
        _output.AppendLine("""
            ---@param delegateType any Void CLR delegate with by-value inputs.
            ---@param handler function
            ---@return function
            function callback(delegateType, handler) end

            """);

        // LuaLS can infer callback parameters individually, but not a whole delegate
        // signature from a generic argument. Lua reads missing arguments as nil.
        _eventArity = _sdk.Types.Values.SelectMany(t => t.GetMembers().OfType<IEventSymbol>())
            .Where(e => !e.IsStatic && Visible(e))
            .Select(e => (e.Type as INamedTypeSymbol)?.DelegateInvokeMethod?.Parameters.Length ?? 0)
            .Append(1).Max();
        var types = Enumerable.Range(1, _eventArity).Select(i => $"T{i}").ToArray();
        var arguments = types.Select((type, i) => $"arg{i + 1}:{type}");
        _output.AppendLine($"---@class __ReadyMEvent<{string.Join(",", types)}>\n");
        _output.AppendLine($"---@generic {string.Join(", ", types)}");
        _output.AppendLine($"---@param event __ReadyMEvent<{string.Join(",", types)}>");
        _output.AppendLine($"---@param handler fun({string.Join(", ", arguments)})");
        _output.AppendLine("---@return fun()\nfunction subscribe(event, handler) end\n");
    }

    private string View(string shape) =>
        _sdk.Types.TryGetValue(shape + "View", out var view) && view.IsRefLikeType &&
        view.GetMembers("Keep").OfType<IMethodSymbol>().Any(m =>
            SymbolEqualityComparer.Default.Equals(m.ReturnType, _sdk.Types[shape]))
            ? view.Name : shape;

    private void Queries(KeyValuePair<string, INamedTypeSymbol>[] shapes)
    {
        // The plugin calls this helper only in LuaLS's copy of a multi-shape query.
        _output.AppendLine("""
            ---@generic A, B, X, Y
            ---@param entities Entities
            ---@param first __ReadyMShape<A,X>
            ---@param second __ReadyMShape<B,Y>
            ---@return fun():X,Y
            function __readymQueryPair(entities, first, second) end

            ---@generic A, B, X, Y
            ---@param entities Entities
            ---@param first __ReadyMShape<A,X>
            ---@param second __ReadyMShape<B,Y>
            ---@return fun():A,B
            function __readymEntityPair(entities, first, second) end

            """);
        var scopes = shapes.Where(p => p.Value.AllInterfaces.Any(i => i.ToDisplayString() == "ReadyM.SDK.Archetypes.IScope"))
            .Select(p => p.Key);
        _output.AppendLine("---@alias __ReadyMScope " + string.Join("|", scopes.DefaultIfEmpty("any")) + "\n");
        var hasInDimension = _sdk.Types.TryGetValue("Entities", out var entities) &&
            entities.GetMembers("Query").OfType<IMethodSymbol>().Any(m => m.Arity == 1 &&
                m.ReturnType is INamedTypeSymbol query && query.GetMembers("InDimension").Any(Visible));
        foreach (var (name, _) in shapes)
        {
            var view = View(name);
            var scoped = "__ReadyMScopedQuery_" + name;
            _output.AppendLine($"---@class {scoped}\n---@overload fun():{view}");
            Field("Entities", $"fun(self:{scoped}):fun():{name}");
            _output.AppendLine();

            var query = "__ReadyMQuery_" + name;
            _output.AppendLine($"---@class {query}\n---@overload fun():{view}");
            Field("Entities", $"fun(self:{query}):fun():{name}");
            Field("InScope", $"fun(self:{query}, within:__ReadyMScope):{scoped}");
            if (hasInDimension)
                Field("InDimension", $"fun(self:{query}, inside:DimensionId):{scoped}");
            _output.AppendLine();
        }
        _output.AppendLine("---@class Queries");
        foreach (var (name, _) in shapes) Field($"[{Token(name)}]", $"__ReadyMQuery_{name}");
        _output.AppendLine("\n---@class __ReadyMCast");
        foreach (var (name, _) in shapes) Field($"[{Token(name)}]", $"fun(self:any):{name}");
        _output.AppendLine("\n---@class __ReadyMCreate");
        foreach (var (name, type) in shapes)
            if (type.AllInterfaces.Any(i => i.ToDisplayString() == "ReadyM.SDK.Archetypes.IArchetype"))
                Field($"[{Token(name)}]", $"fun(self:Entities, ...:any):{name}");
        _output.AppendLine("\n---@class __ReadyMEntityEvents");
        Field("OnCreated", "__ReadyMWatch");
        Field("OnDeleted", "__ReadyMWatch");
        _output.AppendLine("\n---@type __ReadyMEntityEvents\nentityEvents = {}");
        _output.AppendLine("\n---@class __ReadyMWatch");
        foreach (var (name, _) in shapes) Field($"[{Token(name)}]", $"fun(handler:fun(shape:{name})):fun()");
        _output.AppendLine();
    }

    private static bool Visible(ISymbol symbol) =>
        symbol.DeclaredAccessibility == Accessibility.Public && !SdkMetadata.Hidden(symbol);

    private static IEnumerable<INamedTypeSymbol> Parents(INamedTypeSymbol type)
    {
        for (var t = type; t != null && t.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType
                 or SpecialType.System_Enum or SpecialType.System_Delegate or SpecialType.System_MulticastDelegate); t = t.BaseType)
            yield return t;
        foreach (var contract in type.AllInterfaces) yield return contract;
    }

    private void Members(INamedTypeSymbol type, bool shared)
    {
        string owner = LuaNames.Name(type);
        var fields = new SortedDictionary<string, (string Type, string Doc)>(StringComparer.Ordinal);
        void Add(string name, string value, ISymbol? symbol = null)
        {
            if (LuaNames.Identifier(name) && !fields.ContainsKey(name))
                fields.Add(name, (value, symbol == null ? "" : _sdk.Summary(symbol)));
        }

        if (!shared && type.TypeKind == TypeKind.Enum) Add("Has", $"fun(self:{owner}, flag:{owner}):boolean");
        if (!shared && owner == "Entities" && type.TypeKind == TypeKind.Interface)
        {
            Add("Query", "Queries");
            Add("Create", "__ReadyMCreate");
        }
        if (!shared && (Shape(type) || owner == "EntityHandle")) Add("As", "__ReadyMCast");

        var parents = Parents(type).ToArray();
        var methods = new List<(IMethodSymbol Method, bool Extension)>();
        foreach (var parent in parents)
        foreach (var member in parent.GetMembers())
        {
            if (member.IsStatic != shared || !Visible(member)) continue;
            switch (member)
            {
                case IFieldSymbol field when !field.IsImplicitlyDeclared:
                    Add(field.Name, LuaNames.Type(field.Type, _sdk), field);
                    break;
                case IPropertySymbol { IsIndexer: false, GetMethod.DeclaredAccessibility: Accessibility.Public } property:
                    Add(property.Name, LuaNames.Type(property.Type, _sdk), property);
                    break;
                case IEventSymbol { Type: INamedTypeSymbol { DelegateInvokeMethod: { } invoke } } raised when !shared:
                    var parameters = invoke.Parameters.Select(p => LuaNames.Type(p.Type, _sdk))
                        .Concat(Enumerable.Repeat("nil", Math.Max(0, _eventArity - invoke.Parameters.Length)));
                    Add(raised.Name, $"__ReadyMEvent<{string.Join(",", parameters)}>", raised);
                    break;
                case IMethodSymbol { MethodKind: MethodKind.Ordinary } method
                    when method.Name is not ("Equals" or "GetHashCode" or "GetType" or "ToString"):
                    methods.Add((method, false));
                    break;
            }
        }
        if (!shared)
        {
            foreach (var method in _sdk.Extensions)
            {
                if (method.IsExtensionMethod && method.ReduceExtensionMethod(type) == null) continue;
                if (!method.IsExtensionMethod && !parents.Any(p => SymbolEqualityComparer.Default.Equals(p, method.Parameters[0].Type)))
                    continue;
                if (method.Name.StartsWith("get_", StringComparison.Ordinal))
                    Add(method.Name[4..], LuaNames.Type(method.ReturnType, _sdk), method);
                else if (!method.Name.StartsWith("set_", StringComparison.Ordinal)) methods.Add((method, true));
            }
        }
        foreach (var group in methods.GroupBy(m => m.Method.Name))
        {
            if (!shared && owner == "Services" && group.Key is "Enable" or "Disable" or "IsEnabled")
            {
                var result = group.Key == "IsEnabled" ? ":boolean" : "";
                Add(group.Key, $"fun(self:Services, service:table){result}", group.First().Method);
                continue;
            }
            var signatures = group.SelectMany(m => LuaNames.MethodSignatures(m.Method, _sdk, shared ? null : owner, m.Extension))
                .Distinct().Order(StringComparer.Ordinal).ToArray();
            Add(group.Key, signatures.Length == 1 ? signatures[0] : "(" + string.Join(")|(", signatures) + ")", group.First().Method);
        }
        // Match LuaMembers.List. GetItems() and GetItems(index) can coexist.
        if (!shared)
        {
            foreach (var count in fields.Keys.Where(key => key.EndsWith("Count", StringComparison.Ordinal) && key.Length > 5).ToArray())
            {
                string name = count[..^5];
                var lookup = methods.FirstOrDefault(m => m.Method.Name == "TryGet" + name + "Value" &&
                    m.Method.Parameters.Length == (m.Extension ? 3 : 2));
                if (lookup.Method != null)
                {
                    var args = lookup.Method.Parameters;
                    Add(name, $"table<{LuaNames.Type(args[^2].Type, _sdk)}, {LuaNames.Type(args[^1].Type, _sdk)}>");
                }
                else if (methods.FirstOrDefault(m => m.Method.Name == "Get" + name &&
                             m.Method.Parameters.Length == (m.Extension ? 2 : 1)).Method is { } get)
                    Add(name, $"table<{LuaNames.Type(get.Parameters[^1].Type, _sdk)}, {LuaNames.Type(get.ReturnType, _sdk)}>");
            }
        }
        foreach (var (name, field) in fields)
            Field(name, field.Type, field.Doc);
    }

    private void Field(string name, string type, string doc = "")
    {
        _output.Append("---@field ").Append(name).Append(' ').Append(type);
        if (doc.Length > 0) _output.Append(' ').Append(doc);
        _output.AppendLine();
    }
}
