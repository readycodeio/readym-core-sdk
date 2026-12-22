using System.Text;

namespace ReadyM.Abi.LuaContracts;

/// <summary>The mechanical name projection: C# PascalCase to Lua snake_case, and an interface's module name.</summary>
internal static class Names
{
    public static string Lua(string name) => LuaKeywords.Escape(Snake(name));

    public static string Snake(string name)
    {
        name = name.Replace("ReadyM", "Readym");
        var sb = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c))
            {
                var afterLowerOrDigit = i > 0 && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]));
                var endsAcronym = i > 0 && char.IsUpper(name[i - 1]) && i + 1 < name.Length && char.IsLower(name[i + 1]);
                if (afterLowerOrDigit || endsAcronym)
                    sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>ILog to log, INetworkTime to network_time.</summary>
    public static string Module(string interfaceName) => Lua(WithoutI(interfaceName));

    /// <summary>INetworkTime to networkTime, for a parameter name.</summary>
    public static string Camel(string interfaceName)
    {
        var name = WithoutI(interfaceName);
        return char.ToLowerInvariant(name[0]) + name.Substring(1);
    }

    private static string WithoutI(string name) =>
        name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]) ? name.Substring(1) : name;
}
