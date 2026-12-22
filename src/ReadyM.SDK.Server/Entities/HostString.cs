using System.Runtime.InteropServices;

namespace ReadyM.SDK.Server.Entities;

/// <summary>
/// A string as a declared shape or struct holds it: the identifier of text the host keeps, four bytes. It converts to
/// and from <see cref="string"/> through the mod's own entities, so code reads and assigns it as a string. The same
/// text always has the same identifier, so two of these are equal exactly when their texts are.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct HostString : IEquatable<HostString>
{
    private readonly uint _id;

    private HostString(uint id) => _id = id;

    private static AbiEntityApi Api => AbiEntityApi.Current
        ?? throw new InvalidOperationException("A declared shape's string is read through the mod's IEntities, which nothing in this mod has asked for yet.");

    public override string ToString() => _id == 0 ? "" : Api.Text(_id);

    public static implicit operator string(HostString value) => value.ToString();

    public static implicit operator HostString(string? text) => string.IsNullOrEmpty(text) ? default : new HostString(Api.Intern(text));

    public bool Equals(HostString other) => _id == other._id;

    public override bool Equals(object? obj) => obj is HostString other && Equals(other);

    public override int GetHashCode() => (int)_id;

    public static bool operator ==(HostString left, HostString right) => left._id == right._id;

    public static bool operator !=(HostString left, HostString right) => left._id != right._id;
}
