using System.Reflection;
using LiteNetLib;

namespace ReadyM.SDK.TestHarness;

/// <summary>
/// A message as LiteNetLib hands it over, without a connection. Once it was given back it is empty: its <c>IsNull</c> is true.
/// </summary>
internal static class ReceivedMessage
{
    private static readonly NetManager Owner = new(new EventBasedNetListener());

    private static readonly ConstructorInfo Create = typeof(NetPacketReader)
        .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();

    // LiteNetLib has no public way to make one: a reader belongs to the event it came with
    public static NetPacketReader Of(byte[] bytes)
    {
        var received = Activator.CreateInstance(
            Create.GetParameters()[1].ParameterType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [Owner], null);
        var reader = (NetPacketReader)Create.Invoke([Owner, received]);
        reader.SetSource(bytes, 0, bytes.Length);
        return reader;
    }
}
