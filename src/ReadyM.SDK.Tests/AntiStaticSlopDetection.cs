using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Access;
using ReadyM.SDK.Chunks;
using ReadyM.SDK.Client.BugReports;
using ReadyM.SDK.Client.BugReports.Screenshots;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Client.Metrics;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Server.Entities;
using ComponentTypes = Friflo.Engine.ECS.ComponentTypes;

namespace ReadyM.SDK.Tests;

public class AntiStaticSlopDetection
{
    [Fact]
    public void Sdk_assemblies_keep_runtime_bindings_in_instances()
    {
        Assembly[] assemblies = [typeof(IEntityApi).Assembly, typeof(ModServerEntityApi).Assembly, typeof(ClientEntityApi).Assembly];
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var fields = assemblies.SelectMany(assembly => assembly.GetTypes())
            // Ignore compiler delegate caches. Keep fields backing user properties and events.
            .Where(type => !type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            .SelectMany(type => type.GetFields(flags))
            .Where(field => !field.IsLiteral && !IsKnownField(field))
            .Select(field => $"{field.DeclaringType}.{field.Name} ({field.FieldType.Name})")
            .Order().ToArray();
        if (fields.Length != 0)
            Assert.Fail("Move the following static state into the SDK instance that owns it. " +
                "Inject that instance where needed and keep this check intact." + Environment.NewLine + string.Join(Environment.NewLine, fields));
    }

    // Do not add a field to this list to fix a failure. New runtime state belongs to the container.
    private static bool IsKnownField(FieldInfo field)
    {
        var owner = field.DeclaringType;
        var type = field.FieldType;
        // TODO(static cleanup): Today's native query callbacks use thread-local collectors and
        // reusable buffers. Remove these exceptions when the query carries its own callback state.
        if (field.IsDefined(typeof(ThreadStaticAttribute), false))
            return field.Name switch
            {
                "_free" => owner == type && (type == typeof(EntityBuffer) || type == typeof(ChunkBuffer)),
                "_collecting" => owner == typeof(ModServerEntityApi) && type == typeof(EntityBuffer),
                "_collectingChunks" => owner == typeof(ModServerEntityApi) && type == typeof(ChunkBuffer),
                _ => false,
            };

        // TODO(static cleanup): ComponentIds<T> on develop still retains the last IEntityApi.
        // Delete this exception once component IDs are cached by the owning API.
        if (!field.IsInitOnly)
            return owner == typeof(ComponentIds<>) && field.Name == "_last" && type.DeclaringType == owner;

        // Readonly fields can retain services, registries and callbacks across runtimes too.
        if (owner == typeof(ClientMetricsJson))
            return type == owner || type == typeof(JsonSerializerOptions) || type == typeof(JsonEncodedText);
        if (owner?.Name == "Field" && type.IsGenericType)
            return type.GetGenericTypeDefinition() == typeof(Shape<>) || type.GetGenericTypeDefinition() == typeof(Value<,>);

        return field.Name switch
        {
            "Empty" or "Set" or "<Components>k__BackingField" => type == typeof(ComponentSet),
            "Components" => type == typeof(ComponentSet) || type == typeof(ComponentTypes),
            // TODO(static cleanup): ClientComponents currently resolves against Friflo's one global
            // schema. Remove this exception when the schema owns its component lookup.
            "Resolved" => owner == typeof(ClientComponents) && type == typeof(ConcurrentDictionary<ComponentSet, ComponentTypes>),
            "<Global>k__BackingField" => owner == typeof(EventAudience) && type == owner,
            "GeneratedDeclarations" => owner == typeof(NetworkedEventRegistry) && type == typeof((string, string)[]),
            // Fixed native entry points. Remove these alongside the thread-local collectors above.
            "Collect" or "CollectChunk" => owner == typeof(ModServerEntityApi) && type == typeof(ChunkCallback),
            "CollectEntities" => owner == typeof(ModServerEntityApi) && type == typeof(EntityListCallback),
            "PngSignature" => owner == typeof(BugReportDraft) && type == typeof(byte[]),
            "Signature" => owner == typeof(PngEncoder) && type == typeof(byte[]),
            "CrcTable" => owner == typeof(PngEncoder) && type == typeof(uint[]),
            "Json" => owner == typeof(BugReportSender) && type == typeof(JsonSerializerOptions),
            _ => type.IsPrimitive || type.IsEnum || type == typeof(string),
        };
    }
}
