using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ReadyM.Api.Saves.Database.Schema;

/// <summary>Reflection-free JSON for the schema records, the same under NativeAOT and in the mod runtime.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    UseStringEnumConverter = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(SchemaModel))]
[JsonSerializable(typeof(SchemaSnapshot))]
[JsonSerializable(typeof(IReadOnlyList<SaveOp>))]
internal sealed partial class SchemaJsonContext : JsonSerializerContext;
