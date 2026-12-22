using System.Reflection;
using System.Runtime.CompilerServices;

namespace ReadyM.Abi;

/// <summary>Where the runtime really puts a struct's fields, measured: what a layout written down is checked against.</summary>
public static class MeasuredLayout
{
    private sealed class RawData
    {
        public byte Data;
    }

    public static int SizeOf(Type type) => RuntimeHelpers.SizeOf(type.TypeHandle);

    /// <summary>Where the field sits in its struct: the field is set to all ones in a zeroed instance.</summary>
    public static int OffsetOf(Type type, FieldInfo field)
    {
        var instance = RuntimeHelpers.GetUninitializedObject(type);
        var value = RuntimeHelpers.GetUninitializedObject(field.FieldType);
        var valueSize = RuntimeHelpers.SizeOf(field.FieldType.TypeHandle);
        Unsafe.InitBlockUnaligned(ref Unsafe.As<RawData>(value).Data, 0xFF, (uint)valueSize);
        field.SetValue(instance, value);

        ref var bytes = ref Unsafe.As<RawData>(instance).Data;
        var size = RuntimeHelpers.SizeOf(type.TypeHandle);
        for (var i = 0; i < size; i++)
        {
            if (Unsafe.Add(ref bytes, i) != 0)
                return i;
        }

        throw new InvalidOperationException($"{type.FullName}.{field.Name} has no bytes of its own");
    }
}
