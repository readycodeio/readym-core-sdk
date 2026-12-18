using ReadyM.Abi;

namespace ReadyM.Abi.Runtime.Tests;

/// <summary>Every value kind, echoed back, so a Lua mod can exercise the marshaller's limits.</summary>
[SdkExport]
public interface IProbe
{
    int Echo32(int value);
    uint EchoU32(uint value);
    long Echo64(long value);
    double EchoF(double value);
    bool EchoB(bool value);
    void Say(string text);
    string Shout(string text);
}
