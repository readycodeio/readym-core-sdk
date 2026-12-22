namespace ReadyM.Abi;

/// <summary>
/// The shapes, mixins, structs and enums a mod's assembly declares, as the schema's JSON. Written by the generator
/// from the mod's declarations, never by hand. The server reads it from the assembly's metadata before any mod runs,
/// and another C# mod's build reads it to get the same types.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class SdkSchemaAttribute(string json) : Attribute
{
    public string Json { get; } = json;
}
