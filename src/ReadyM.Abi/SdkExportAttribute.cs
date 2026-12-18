namespace ReadyM.Abi;

/// <summary>
/// Marks an interface the host implements and every runtime reaches through invoke. The generator writes its function
/// ids, the C# proxy, the host dispatch and the Lua schema; nothing per method is written by hand.
/// </summary>
[AttributeUsage(AttributeTargets.Interface)]
public sealed class SdkExportAttribute : Attribute;
