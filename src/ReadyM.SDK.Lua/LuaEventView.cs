using System.Reflection;
using Neo.IronLua;

namespace ReadyM.SDK.Lua;

/// <summary>A filter edits one box. Only a successful callback commits its edits.</summary>
internal sealed class LuaEventView<T>(LuaBindings bindings, T value) : LuaTable, IDisposable where T : struct
{
    private readonly object _box = value;
    private bool _closed;
    internal T Result => (T)_box;

    protected override object? OnIndex(object key) => bindings.Members(typeof(T)).Get(_box, (string)key);

    protected override bool OnNewIndex(object key, object value)
    {
        if (_closed)
            throw new InvalidOperationException("The event filter has returned");
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        var member = (MemberInfo?)typeof(T).GetProperty((string)key, flags) ?? typeof(T).GetField((string)key, flags);
        if (member is not (PropertyInfo { SetMethod.IsPublic: true } or FieldInfo { IsInitOnly: false }))
            throw new ArgumentException($"{typeof(T).Name} has no writable member {key}");
        bindings.Set(_box, member, value);
        return true;
    }

    public void Dispose() => _closed = true;
}
