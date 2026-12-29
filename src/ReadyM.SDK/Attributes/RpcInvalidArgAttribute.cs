using Microsoft.Extensions.Logging;

namespace ReadyM.SDK.Attributes;

/// <summary>
/// What an RPC does when an entity it names is not here, or is not of the parameter's archetype or mixin. Put it on that
/// parameter of the contract. Without it the handler runs and gets the default value.
/// </summary>
/// <param name="mode">What happens to the call.</param>
/// <param name="level">The level <see cref="RpcArgMode.Report"/> logs at.</param>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class RpcInvalidArgAttribute(RpcArgMode mode, LogLevel level = LogLevel.Warning) : Attribute
{
    /// <summary>What happens to the call.</summary>
    public RpcArgMode Mode { get; } = mode;

    /// <summary>The level <see cref="RpcArgMode.Report"/> logs at.</summary>
    public LogLevel Level { get; } = level;
}

/// <summary>What an RPC does with an entity argument that is not valid on this end.</summary>
public enum RpcArgMode
{
    /// <summary>The same as <see cref="InvalidAsDefault"/>.</summary>
    Default = InvalidAsDefault,

    /// <summary>
    /// The handler runs. The argument is the default value, whose <c>IsValid</c> is false, or null for a nullable parameter.
    /// </summary>
    InvalidAsDefault = 0,

    /// <summary>The handler does not run.</summary>
    Skip = 1,

    /// <summary>The handler does not run, and the handler, the parameter and the entity are logged.</summary>
    Report = 2,
}
