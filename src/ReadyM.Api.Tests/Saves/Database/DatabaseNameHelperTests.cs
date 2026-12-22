using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Tests.Saves.Database;

public sealed class DatabaseNameHelperTests
{
    [Theory]
    [InlineData("LevelOffset", "level_offset")]
    [InlineData("Hp", "hp")]
    [InlineData("HpBase", "hp_base")]
    [InlineData("HTTPServer", "http_server")]
    [InlineData("SkinParam", "skin_param")]
    [InlineData("Vector3D", "vector3_d")]
    [InlineData("Position2", "position2")]
    [InlineData("readym.health", "readym_health")]
    [InlineData("bank-accounts v2", "bank_accounts_v2")]
    [InlineData("Already_Snake__Case_", "already_snake_case")]
    [InlineData("_Leading", "leading")]
    public void Column_IsTheSaveKeyInSnakeCase(string saveKey, string column)
    {
        Assert.Equal(column, DatabaseNameHelper.Column(saveKey));
    }

    [Theory]
    [InlineData("HealthComponent", "c_health_component")]
    [InlineData("SkillAttributesComponent", "c_skill_attributes_component")]
    [InlineData("Origin", "c_origin")]
    [InlineData("readym.health", "c_readym_health")]
    public void ComponentTable_IsCPrefixedSnakeCase(string saveName, string table)
    {
        Assert.Equal(table, DatabaseNameHelper.ComponentTable(saveName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("...")]
    [InlineData("ąę")]
    public void NameWithoutALetterOrDigit_Throws(string name)
    {
        var error = Assert.Throws<ArgumentException>(() => DatabaseNameHelper.Column(name));
        Assert.Equal($"Name '{name}' has no letter or digit in [A-Za-z0-9] to build a database name from.", error.Message);
    }

    [Fact]
    public void NameOf63Characters_IsKept_And64_IsShortenedToAPinnedName()
    {
        var at63 = "c_" + new string('a', 61);
        Assert.Equal(at63, DatabaseNameHelper.ComponentTable(new string('a', 61)));

        Assert.Equal("c_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa_b2e16286", DatabaseNameHelper.ComponentTable(new string('a', 62)));
        Assert.Equal(
            "very_long_component_name_that_keeps_going_past_the_pos_5c348f4e",
            DatabaseNameHelper.Column("VeryLongComponentNameThatKeepsGoingPastThePostgresLimitOf_63"));
    }

    [Fact]
    public void Shorten_KeepsUpToTheLimit_AndHashesTheWholeName()
    {
        var name = string.Concat(Enumerable.Repeat("abcdefghij", 7));

        Assert.Equal("abcdefghijabcdefghijabcdefghijabcdefghijabcdefghijabcd_09c57627", DatabaseNameHelper.Shorten(name, 63));
        Assert.Equal(63, DatabaseNameHelper.Shorten(name, 63).Length);
        Assert.Equal("abcdefghij", DatabaseNameHelper.Shorten("abcdefghij", 10));
        Assert.Equal(40, DatabaseNameHelper.Shorten(name, 40).Length);
        Assert.NotEqual(DatabaseNameHelper.Shorten(name + "x", 63), DatabaseNameHelper.Shorten(name + "y", 63));
    }

    [Fact]
    public void Shorten_BelowTheHashLength_Throws()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => DatabaseNameHelper.Shorten(new string('a', 20), 9));
        Assert.StartsWith("A name shortened to 9 characters has no room for its 9-character hash.", error.Message);
    }

    [Fact]
    public void MaxLength_IsTheTableDescriptorsLimit()
    {
        Assert.Equal(TableDescriptor.MaxNameLength, DatabaseNameHelper.MaxLength);
        Assert.Equal("entity_id", DatabaseNameHelper.EntityIdColumn);
    }
}
