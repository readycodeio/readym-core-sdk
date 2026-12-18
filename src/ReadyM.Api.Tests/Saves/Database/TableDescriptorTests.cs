using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Tests.Saves.Database;

public sealed class TableDescriptorTests
{
    private static readonly ColumnDescriptor Id = new("id", SaveColumnType.Int64, nullable: false);
    private static readonly ColumnDescriptor Health = new("health", SaveColumnType.Float32, nullable: false);

    [Theory]
    [InlineData("")]
    [InlineData("Upper")]
    [InlineData("a b")]
    [InlineData("a\"b")]
    [InlineData("a-b")]
    public void Constructor_RejectsAnInvalidName(string name)
    {
        var table = Assert.Throws<ArgumentException>(() => new TableDescriptor(name, [Id], [Health]));
        Assert.Contains($"'{name}'", table.Message);

        var column = Assert.Throws<ArgumentException>(
            () => new TableDescriptor("c_health", [Id], [new ColumnDescriptor(name, SaveColumnType.Float32, false)]));
        Assert.Contains($"'{name}'", column.Message);
    }

    [Fact]
    public void Constructor_RejectsANameOver63Characters()
    {
        var at63 = new string('a', 63);
        var over = new string('a', 64);
        Assert.Equal(at63, new TableDescriptor(at63, [new ColumnDescriptor(at63, SaveColumnType.Int64, false)], []).Name);

        var table = Assert.Throws<ArgumentException>(() => new TableDescriptor(over, [Id], []));
        Assert.Contains("64 characters", table.Message);
        var column = Assert.Throws<ArgumentException>(
            () => new TableDescriptor("c_health", [new ColumnDescriptor(over, SaveColumnType.Int64, false)], []));
        Assert.Contains("64 characters", column.Message);
    }

    [Fact]
    public void Constructor_RejectsADefaultColumn()
    {
        var error = Assert.Throws<ArgumentException>(() => new TableDescriptor("c_health", [Id], [default]));
        Assert.Contains("column 1", error.Message);
    }

    [Fact]
    public void Constructor_RejectsAnUndefinedType()
    {
        var error = Assert.Throws<ArgumentException>(
            () => new TableDescriptor("c_health", [Id], [new ColumnDescriptor("health", default, false)]));
        Assert.Contains("'health'", error.Message);
        Assert.Contains("undefined type 0", error.Message);
    }

    [Fact]
    public void Constructor_RejectsANullableKey()
    {
        var key = new ColumnDescriptor("entity_id", SaveColumnType.Int64, nullable: true);

        var error = Assert.Throws<ArgumentException>(() => new TableDescriptor("c_health", [key], [Health]));
        Assert.Contains("'entity_id'", error.Message);
        Assert.Contains("nullable", error.Message);
    }

    [Fact]
    public void Constructor_RejectsAnEmptyKey()
    {
        var error = Assert.Throws<ArgumentException>(() => new TableDescriptor("c_health", [], [Health]));
        Assert.Contains("'c_health'", error.Message);
        Assert.Contains("no key", error.Message);
    }

    [Fact]
    public void Constructor_RejectsADuplicateColumn()
    {
        var keyAgain = new ColumnDescriptor("id", SaveColumnType.Int32, nullable: false);

        var betweenKeyAndValues = Assert.Throws<ArgumentException>(() => new TableDescriptor("c_health", [Id], [keyAgain]));
        Assert.Contains("'id'", betweenKeyAndValues.Message);

        var amongValues = Assert.Throws<ArgumentException>(() => new TableDescriptor("c_health", [Id], [Health, Health]));
        Assert.Contains("'health'", amongValues.Message);
    }

    [Fact]
    public void Columns_AreKeyThenValues()
    {
        var layer = new ColumnDescriptor("layer", SaveColumnType.Int32, nullable: false);
        var owner = new ColumnDescriptor("owner", SaveColumnType.Guid, nullable: true);

        var table = new TableDescriptor("c_two_keys", [Id, layer], [Health, owner]);

        Assert.Equal("c_two_keys", table.Name);
        Assert.Equal(2, table.KeyCount);
        Assert.Equal(["id", "layer", "health", "owner"], table.Columns.Select(c => c.Name));
        Assert.Equal([SaveColumnType.Int64, SaveColumnType.Int32, SaveColumnType.Float32, SaveColumnType.Guid],
            table.Columns.Select(c => c.Type));
        Assert.Equal([false, false, false, true], table.Columns.Select(c => c.Nullable));
    }

    [Fact]
    public void Constructor_CopiesTheArrays()
    {
        var values = new[] { Health };
        var table = new TableDescriptor("c_health", [Id], values);

        values[0] = new ColumnDescriptor("changed", SaveColumnType.Text, nullable: false);

        Assert.Equal("health", table.Columns[1].Name);
    }
}
