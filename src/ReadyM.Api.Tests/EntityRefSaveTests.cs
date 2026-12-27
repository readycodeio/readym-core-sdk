using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Components;
using ReadyM.Api.ECS.Values;
using ReadyM.Api.Saves;

namespace ReadyM.Api.Tests;

/// <summary>A stored entity is saved as its persistent id, and what cannot be saved or found is reported and is none.</summary>
public class EntityRefSaveTests
{
    private readonly EntityStore _world = new();
    private readonly PersistentEntityMap _loaded = new();
    private readonly Collector _diagnostics = new();
    private readonly Layers _layers = new();

    private SaveSerializationContext Context => new()
    {
        World = _world,
        Loaded = _loaded,
        Partition = SavePartition.Global,
        Partitions = _layers,
        Diagnostics = _diagnostics,
    };

    private Entity Saved(PersistentId id) => _world.CreateEntity(new PersistentIdComponent { Id = id });

    private string Write(RawEntity entity)
    {
        var value = new SavedString();
        entity.WriteSave(value, Context);
        return value.Text;
    }

    private RawEntity Read(PersistentId id)
    {
        // Starts as another entity, which a read of none must clear
        var entity = _world.CreateEntity().RawEntity;
        entity.ReadSave(new SavedString { Text = id.Value.ToString("N") }, Context);
        return entity;
    }

    private static string Text(PersistentId id) => id.Value.ToString("N");

    [Fact]
    public void An_entity_is_written_as_its_persistent_id()
    {
        var id = PersistentId.New();

        Assert.Equal(Text(id), Write(Saved(id).RawEntity));
        Assert.Empty(_diagnostics.Diagnostics);
    }

    [Fact]
    public void None_is_written_and_read_as_none()
    {
        Assert.Equal(Text(PersistentId.None), Write(default));
        Assert.Equal(default, Read(PersistentId.None));
        Assert.Empty(_diagnostics.Diagnostics);
    }

    [Fact]
    public void A_deleted_entity_is_written_as_none_even_when_its_id_is_in_use_again()
    {
        var entity = Saved(PersistentId.New());
        var stored = entity.RawEntity;
        entity.DeleteEntity();
        Assert.Equal(Text(PersistentId.None), Write(stored));

        Assert.Equal(stored.Id, Saved(PersistentId.New()).Id);
        Assert.Equal(Text(PersistentId.None), Write(stored));
        Assert.Empty(_diagnostics.Diagnostics);
    }

    [Fact]
    public void An_entity_that_is_not_saved_is_reported_and_written_as_none()
    {
        Assert.Equal(Text(PersistentId.None), Write(_world.CreateEntity().RawEntity));
        Assert.Equal(SaveDiagnosticCode.DroppedNonPersistedReference, Assert.Single(_diagnostics.Diagnostics).Code);
    }

    [Fact]
    public void An_entity_in_a_partition_this_one_may_not_name_is_reported_and_written_as_none()
    {
        _layers.Partition = SavePartition.ForPlayer(default);

        Assert.Equal(Text(PersistentId.None), Write(Saved(PersistentId.New()).RawEntity));
        Assert.Equal(SaveDiagnosticCode.DroppedCrossLayerReference, Assert.Single(_diagnostics.Diagnostics).Code);
    }

    [Fact]
    public void An_entity_written_in_a_save_of_no_entities_throws()
        => Assert.Throws<InvalidOperationException>(() => Saved(PersistentId.New()).RawEntity.WriteSave(new SavedString(), new SaveSerializationContext()));

    [Fact]
    public void An_entity_is_read_from_this_load_first_and_from_the_world_otherwise()
    {
        var id = PersistentId.New();
        var inWorld = Saved(id);
        Assert.Equal(inWorld.RawEntity, Read(id));

        var loaded = _world.CreateEntity();
        _loaded.Add(id, loaded);
        Assert.Equal(loaded.RawEntity, Read(id));
        Assert.Empty(_diagnostics.Diagnostics);
    }

    [Fact]
    public void An_entity_that_is_not_found_is_reported_and_read_as_none()
    {
        var id = PersistentId.New();

        Assert.Equal(default, Read(id));

        var diagnostic = Assert.Single(_diagnostics.Diagnostics);
        Assert.Equal((SaveDiagnosticCode.UnresolvedEntityReference, id), (diagnostic.Code, diagnostic.PersistentId));
    }

    private sealed class Layers : ISavePartitionResolver
    {
        public SavePartition Partition { get; set; } = SavePartition.Global;

        public SavePartition? Resolve(Entity entity, ISaveDiagnosticCollector? diagnostics = null) => Partition;
    }

    private sealed class Collector : ISaveDiagnosticCollector
    {
        private readonly List<SaveDiagnostic> _reported = [];

        public void Report(SaveDiagnostic diagnostic) => _reported.Add(diagnostic);

        public IReadOnlyList<SaveDiagnostic> Diagnostics => _reported;
    }

    /// <summary>A save of one string, which is all a persistent id takes.</summary>
    private sealed class SavedString : ISaveWriter, ISaveReader
    {
        public string Text { get; set; } = "";

        public void Write(string value) => Text = value;
        public string ReadString() => Text;

        public void BeginObject() => throw new NotSupportedException();
        public bool TryBeginObject() => throw new NotSupportedException();
        public void EndObject() => throw new NotSupportedException();
        public void BeginArray() => throw new NotSupportedException();
        public void BeginArray(int count) => throw new NotSupportedException();
        public bool HasMoreElements() => throw new NotSupportedException();
        public void EndArray() => throw new NotSupportedException();
        public void Name(string name) => throw new NotSupportedException();
        public bool TryName(string name) => throw new NotSupportedException();
        public void Write(bool value) => throw new NotSupportedException();
        public void Write(byte value) => throw new NotSupportedException();
        public void Write(sbyte value) => throw new NotSupportedException();
        public void Write(short value) => throw new NotSupportedException();
        public void Write(ushort value) => throw new NotSupportedException();
        public void Write(int value) => throw new NotSupportedException();
        public void Write(uint value) => throw new NotSupportedException();
        public void Write(long value) => throw new NotSupportedException();
        public void Write(ulong value) => throw new NotSupportedException();
        public void Write(float value) => throw new NotSupportedException();
        public void Write(double value) => throw new NotSupportedException();
        public void Write(char value) => throw new NotSupportedException();
        public bool ReadBool() => throw new NotSupportedException();
        public byte ReadByte() => throw new NotSupportedException();
        public sbyte ReadSByte() => throw new NotSupportedException();
        public short ReadShort() => throw new NotSupportedException();
        public ushort ReadUShort() => throw new NotSupportedException();
        public int ReadInt() => throw new NotSupportedException();
        public uint ReadUInt() => throw new NotSupportedException();
        public long ReadLong() => throw new NotSupportedException();
        public ulong ReadULong() => throw new NotSupportedException();
        public float ReadFloat() => throw new NotSupportedException();
        public double ReadDouble() => throw new NotSupportedException();
        public char ReadChar() => throw new NotSupportedException();
    }
}
