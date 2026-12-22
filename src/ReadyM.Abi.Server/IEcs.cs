using ReadyM.Abi;

namespace ReadyM.Abi.Server;

/// <summary>
/// The ECS as the mod-side SDKs reach it. Internal: no mod sees it, and it may change with any update. Pointers cross
/// as 64-bit integers, and an entity as its identity's bits: id and revision.
/// </summary>
[SdkExport]
internal interface IEcs
{
    /// <summary>The host's id for the component of that full type name; -1 when it knows none.</summary>
    int ComponentId(string typeFullName);

    /// <summary>
    /// Every entity carrying all <paramref name="count"/> components whose ids <paramref name="componentIds"/> points at,
    /// one call of <paramref name="chunk"/> per archetype: a pointer to the entities' identities, how many, and a pointer
    /// to one column description per requested component. The identities are valid only during the call; a column's
    /// address until the world next changes shape.
    /// </summary>
    void Query(long componentIds, int count, Action<long, int, long> chunk);

    /// <summary>The address of the entity's component; 0 when it has none, the entity is gone, or a mod owns the component.</summary>
    long Locate(long entity, int componentId);

    /// <summary>
    /// Whether the identity still names the entity it named when it was handed out. False from the moment its delete was
    /// asked for, though the entity stays until the queries open then have closed.
    /// </summary>
    bool IsAlive(long entity);

    /// <summary>The host's id for the shape of that name, which creates take; -1 when no such shape is registered.</summary>
    int ShapeId(string name);

    /// <summary>
    /// The bytes one entity's declared component takes, which is the stride of its column; -1 when none of that name is
    /// declared. A component is a mixin, by the mixin's name, or a shape's own fields, by the shape's.
    /// </summary>
    int ShapeSize(string component);

    /// <summary>
    /// Where a declared component's field sits in it, by the field's declared name; -1 when it has no such field. A
    /// part of a bridged struct is asked for by its path, such as full_cell_id.cell_id.
    /// </summary>
    int FieldOffset(string component, string field);

    /// <summary>
    /// How a string field is stored today: 0 as the identifier of text the host keeps, 256 or 64 as text lying inline
    /// in the component, in a buffer of that size. A mod asks when it binds, and reads the form it is told.
    /// </summary>
    int StringForm(string component, string field);

    /// <summary>
    /// What the field's bytes mean, as one number: its kind, and for a struct its whole definition. A mod built against
    /// the field compares it with the number it was built with. 0 when the component has no such field.
    /// </summary>
    long FieldType(string component, string field);

    /// <summary>
    /// A new entity of the shape, its fields zero. Refused while any query is open: a create can move every column the
    /// open queries handed out.
    /// </summary>
    long Create(int shape);

    /// <summary>
    /// Deletes the entity, or, while any query is open, records that it is to be deleted when the last one closes. False
    /// when it is gone already or its delete was asked for before.
    /// </summary>
    bool Delete(long entity);

    /// <summary>A query's results are about to be walked: structural changes wait, or are refused, until EndQuery.</summary>
    void BeginQuery();

    /// <summary>The walk is over. When no query is left open, the deletes asked for meanwhile are applied.</summary>
    void EndQuery();

    /// <summary>
    /// Writes an indexed field, which is the one kind of field not written in place: the host moves the entity in the
    /// field's index. The index is named by its component and the field's offset in it; a string's key is its
    /// identifier. Refused when another entity holds the value.
    /// </summary>
    void WriteIndexed(long entity, int componentId, int offset, long key);

    /// <summary>The entity whose indexed field holds the value; 0 when none does.</summary>
    long Find(int componentId, int offset, long key);

    /// <summary>
    /// Tells the handler of every entity made that holds the component, when the mod that made it returns to the host.
    /// The result is a subscription, which <see cref="OffEntity"/> ends.
    /// </summary>
    int OnCreated(int componentId, Action<long> handler);

    /// <summary>The same for deletes: told when a delete is applied, with the entity still readable.</summary>
    int OnDeleted(int componentId, Action<long> handler);

    void OffEntity(int subscription);

    /// <summary>Every entity in the scope carrying all the components; the identities are valid only during the call.</summary>
    void QueryInScope(long scope, long componentIds, int count, Action<long, int> entities);

    /// <summary>The same narrowed to one dimension.</summary>
    void QueryInDimension(int dimension, long componentIds, int count, Action<long, int> entities);

    /// <summary>The scope an entity is in; 0 when it is in none.</summary>
    long ScopeOf(long entity);

    /// <summary>Makes an entity in a cell a resident: it stays on the server when its cell leaves memory.</summary>
    void MakeResident(long entity);

    void EndResidency(long entity);

    bool IsResident(long entity);

    /// <summary>
    /// The address of the field's write recipe, an RmWriteRecipe that stays where it is while the server runs; 0 for a
    /// field that cannot be written in place, which an SDK 2.0 mod then reads and does not write.
    /// </summary>
    long WriteRecipe(string component, string field);

    /// <summary>
    /// Writes one field of an entity by its recipe, the new value read from an address: for an entity that is not under
    /// a query's cursor, where the runtime has no row to write.
    /// </summary>
    void Write(long entity, int componentId, long recipe, long value);

    /// <summary>The identifier a string field holds for this text. The same text always gets the same identifier; 0 is the empty text.</summary>
    int Intern(string text);

    /// <summary>The text behind an identifier a string field holds.</summary>
    string TextOf(int id);
}
