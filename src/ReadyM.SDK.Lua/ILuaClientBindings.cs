namespace ReadyM.SDK.Lua;

/// <summary>Game-specific declarations available while a client script initializes.</summary>
internal interface ILuaClientBindings
{
    void Install(LuaMod mod);
}
