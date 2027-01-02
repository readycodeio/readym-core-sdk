using Xunit;

namespace ReadyM.Api.Generators.Tests.Events;

/// <summary>The events of a mod, declared, sent and read back: what arrives is what was put in, and the contract says what the event does.</summary>
public sealed class EventRunTests(ITestOutputHelper output)
{
    private const string Events = """
        using System.Numerics;
        using LiteNetLib.Utils;
        using ReadyM.Api.Idents;
        using ReadyM.Api.Multiplayer.Generators;
        using ReadyM.Api.Multiplayer.Serialization;
        using ReadyM.SDK.Archetypes.Core;
        using ReadyM.SDK.Attributes;

        namespace Mod;

        [Archetype] public readonly partial struct Hero;

        public enum Pace : byte { Still, Slow, Fast = 200 }

        public enum Why : long { Far = 1, Huge = 1L << 40 }

        [DeriveINetworkSerializable]
        public partial struct Bag : INetworkSerializable { public int Coins; public string Label; }

        /// <summary>One member of every kind, no two of one value.</summary>
        [GameEvent(Replication.Anyone, Scope = EventScope.Server, Reject = typeof(Why))]
        public partial struct EverythingEvent
        {
            public partial Hero With { get; set; }
            [Subject] public partial Hero? Who { get; set; }
            public partial Hero? Nobody { get; set; }
            public partial bool Flag { get; set; }
            public partial byte U8 { get; set; }
            public partial sbyte I8 { get; set; }
            public partial short I16 { get; set; }
            public partial ushort U16 { get; set; }
            public partial int I32 { get; set; }
            public partial uint U32 { get; set; }
            public partial long I64 { get; set; }
            public partial ulong U64 { get; set; }
            public partial float Single { get; set; }
            public partial double Precise { get; set; }
            public partial char Letter { get; set; }
            public partial string Text { get; set; }
            public partial Pace Pace { get; set; }
            public partial Vector3 At { get; set; }
            public partial PlayerId By { get; set; }
            public partial Bag Bag { get; set; }
            [Area] public partial FullAreaId Where { get; set; }
            [Cell] public partial Cell? Room { get; set; }
        }

        [GameEvent(Replication.ServerAuthoritative, Scope = EventScope.Single)]
        public partial struct WhisperEvent
        {
            [Subject] public partial Hero From { get; set; }
            [Target] public partial Player To { get; set; }
        }

        [GameEvent(Replication.OwnershipBased, Scope = EventScope.Cell)]
        public partial struct StepEvent
        {
            [Subject] public partial Hero Who { get; set; }
            [Area] public partial Area? Into { get; set; }
            [Cell] public partial FullCellId Room { get; set; }
        }

        [GameEvent(Replication.MasterClientBased, Scope = EventScope.Area)]
        public partial struct AlarmEvent
        {
            [Area] public partial Area Where { get; set; }
        }

        [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
        public partial struct BellEvent;

        [GameEvent(Replication.None)]
        public partial struct ClickEvent;
        """;

    private const string Test = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Numerics;
        using LiteNetLib.Utils;
        using Microsoft.Extensions.Logging;
        using ReadyM.Api.Idents;
        using ReadyM.Api.Multiplayer.ECS.Components;
        using ReadyM.Api.Multiplayer.RPC;
        using ReadyM.Api.Multiplayer.Serialization;
        using ReadyM.SDK.Archetypes.Core;
        using ReadyM.SDK.Entities;
        using ReadyM.SDK.Events;

        namespace Mod;

        public static class Test
        {
            private static readonly List<string> Said = new();
            private static readonly World World = new();
            private static readonly NetworkSerializationContext Context = new(null!, null!, new Said(Said), "test");
            private static readonly NetworkedEventEntityReader Entities = new(World, new Said(Said));

            /// <summary>What one event says through its contract, after it was sent and read back.</summary>
            private static void Say<T>(INetworkedEventContract<T> contract, T raised, Func<T, string> members) where T : struct, INetworkedEvent
            {
                var writer = new NetDataWriter();
                raised.WriteNetwork(writer, in Context);
                var reader = new NetDataReader(writer.CopyData());

                Said.Add($"{typeof(T).Name}: {contract.Scope} {contract.Replication}");
                Said.Add($"  read {contract.TryRead(Entities, reader, in Context, out var read)}, {reader.AvailableBytes} left: {members(read)}");
                Said.Add($"  subject {contract.Subject(in read)?.Id.ToString() ?? "none"}, target {contract.Target(in read).RawValue}"
                    + $", area {(contract.TryArea(in read, out var area) ? area.ToString() : "none")}, cell {(contract.TryCell(in read, out var cell) ? cell.ToString() : "none")}");
            }

            public static string[] Run()
            {
                var (hero, other) = (World.Entity<Hero>(3), World.Entity<Hero>(4));
                var player = World.Entity<Player>(5, new PlayerScopeComponent { PlayerId = new PlayerId(9) });
                var area = World.Entity<Area>(6, new AreaScopeComponent { FullAreaId = FullAreaId.InMain(new AreaId(61)) });
                var cell = World.Entity<Cell>(7, new CellScopeComponent { FullCellId = new FullCellId(FullAreaId.InMain(new AreaId(71)), new CellId(72)) });

                EverythingEvent Everything(Hero? who, Cell? room) => new()
                {
                    With = other, Who = who, Nobody = null, Flag = true, U8 = 11, I8 = -12, I16 = -13, U16 = 14, I32 = -15, U32 = 16, I64 = -17,
                    U64 = 18, Single = 1.5f, Precise = 2.25, Letter = 'x', Text = "text", Pace = Pace.Fast, At = new Vector3(1, 2, 3), By = new PlayerId(21),
                    Bag = new Bag { Coins = 22, Label = "bag" }, Where = FullAreaId.InMain(new AreaId(23)), Room = room
                };

                string Members(EverythingEvent e) => string.Join(" ",
                    EntityHandle.Of(e.With).Id, e.Who is { } who ? EntityHandle.Of(who).Id : "-", e.Nobody is null ? "-" : "?", e.Flag, e.U8, e.I8, e.I16, e.U16,
                    e.I32, e.U32, e.I64, e.U64, FormattableString.Invariant($"{e.Single} {e.Precise}"), e.Letter, e.Text, e.Pace, e.At.X + e.At.Y * 10 + e.At.Z * 100,
                    e.By.RawValue, e.Bag.Coins, e.Bag.Label, e.Where, e.Room is { } room ? room.FullCellId : "-");

                Say(new EverythingEventContract(), Everything(hero, cell), Members);
                Say(new EverythingEventContract(), Everything(null, null), Members);
                Say(new WhisperEventContract(), new WhisperEvent { From = hero, To = player }, e => $"{EntityHandle.Of(e.From).Id} {EntityHandle.Of(e.To).Id}");
                Say(new StepEventContract(), new StepEvent { Who = hero, Into = area, Room = cell.FullCellId }, e => $"{EntityHandle.Of(e.Who).Id} {EntityHandle.Of(e.Into!.Value).Id} {e.Room}");
                Say(new StepEventContract(), new StepEvent { Who = hero, Room = cell.FullCellId }, e => $"{EntityHandle.Of(e.Who).Id} {e.Into is null} {e.Room}");
                Say(new AlarmEventContract(), new AlarmEvent { Where = area }, e => $"{EntityHandle.Of(e.Where).Id}");
                Say(new BellEventContract(), new BellEvent(), e => "nothing");

                foreach (var reason in new object?[] { Why.Huge, Why.Far, null })
                {
                    var writer = new NetDataWriter();
                    new EverythingEventContract().WriteReason(writer, in Context, reason);
                    var reader = new NetDataReader(writer.CopyData());
                    Said.Add($"refused with {new EverythingEventContract().ReadReason(reader, in Context) ?? "nothing"}, {reader.AvailableBytes} left");
                }

                var registry = new Registry();
                ReadyM.SDK.Generated.NetworkedEventDeclarations.DeclareAll(registry);
                Said.AddRange(registry.Declared);
                Said.Add($"{NetworkedEventManifest.TotalEventCount} codes");
                return Said.ToArray();
            }

            private sealed class Registry : INetworkedEventRegistry
            {
                public readonly List<string> Declared = new();

                public void DeclareLocal<T>() where T : struct, IGameEvent
                    => Declared.Add($"{typeof(T).Name} local");

                public void Declare<T>(INetworkedEventContract<T> contract) where T : struct, INetworkedEvent
                    => Declared.Add($"{typeof(T).Name} {contract.Code - ReadyM.Api.Multiplayer.Protocol.Enums.RelayMessageCode.MinAnyCustomEvent} {contract.Code == default(T).Code}");

                public void AddHandlers<THandlers, T>(RpcSide side) where THandlers : class, IGameEventHandlers<T> where T : struct, IGameEvent { }
            }
        }
        """;

    [Fact]
    public void Every_event_arrives_as_it_was_raised()
    {
        var mod = GeneratedMod.Build(
            output, [("Events.cs", Events), ("World.cs", FakeWorld.Source), ("Test.cs", Test)], ModSide.Server, GeneratedMod.SdkInternals);

        Assert.Equal(
        [
            "EverythingEvent: Server Anyone",
            "  read True, 0 left: 4 3 - True 11 -12 -13 14 -15 16 -17 18 1.5 2.25 x text Fast 321 21 22 bag AreaId[23] FullCellId[AreaId[71], CellId[72]]",
            "  subject 3, target 0, area AreaId[23], cell FullCellId[AreaId[71], CellId[72]]",
            "EverythingEvent: Server Anyone",
            "  read True, 0 left: 4 - - True 11 -12 -13 14 -15 16 -17 18 1.5 2.25 x text Fast 321 21 22 bag AreaId[23] -",
            "  subject none, target 0, area AreaId[23], cell none",
            "WhisperEvent: Single ServerAuthoritative",
            "  read True, 0 left: 3 5",
            "  subject 3, target 9, area none, cell none",
            "StepEvent: Cell OwnershipBased",
            "  read True, 0 left: 3 6 FullCellId[AreaId[71], CellId[72]]",
            "  subject 3, target 0, area AreaId[61], cell FullCellId[AreaId[71], CellId[72]]",
            "StepEvent: Cell OwnershipBased",
            "  read True, 0 left: 3 True FullCellId[AreaId[71], CellId[72]]",
            "  subject 3, target 0, area none, cell FullCellId[AreaId[71], CellId[72]]",
            "AlarmEvent: Area MasterClientBased",
            "  read True, 0 left: 6",
            "  subject none, target 0, area AreaId[61], cell none",
            "BellEvent: Global Anyone",
            "  read True, 0 left: nothing",
            "  subject none, target 0, area none, cell none",
            "refused with Huge, 0 left",
            "refused with Far, 0 left",
            "refused with nothing, 0 left",
            "AlarmEvent 0 True",
            "BellEvent 1 True",
            "ClickEvent local",
            "EverythingEvent 2 True",
            "StepEvent 3 True",
            "WhisperEvent 4 True",
            "5 codes",
        ], mod.RunTest());
    }

    /// <summary>The whole of what is generated for one event, its data and contract among it.</summary>
    [Fact]
    public void What_is_generated_for_an_event()
    {
        var mod = GeneratedMod.Build(output, """
            using ReadyM.SDK.Attributes;
            namespace Mod;
            [GameEvent(Replication.Anyone, Scope = EventScope.Server)] public partial struct RungEvent { public partial int Times { get; set; } public partial bool Loud { get; set; } }
            """).AssertBuilds();

        mod.AssertOutput("Mod.RungEvent.GameEvent.g.cs", """
            // <auto-generated/>
            #nullable enable
            using LiteNetLib.Utils;

            namespace Mod;

            /// <summary>What RungEvent holds.</summary>
            internal struct RungEventData
            {
                public int Times;
                public byte Loud;
            }

            partial struct RungEvent : global::ReadyM.SDK.Events.INetworkedEvent
            {
                private RungEventData _data;

                public partial int Times
                {
                    get => _data.Times;
                    set => _data.Times = value;
                }

                public partial bool Loud
                {
                    get => _data.Loud != 0;
                    set => _data.Loud = value ? (byte)1 : (byte)0;
                }

                /// <summary>This event's code on the wire, once the host has placed its mod's block.</summary>
                public global::ReadyM.Api.Multiplayer.Protocol.Enums.RelayMessageCode Code
                    => global::Mod.NetworkedEventManifest.RungEventCode + global::Mod.NetworkedEventManifest.Offset;

                /// <summary>Writes this event's members, in the order they are declared.</summary>
                public void WriteNetwork(NetDataWriter writer, in global::ReadyM.Api.Multiplayer.Serialization.NetworkSerializationContext context)
                {
                    writer.Put(Times);
                    writer.Put(Loud);
                }
            }

            /// <exclude/>
            /// <summary>What RungEvent is, for the coordinator that runs its handlers.</summary>
            [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
            public sealed class RungEventContract : global::ReadyM.SDK.Events.INetworkedEventContract<global::Mod.RungEvent>
            {
                public global::ReadyM.Api.Multiplayer.Protocol.Enums.RelayMessageCode Code
                    => global::Mod.NetworkedEventManifest.RungEventCode + global::Mod.NetworkedEventManifest.Offset;

                public global::ReadyM.SDK.Attributes.EventScope Scope => global::ReadyM.SDK.Attributes.EventScope.Server;

                public global::ReadyM.SDK.Attributes.Replication Replication => global::ReadyM.SDK.Attributes.Replication.Anyone;

                public global::ReadyM.SDK.Entities.EntityHandle? Subject(in global::Mod.RungEvent networkEvent)
                    => null;

                public global::ReadyM.Api.Idents.PlayerId Target(in global::Mod.RungEvent networkEvent)
                    => global::ReadyM.Api.Idents.PlayerId.Invalid;

                public bool TryArea(in global::Mod.RungEvent networkEvent, out global::ReadyM.Api.Idents.FullAreaId area)
                {
                    area = default;
                    return false;
                }

                public bool TryCell(in global::Mod.RungEvent networkEvent, out global::ReadyM.Api.Idents.FullCellId cell)
                {
                    cell = default;
                    return false;
                }

                public bool TryRead(global::ReadyM.SDK.Events.INetworkedEventEntityReader entities, NetDataReader reader, in global::ReadyM.Api.Multiplayer.Serialization.NetworkSerializationContext context, out global::Mod.RungEvent networkEvent)
                {
                    networkEvent = default;

                    var readTimes = reader.GetInt();
                    var readLoud = reader.GetBool();

                    networkEvent = new global::Mod.RungEvent
                    {
                        Times = readTimes,
                        Loud = readLoud,
                    };

                    return true;
                }

                public void WriteReason(NetDataWriter writer, in global::ReadyM.Api.Multiplayer.Serialization.NetworkSerializationContext context, object? reason)
                {
                }

                public object? ReadReason(NetDataReader reader, in global::ReadyM.Api.Multiplayer.Serialization.NetworkSerializationContext context) => null;

            }
            """);
        mod.AssertOutput("NetworkedEventManifest.g.cs", """
            // <auto-generated/>
            using ReadyM.Api.Multiplayer.Protocol.Enums;

            namespace Mod;

            /// <exclude/>
            /// <summary>Where this mod's network events get their wire codes.</summary>
            [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
            public static class NetworkedEventManifest
            {
                /// <summary>This set's stable identity: the assembly that declares it.</summary>
                public const string Id = "Mod";

                /// <summary>How many codes this set takes.</summary>
                public const ushort TotalEventCount = 1;

                /// <summary>Set once at mod startup, before any event is raised or received.</summary>
                public static ushort Offset { get; set; }

                public const RelayMessageCode RungEventCode =
                    (RelayMessageCode)(RelayMessageCode.MinAnyCustomEvent + 0);

            }
            """);
        mod.AssertOutput("NetworkedEventDeclarations.g.cs", """
            // <auto-generated/>

            namespace ReadyM.SDK.Generated;

            /// <exclude/>
            /// <summary>Declares this assembly's game events.</summary>
            [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
            public static class NetworkedEventDeclarations
            {
                public static void DeclareAll(global::ReadyM.SDK.Events.INetworkedEventRegistry registry)
                {
                    registry.Declare<global::Mod.RungEvent>(new global::Mod.RungEventContract());
                }
            }
            """);
    }
}
