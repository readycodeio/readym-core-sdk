namespace ReadyM.SDK.Attributes;

/// <summary>What to use instead of writing this property directly. A server write warns (READYM054).</summary>
[AttributeUsage(AttributeTargets.Struct, AllowMultiple = true)]
public sealed class WriteAdviceAttribute(string property, string advice) : Attribute
{
    public string Property { get; } = property;

    public string Advice { get; } = advice;
}
