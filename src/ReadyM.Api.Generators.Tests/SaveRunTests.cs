using Xunit;

namespace ReadyM.Api.Generators.Tests;

/// <summary>A savable component and a value inside it, saved and loaded: under which names, in which order, and that every value comes back.</summary>
public sealed class SaveRunTests(ITestOutputHelper output)
{
    private const string Saved = """
        using Friflo.Engine.ECS;
        using ReadyM.Api.Generators;
        using ReadyM.Api.Saves;
        using ReadyM.Native.Container;
        using ReadyM.Native.LowLevel;

        namespace Mod;

        public enum Pace : byte { Still, Slow, Fast = 200 }

        [DeriveSaveSerializable]
        public partial struct Coin { public int Worth; internal string Face; private bool _old; public void Age() => _old = true; public string All => $"{Worth} {Face} {_old}"; }

        [DeriveSavableComponent, SaveName("FormerName"), SaveVersion(3)]
        public partial struct HeldComponent : IComponent
        {
            public HeldComponent(AllocatorKind kind) { _marks = new(2, kind); _counts = new(2, kind); }

            private bool _flag;
            private byte _u8;
            private sbyte _i8;
            private short _i16;
            private ushort _u16;
            private int _i32;
            private uint _u32;
            private long _i64;
            private ulong _u64;
            private float _single;
            private double _precise;
            private char _letter;
            private string _text;
            private Pace _pace;
            private NativeString64 _name;
            private Coin _coin;
            private NativeList<int> _marks;
            private NativeDictionary<int, int, IntHash> _counts;
            internal int Inner;
            public int Outer;
            [SaveIgnore] private int _passing;

            public void Fill()
            {
                _flag = true; _u8 = 1; _i8 = -2; _i16 = -3; _u16 = 4; _i32 = -5; _u32 = 6; _i64 = -7; _u64 = 8; _single = 1.5f; _precise = 2.25; _letter = 'x';
                _text = "text"; _pace = Pace.Fast; _name = new NativeString64("name", true); _coin = new Coin { Worth = 9, Face = "head" }; _coin.Age();
                _marks.Add(10); _marks.Add(11); _counts.Add(12, 13); Inner = 14; Outer = 15; _passing = 16;
            }
        }

        [DeriveSavableComponent]
        public partial struct PlainComponent : IComponent { private int _a; }
        """;

    private const string Test = """
        using System;
        using System.Collections.Generic;
        using System.Globalization;
        using ReadyM.Api.Saves;
        using ReadyM.Native.LowLevel;

        namespace Mod;

        /// <summary>A save as the list of what was written, one entry a call.</summary>
        internal sealed class Pages : ISaveWriter, ISaveReader
        {
            public readonly List<object> Written = new();
            private int _at;

            public void BeginObject() => Written.Add("{");
            public void EndObject() => Written.Add("}");
            public void BeginArray(int count) => Written.Add("[");
            public void EndArray() => Written.Add("]");
            public void Name(string name) => Written.Add(name + ":");
            public void Write(bool value) => Written.Add(value);
            public void Write(byte value) => Written.Add(value);
            public void Write(sbyte value) => Written.Add(value);
            public void Write(short value) => Written.Add(value);
            public void Write(ushort value) => Written.Add(value);
            public void Write(int value) => Written.Add(value);
            public void Write(uint value) => Written.Add(value);
            public void Write(long value) => Written.Add(value);
            public void Write(ulong value) => Written.Add(value);
            public void Write(float value) => Written.Add(value);
            public void Write(double value) => Written.Add(value);
            public void Write(char value) => Written.Add(value);
            public void Write(string value) => Written.Add(value);

            private object Next(object? expected = null)
            {
                var next = Written[_at++];
                return expected is null || next.Equals(expected) ? next : throw new InvalidOperationException($"{next} where {expected} is read");
            }

            void ISaveReader.BeginObject() => Next("{");
            bool ISaveReader.TryBeginObject() => throw new NotSupportedException();
            void ISaveReader.EndObject() => Next("}");
            void ISaveReader.BeginArray() => Next("[");
            bool ISaveReader.HasMoreElements() => !Written[_at].Equals("]");
            void ISaveReader.EndArray() => Next("]");
            void ISaveReader.Name(string name) => Next(name + ":");
            bool ISaveReader.TryName(string name) { if (!Written[_at].Equals(name + ":")) return false; _at++; return true; }
            bool ISaveReader.ReadBool() => (bool)Next();
            byte ISaveReader.ReadByte() => (byte)Next();
            sbyte ISaveReader.ReadSByte() => (sbyte)Next();
            short ISaveReader.ReadShort() => (short)Next();
            ushort ISaveReader.ReadUShort() => (ushort)Next();
            int ISaveReader.ReadInt() => (int)Next();
            uint ISaveReader.ReadUInt() => (uint)Next();
            long ISaveReader.ReadLong() => (long)Next();
            ulong ISaveReader.ReadULong() => (ulong)Next();
            float ISaveReader.ReadFloat() => (float)Next();
            double ISaveReader.ReadDouble() => (double)Next();
            char ISaveReader.ReadChar() => (char)Next();
            string ISaveReader.ReadString() => (string)Next();
        }

        public static class Test
        {
            private static Pages Save(ISavableComponent component)
            {
                var pages = new Pages();
                component.WriteSave(pages, default);
                return pages;
            }

            public static string[] Run()
            {
                var held = new HeldComponent(AllocatorKind.Default);
                held.Fill();
                var pages = Save(held);

                var loaded = new HeldComponent(AllocatorKind.Default);
                loaded.ReadSave(pages, default);

                var (first, again) = (string.Join(" ", pages.Written), string.Join(" ", Save(loaded).Written));
                return [$"{held.SaveName} {held.SaveVersion}", $"{new PlainComponent().SaveName} {new PlainComponent().SaveVersion}", first, (first == again).ToString()];
            }
        }
        """;

    [Fact]
    public void Every_value_is_saved_under_its_name_and_loaded_again()
        => Assert.Equal(
        [
            "FormerName 3",
            "PlainComponent 1",
            "{ Flag: True U8: 1 I8: -2 I16: -3 U16: 4 I32: -5 U32: 6 I64: -7 U64: 8 Single: 1.5 Precise: 2.25 Letter: x Text: text Pace: 200 "
            + "Name: { wide: True value: name } Coin: { Worth: 9 Face: head Old: True } Marks: [ 10 11 ] Counts: [ { k: 12 v: 13 } ] Inner: 14 Outer: 15 }",
            "True",
        ], GeneratedMod.Build(output, [("Saved.cs", Saved), ("Test.cs", Test)], name: GeneratedMod.SdkInternals).RunTest());
}
