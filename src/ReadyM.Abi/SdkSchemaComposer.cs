using System.Text;

namespace ReadyM.Abi;

/// <summary>
/// Several schema chunks as one: what a Lua part gets when it uses the SDK and other mods' exports. Each chunk returns
/// a table of modules; the composed chunk returns them merged, a later module of the same name replacing an earlier one.
/// </summary>
public static class SdkSchemaComposer
{
    public static string Compose(IReadOnlyList<string> chunks)
    {
        if (chunks.Count == 1)
            return chunks[0];

        var sb = new StringBuilder("local merged = {}\nfor _, part in ipairs({\n");
        foreach (var chunk in chunks)
            sb.Append("(function()\n").Append(chunk).Append("\nend)(),\n");
        sb.Append("}) do for name, module in pairs(part) do merged[name] = module end end\nreturn merged\n");
        return sb.ToString();
    }
}
