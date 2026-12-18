using ReadyM.Abi;

namespace ReadyM.Abi.Generators.Tests;

/// <summary>Every value kind the PoC carries, as parameters and returns.</summary>
[SdkExport]
public interface ICalc
{
    int Add(int a, int b);
    long Scale(long value, int by);
    uint Flip(uint value);
    double Half(double value);
    bool Not(bool value);
}

/// <summary>Strings as parameters, one and two of them, and void returns.</summary>
[SdkExport]
public interface ITextSink
{
    void Note(string text, int count);
    void Pair(string first, string second);
    string Describe(string name, int count);
}

/// <summary>Functions as parameters: one with arguments kept and called often, one without.</summary>
[SdkExport]
public interface ITicker
{
    void Every(Action<int, bool> handler);
    void Once(Action callback);
}
