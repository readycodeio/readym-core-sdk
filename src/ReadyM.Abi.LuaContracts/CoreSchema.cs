using System.Collections.Generic;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// What the core declares for every mod, so that two mods' positions are one type: vectors and a quaternion of 32-bit
/// floats. Each language maps them to a type of its own. No mod may declare a name under <c>ReadyM</c>.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
static class CoreSchema
{
    public const string Prefix = "ReadyM.";
    public const string Vector2 = "ReadyM.Vector2";
    public const string Vector3 = "ReadyM.Vector3";
    public const string Quaternion = "ReadyM.Quaternion";

    public static readonly SchemaSet Types = new([],
        [
            new StructSchema(Vector2, Floats("x", "y"), 0),
            new StructSchema(Vector3, Floats("x", "y", "z"), 0),
            new StructSchema(Quaternion, Floats("x", "y", "z", "w"), 0),
        ],
        []);

    public static bool Declares(string name) => name is Vector2 or Vector3 or Quaternion;

    private static List<ShapeField> Floats(params string[] names)
    {
        var fields = new List<ShapeField>();
        foreach (var name in names)
            fields.Add(new ShapeField(name, ShapeKind.F32));
        return fields;
    }
}
