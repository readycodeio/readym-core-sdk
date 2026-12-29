using System.Text.Json;
using Neo.IronLua;

namespace ReadyM.SDK.Lua;

internal static class LuaConfig
{
    public static LuaTable Read(string folder, LuaTable defaults)
    {
        var path = Path.Combine(folder, "config.json");
        if (!File.Exists(path))
            return defaults;
        using var json = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
        {
            AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip,
        });
        if (json.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"{path} must contain a JSON object");
        return Merge(json.RootElement, defaults);
    }

    private static LuaTable Merge(JsonElement source, LuaTable target)
    {
        foreach (var member in source.EnumerateObject())
            target[member.Name] = ReadValue(member.Value, target[member.Name] as LuaTable);
        return target;
    }

    private static object? ReadValue(JsonElement value, LuaTable? defaults = null)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object: return Merge(value, defaults ?? new LuaTable());
            case JsonValueKind.Array:
                var items = new LuaTable();
                foreach (var element in value.EnumerateArray())
                    items.ArrayList.Add(ReadValue(element));
                return items;
            case JsonValueKind.String: return value.GetString();
            case JsonValueKind.Number when value.TryGetInt64(out var number): return number;
            case JsonValueKind.Number: return value.GetDouble();
            case JsonValueKind.Null: return null;
            default: return value.GetBoolean();
        }
    }
}
