#if !RM_GENERATOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// The one author of every <c>v1-schema.json</c>: an SDK 1.0 assembly's shapes and mixins as SDK 2.0 mods are to see
/// them, each placed in the component the server stores it in. The host's own shapes are written by it under
/// <c>ReadyM</c>, a game SDK's under that SDK's prefix. The names it gives are fixed for good: a shape keeps them when
/// it becomes an SDK 2.0 shape, so a mod built against the file meets the same shape.
/// </summary>
public static class V1SchemaWriter
{
    public const string FileName = "v1-schema.json";
    private const string Attributes = "ReadyM.SDK.Attributes.";
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>
    /// The schema, and each thing left out of it with why: a declaration, an include, or one field.
    /// <paramref name="core"/> is the host's own schema, when this one is written for a game: what the host declares is
    /// named as the host names it, and not declared again. Without it the schema written is the host's.
    /// </summary>
    /// <paramref name="offsetOf"/> and <paramref name="sizeOf"/> measure a type as the runtime lays it out: a value of
    /// several parts is a struct of the schema only where the one layout rule agrees with them.
    public static (SchemaSet Schema, IReadOnlyList<string> LeftOut) Read(
        string prefix, SchemaSet? core, Func<Type, FieldInfo, int> offsetOf, Func<Type, int> sizeOf, params Assembly[] sdk)
    {
        var writer = new Writer(prefix, core, offsetOf, sizeOf);
        return (writer.Read(sdk), writer.LeftOut);
    }

    private sealed class Writer(string prefix, SchemaSet? core, Func<Type, FieldInfo, int> offsetOf, Func<Type, int> sizeOf)
    {
        public readonly List<string> LeftOut = [];
        private readonly Dictionary<Type, StructSchema?> _structs = [];
        private HashSet<string> _shapeNames = [];

        public SchemaSet Read(Assembly[] sdk)
        {
            var declared = sdk.SelectMany(a => a.GetTypes())
                .Where(t => t.IsValueType && (Has(t, "ArchetypeAttribute") || Has(t, "ArchetypeMixinAttribute")))
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .ToList();
            _shapeNames = [.. declared.Where(t => Has(t, "ArchetypeAttribute")).Select(t => t.Name)];

            // A mixin is in the schema when the server stores it: one held in the 1.0 mods' own runtime has no place to read
            var mixins = new List<MixinSchema>();
            var extends = new List<ExtendSchema>();
            foreach (var type in declared.Where(t => Has(t, "ArchetypeMixinAttribute")))
            {
                if (ComponentOf(type) is not { } component)
                {
                    LeftOut.Add($"{NameOf(type)}: the server stores no component for it");
                    continue;
                }

                mixins.Add(new MixinSchema(NameOf(type), Fields(type, component, mustPlaceAll: true), 0) { Stored = component.FullName });

                // What it extends holds it, as an SDK 2.0 mod's extension is held
                foreach (var extend in type.GetCustomAttributesData().Where(a => a.AttributeType.FullName == Attributes + "ExtendsAttribute"))
                {
                    var given = extend.ConstructorArguments.Count > 1 ? extend.ConstructorArguments[1].Value as string ?? "" : "";
                    extends.Add(new ExtendSchema(NameOf((Type)extend.ConstructorArguments[0].Value!), NameOf(type), 0, Names.Snake(given)));
                }
            }

            var shapes = new List<ShapeSchema>();
            foreach (var type in declared.Where(t => Has(t, "ArchetypeAttribute")))
            {
                var component = ComponentOf(type);
                var includes = new List<IncludeSchema>();
                foreach (var include in type.GetCustomAttributesData().Where(a => a.AttributeType.FullName == Attributes + "IncludeAttribute"))
                {
                    var mixin = NameOf((Type)include.ConstructorArguments[0].Value!);
                    var given = include.ConstructorArguments.Count > 1 ? include.ConstructorArguments[1].Value as string ?? "" : "";
                    if (mixins.Any(m => m.Name == mixin))
                        includes.Add(new IncludeSchema(mixin, Names.Snake(given)));
                    else
                        LeftOut.Add($"{NameOf(type)}: its include of {mixin}, which is left out");
                }

                var built = type.GetCustomAttributesData().FirstOrDefault(a => a.AttributeType.FullName == Attributes + "IncludeArchetypeAttribute")?.ConstructorArguments[0].Value as Type;
                shapes.Add(new ShapeSchema(NameOf(type), component is null ? [] : Fields(type, component, mustPlaceAll: false), 0)
                {
                    Includes = includes,
                    Base = built is null ? null : NameOf(built),
                    Stored = component?.FullName ?? "",
                });
            }

            var structs = _structs.Values.Where(s => s is not null).Select(s => s!).OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
            var twice = mixins.Select(m => m.Name).Concat(shapes.Select(s => s.Name)).Concat(structs.Select(s => s.Name)).GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            if (twice.Count > 0)
                throw new InvalidOperationException($"Two declarations would be named {string.Join(", ", twice)}");

            return new SchemaSet(shapes, structs, []) { Mixins = mixins, Extends = Fitted(extends, new SchemaSet(shapes, structs, []) { Mixins = mixins, Core = core is null }), Core = core is null };
        }

        // In the SDK before, what extends a shape is held by it and shows nothing on it, so two may use one name. Here an
        // extension shows: one whose field the shape shows already is given its mixin's name as its prefix
        private List<ExtendSchema> Fitted(List<ExtendSchema> extends, SchemaSet without)
        {
            var types = SchemaTypes.Resolve(core is null ? [without] : [core, without], out _);
            var shown = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var fitted = new List<ExtendSchema>();
            foreach (var extend in extends)
            {
                if (types.Shape(extend.Shape) is not { } shape || types.Mixin(extend.Mixin) is not { } mixin)
                {
                    LeftOut.Add($"{extend.Mixin}: its extension of {extend.Shape}, which is not in the schema");
                    continue;
                }

                if (!shown.TryGetValue(shape.Name, out var names))
                    shown[shape.Name] = names = new HashSet<string>(ShapeLayout.ComponentsOf(shape, types).SelectMany(c => c.ShownAs), StringComparer.Ordinal);

                var as_ = extend;
                if (mixin.Fields.Any(f => names.Contains(SchemaTypes.Shown(new IncludeSchema(mixin.Name, as_.Prefix), f))))
                    as_ = extend with { Prefix = Names.Snake(mixin.Name.Substring(mixin.Name.LastIndexOf('.') + 1)) };

                foreach (var field in mixin.Fields)
                    names.Add(SchemaTypes.Shown(new IncludeSchema(mixin.Name, as_.Prefix), field));
                fitted.Add(as_);
            }

            return fitted;
        }

        // The struct with the structs found so far, which it may hold, as a schema to lay it out in
        private SchemaSet Declared(StructSchema made) =>
            new([], [.. _structs.Values.Where(s => s is not null).Select(s => s!), made], []) { Core = core is null };

        // <prefix>.<Name>, a trailing "Mixin" dropped: RefIdMixin is Oblivion.RefId. It is kept where the SDK has a shape of
        // the shorter name, which is what the suffix was there to tell apart: ItemValuesMixin beside the shape ItemValues.
        // A shape or a mixin the host declares is named as the host names it
        private string NameOf(Type type)
        {
            var name = type.Name.EndsWith("Mixin", StringComparison.Ordinal) && !_shapeNames.Contains(type.Name.Substring(0, type.Name.Length - 5))
                ? type.Name.Substring(0, type.Name.Length - 5)
                : type.Name;
            var hosts = CoreSchema.Prefix + name;
            return core is not null && (core.Shapes.Any(s => s.Name == hosts) || core.Mixins.Any(m => m.Name == hosts)) ? hosts : prefix + "." + name;
        }

        private static bool Has(Type type, string attribute) => type.GetCustomAttributesData().Any(a => a.AttributeType.FullName == Attributes + attribute);

        private static Type? ComponentOf(Type type) =>
            type.GetCustomAttributesData().FirstOrDefault(a => a.AttributeType.FullName == Attributes + "ExplicitComponentAttribute")?.ConstructorArguments[0].Value as Type;

        // Each member the author declared, placed in the component: the field [ExplicitMember] names, or the member's own
        // name with a leading underscore. A mixin's members must all be placed; a shape also carries the members of what it
        // includes, which are placed in their own mixins
        private List<ShapeField> Fields(Type type, Type component, bool mustPlaceAll)
        {
            var fields = new List<ShapeField>();
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(p => p.GetMethod is not null && p.SetMethod is { IsPublic: true }))
            {
                var member = property.GetCustomAttributesData().FirstOrDefault(a => a.AttributeType.FullName == Attributes + "ExplicitMemberAttribute")?.ConstructorArguments[0].Value as string ?? property.Name;
                var stored = component.GetField("_" + char.ToLowerInvariant(member[0]) + member.Substring(1), Any) ?? component.GetField(member, Any);
                if (stored is null)
                {
                    if (mustPlaceAll)
                        throw new InvalidOperationException($"{NameOf(type)}.{property.Name} has no field in {component.FullName}: the tool cannot place it");
                    continue;
                }

                if (KindOf(stored.FieldType, stored.Name, out var path, out var bias, out var why) is var (kind, named))
                {
                    // A member that is a bool is a bool, though its component keeps it as a byte
                    if (property.PropertyType == typeof(bool) && kind == ShapeKind.U8)
                        kind = ShapeKind.Bool;
                    fields.Add(new ShapeField(Names.Snake(property.Name), kind, named) { Stored = path, Bias = bias });
                }
                else
                    LeftOut.Add($"{NameOf(type)}.{Names.Snake(property.Name)}: {why}");
            }

            return fields;
        }

        // What the schema can say of a stored value: a number or a bool as it is, an enum as its number, the core's vectors,
        // an inline string, a value that wraps one value, or shows one, as that value, reached by a longer path, and a
        // value of several parts, each of them one of these, as a bridged struct
        private (ShapeKind Kind, string? Named)? KindOf(Type type, string at, out string path, out int bias, out string? why)
        {
            path = at;
            why = null;
            bias = 0;
            if (type.IsEnum)
                type = Enum.GetUnderlyingType(type);

            if (type.IsPrimitive)
            {
                ShapeKind? kind = Type.GetTypeCode(type) switch
                {
                    TypeCode.Boolean => ShapeKind.Bool,
                    TypeCode.SByte => ShapeKind.I8,
                    TypeCode.Byte => ShapeKind.U8,
                    TypeCode.Int16 => ShapeKind.I16,
                    TypeCode.UInt16 => ShapeKind.U16,
                    TypeCode.Int32 => ShapeKind.I32,
                    TypeCode.UInt32 => ShapeKind.U32,
                    TypeCode.Int64 => ShapeKind.I64,
                    TypeCode.UInt64 => ShapeKind.U64,
                    TypeCode.Single => ShapeKind.F32,
                    TypeCode.Double => ShapeKind.F64,
                    _ => null,
                };
                if (kind is null)
                    why = $"a {type.Name}, which the schema has no kind for";
                return kind is null ? null : (kind.Value, null);
            }

            switch (type.FullName)
            {
                case "System.Numerics.Vector2": return (ShapeKind.Named, CoreSchema.Vector2);
                case "System.Numerics.Vector3": return (ShapeKind.Named, CoreSchema.Vector3);
                case "System.Numerics.Quaternion": return (ShapeKind.Named, CoreSchema.Quaternion);
            }

            // Text lying inline is its own kind, of the size it takes
            if (type.Name == "NativeString256")
                return (ShapeKind.Str256, null);
            if (type.Name == "NativeString64")
                return (ShapeKind.Str64, null);

            var held = type.IsValueType ? type.GetFields(Any) : [];
            if (held.Length == 1)
            {
                var inner = KindOf(held[0].FieldType, at + "." + held[0].Name, out path, out bias, out why);

                // A number its type keeps shifted, told by a constant named Offset in that type, is the stored number less it
                if (inner is not null && type.GetField("Offset", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) is { IsLiteral: true } shift
                    && shift.GetRawConstantValue() is int by)
                    bias += by;
                return inner;
            }

            // A value with one public part beside parts of its own keeping is that part to a mod: a form id that also
            // carries the network identity it was resolved to is a form id
            if (held.Count(f => f.IsPublic) == 1)
            {
                var open = held.Single(f => f.IsPublic);
                return KindOf(open.FieldType, at + "." + open.Name, out path, out bias, out why);
            }

            if (held.Length > 1 && StructOf(type) is { } bridged)
                return (ShapeKind.Named, bridged.Name);

            why = type.IsValueType ? $"a {type.Name}, which holds {held.Length} values the one layout rule does not lay out as the type does, or not all something the schema can say" : $"a {type.Name}, which is no value";
            return null;
        }

        // A value of several parts as a struct of the schema: its parts in the type's order, each a kind the schema has.
        // Only where the one layout rule puts every part where the type has it, and gives the type's size: a struct is
        // its bytes, the same in a component and in a call. Null otherwise. One the host declares is named as the host
        // names it, and not declared here
        private StructSchema? StructOf(Type type)
        {
            if (core?.Structs.FirstOrDefault(s => s.Name == CoreSchema.Prefix + type.Name) is { } hosts && type.Namespace?.StartsWith("ReadyM.", StringComparison.Ordinal) == true)
                return hosts;

            if (_structs.TryGetValue(type, out var known))
                return known;

            _structs[type] = null;   // a value that holds itself is no struct
            var parts = new List<ShapeField>();
            var places = new List<int>();
            foreach (var part in type.GetFields(Any).OrderBy(p => offsetOf(type, p)))
            {
                if (KindOf(part.FieldType, part.Name, out var path, out var bias, out _) is not var (kind, named))
                    return null;

                // Where the value is: the part's place, and the place in it of what the part wraps
                var at = 0;
                var holder = type;
                foreach (var step in path.Split('.'))
                {
                    var stepped = holder.GetField(step, Any)!;
                    at += offsetOf(holder, stepped);
                    holder = stepped.FieldType;
                }

                places.Add(at);
                parts.Add(new ShapeField(Names.Snake(char.ToUpperInvariant(part.Name.TrimStart('_')[0]) + part.Name.TrimStart('_').Substring(1)), kind, named) { Bias = bias });
            }

            var made = new StructSchema(prefix + "." + type.Name, parts, 0);
            var types = SchemaTypes.Resolve(core is null ? [Declared(made)] : [core, Declared(made)], out var problems);
            if (problems.Count > 0 || ShapeLayout.Of(parts, types, out var offsets, out _) != sizeOf(type) || !offsets.SequenceEqual(places))
                return null;

            return _structs[type] = made;
        }
    }
}
#endif
