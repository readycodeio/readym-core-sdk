using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Names each of a shape's values without exposing the component holding it, so an assembly that
/// cannot see the component can still say which value it means.
/// </summary>
internal static class ValuesEmitter
{
    public const string ClassName = "Field";

    public static void Emit(StringBuilder sb, DeclarationModel model)
    {
        // Only a replicated component carries the field table these are built from.
        if (!model.IsReplicated || !model.HasOwnComponent)
            return;

        var exposed = model.Accessors.Where(accessor => accessor.IsExposed && !accessor.IsNativeContainer).ToList();

        // A collection is kept out of reach, and named here all the same: the token is the only way
        // to it, which is the point of keeping it out of reach in the first place.
        var collections = CollectionAccessEmitter.Of(model).ToList();

        if (exposed.Count == 0 && collections.Count == 0)
            return;

        var component = model.QualifiedComponent;

        sb.AppendLine($$"""

    /// <summary>Tokens naming each of {{model.Name}}'s values, for mappings and overrides.</summary>
    public static class {{ClassName}}
    {

        /// <summary>Every value at once, for a correspondence that cannot be split.</summary>
        public static {{ArchetypeNames.ShapeToken}}<{{model.QualifiedName}}> All { get; }
            = {{ArchetypeNames.ShapeToken}}.Of<{{model.QualifiedName}}, {{component}}>();
""");

        foreach (var accessor in exposed)
        {
            // The value the component is indexed by writes back through the index. A second [Index] is an error
            // (ShapeAttributeRules), and only the first is the index.
            var of = ReferenceEquals(accessor, model.IndexAccessor) ? "OfIndexed" : "Of";

            sb.AppendLine($$"""

        /// <summary>Names {{model.Name}}.{{accessor.Name}}.</summary>
        public static {{ArchetypeNames.Value}}<{{model.QualifiedName}}, {{accessor.Type}}> {{accessor.Name}} { get; }
            = {{ArchetypeNames.Value}}.{{of}}<{{model.QualifiedName}}, {{component}}, {{accessor.Type}}>(
                {{component}}.Fields.{{accessor.FieldEntry}});
""");
        }

        foreach (var (collection, held, _) in collections)
        {
            if (held is null)
                continue;

            var access = CollectionAccessEmitter.QualifiedNameOf(model, collection);

            sb.AppendLine($$"""

        /// <summary>Names {{model.Name}}'s {{collection}} collection.</summary>
        public static {{ArchetypeNames.Collection}}<{{model.QualifiedName}}, {{access}}> {{collection}} { get; }
            = {{ArchetypeNames.Collection}}.Of<{{model.QualifiedName}}, {{component}}, {{held}}, {{access}}>(
                {{component}}.Fields.{{collection}},
                static (in {{ArchetypeNames.EntityHandle}} handle) => new {{access}}(in handle));
""");
        }

        sb.AppendLine("""
    }
""");
    }
}
