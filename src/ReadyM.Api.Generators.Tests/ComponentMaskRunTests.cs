using Xunit;

namespace ReadyM.Api.Generators.Tests;

/// <summary>What a networked component keeps beside its values, run: which fields changed, which the game wrote, and taking over another's values.</summary>
public sealed class ComponentMaskRunTests(ITestOutputHelper output)
{
    [Fact]
    public void Masks_follow_the_writes_and_Assign_takes_every_value()
    {
        var said = GeneratedMod.Build(output, """
            using System.Collections.Generic;
            using Friflo.Engine.ECS;
            using ReadyM.Api.Multiplayer.Generators;
            namespace Mod;

            [DeriveINetworkedComponent]
            public partial struct Held : IComponent
            {
                private int _gold;
                private float _speed;
                private string _name;
                public string All => $"{_gold} {_speed} {_name}";
                public void SpeedFromApi(float value) => Speed_SetFromApi(value, 0);
                public string Masks => $"dirty {_dirtyMask} api {_apiMask}";
            }

            public static class Test
            {
                public static string[] Run()
                {
                    var said = new List<string>();
                    var held = new Held();
                    held.Gold = 1; said.Add(held.Masks);
                    held.Speed = 2; said.Add(held.Masks);
                    held.ClearDirty(1); said.Add(held.Masks);
                    held.ClearDirty(); said.Add(held.Masks + " " + held.IsDirty);
                    held.Gold = 1; said.Add(held.Masks);
                    held.SpeedFromApi(3); said.Add(held.Masks + " " + held.ChangedFromApi);
                    held.Name = "one"; held.MarkChangedFromApi(); said.Add(held.Masks);
                    held.ClearApiFlag(1); said.Add(held.Masks);
                    held.ClearApiFlag(); said.Add(held.Masks + " " + held.ChangedFromApi);
                    held.MarkAllChangedFromApi(); said.Add(held.Masks);
                    var other = new Held();
                    other.Gold = 9; other.Speed = 8; other.Name = "seven";
                    held.Assign(in other); said.Add(held.All);
                    return said.ToArray();
                }
            }
            """, name: GeneratedMod.SdkInternals).RunTest();

        Assert.Equal(
        [
            "dirty 1 api 0",
            "dirty 3 api 0",
            "dirty 1 api 0",
            "dirty 0 api 0 False",
            "dirty 0 api 0",
            "dirty 2 api 2 True",
            "dirty 6 api 6",
            "dirty 6 api 4",
            "dirty 6 api 0 False",
            "dirty 6 api 7",
            "9 8 seven",
        ], said);
    }
}
