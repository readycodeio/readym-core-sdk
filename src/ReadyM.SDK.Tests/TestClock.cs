namespace ReadyM.SDK.Tests;

/// <summary>A clock that moves only when something spends time on it.</summary>
internal sealed class TestClock : TimeProvider
{
    private long _now;

    public override long GetTimestamp() => _now;

    public void Spend(int milliseconds) => _now += milliseconds * TimestampFrequency / 1000;
}
