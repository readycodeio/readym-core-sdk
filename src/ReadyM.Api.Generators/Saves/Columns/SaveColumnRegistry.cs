using ReadyM.Api.Generators.Derive;

namespace ReadyM.Api.Generators.Saves.Columns;

/// <summary>
/// The field-to-column table of the database saves: the first mapping that supports a field's type stores it. A type
/// no mapping supports is an error, never a guess.
/// </summary>
internal static class SaveColumnRegistry
{
    /// <summary>Why a field of a type no mapping supports has no column, as the end of a DSC002 message.</summary>
    public const string NoMappingReason =
        "no column stores it; give the type its own save code (ISaveSerializable) or mark the field [SaveIgnore]";

    // Order matters: a scalar is never JSON, and [SaveColumn] wins over the type's own JSON.
    private static readonly ISaveColumnMappingImpl[] Mappings =
    [
        new ScalarColumnImpl(),
        new NativeStringColumnImpl(),
        new VectorColumnImpl(),
        new EntityRefColumnImpl(),
        new DeclaredColumnImpl(),
        new OwnSaveCodeJsonColumnImpl(),
        new CollectionJsonColumnImpl(),
    ];

    public static readonly DeriveTypeSupportVisitorBase<ISaveColumnMappingImpl> Visitor = new(Mappings, null);
}
