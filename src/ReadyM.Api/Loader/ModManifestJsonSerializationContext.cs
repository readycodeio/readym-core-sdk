using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReadyM.Api.Loader;

[JsonSerializable(typeof(ModManifest))]
[JsonSerializable(typeof(ModManifest.ModDependency))]
[JsonSerializable(typeof(ModManifest.ModLuaEntries))]
// The one way both sides read a manifest: comments and trailing commas allowed.
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, WriteIndented = true, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip)]
internal partial class ModManifestSerializerContext : JsonSerializerContext;