namespace ReadyM.SDK.Attributes;

/// <summary>
/// The entry point of a mod: its loader creates it with a constructor taking nothing right after this mod's assemblies load
/// and before the next mod's do. An optional <c>private void Register(IDependencyRegistrar)</c> adds its services after
/// every mod's declarations; an optional <c>private void Init(IDependencyResolver)</c> runs after every registration and
/// before any service starts.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ModEntryAttribute : Attribute;
