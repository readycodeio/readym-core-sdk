using System.Runtime.InteropServices;

namespace ReadyM.Abi;

/// <summary>
/// What a write of one field is, as the host says it: where the value is and how a change is told, the field's bit in
/// its component's dirty and API masks, and where the time of the write goes. Every runtime applies it the same way and
/// knows no rule itself, so a write stays a write into memory. The same bytes as <c>rm_write_recipe</c> in rm_abi.h.
/// <para>
/// Applied to the row of the field's component and the row of its times: when the stored value differs from the new one
/// by <see cref="Test"/>, the new one is stored and <see cref="Bit"/> set in the dirty mask, and in the API mask when
/// there is one. Then, changed or not, the host's current time is copied to the field's time, when it has one.
/// </para>
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct RmWriteRecipe
{
    public const byte Exact = 0;
    public const byte Scalar = 1;
    public const byte Vector = 2;

    /// <summary>Where the value is, in the field's component.</summary>
    public int ValueOffset;

    /// <summary>The value's bytes: 1, 2, 4 or 8, or 8, 12 and 16 for a vector of two, three and four floats.</summary>
    public byte ValueSize;

    /// <summary>How a change is told: <see cref="Exact"/>, a <see cref="Scalar"/> within the tolerance, or a <see cref="Vector"/> within it.</summary>
    public byte Test;

    /// <summary>The bytes of each mask: 1, 2, 4 or 8; 0 when the component has none, and the write is the value alone.</summary>
    public byte MaskSize;

    /// <summary>The field's bit in both masks.</summary>
    public byte Bit;

    /// <summary>What a float may differ by and still be the same value. A change from or to zero always counts.</summary>
    public float Tolerance;

    /// <summary>The dirty mask, in the field's component.</summary>
    public int DirtyOffset;

    /// <summary>The API mask; -1 when a write on this side does not set it.</summary>
    public int ApiOffset;

    /// <summary>The id of the component holding the field's time; -1 when it has none.</summary>
    public int TimeComponent;

    /// <summary>The field's time in that component: 32 bits.</summary>
    public int TimeOffset;

    /// <summary>The address of the host's current network time, 32 bits, which the host keeps current.</summary>
    public long Clock;

    /// <summary>
    /// The rule, once for everything written in C#: the host itself, and the C# runtime's setters. Writes
    /// <paramref name="value"/>, <see cref="ValueSize"/> bytes, to the field in <paramref name="row"/>, the row of its
    /// component, and its time to <paramref name="times"/>, the row of the component holding that, which may be null
    /// when the entity has none. The Lua runtime's routine does the same from the same bytes.
    /// </summary>
    public static void Apply(RmWriteRecipe* recipe, byte* row, byte* times, byte* value)
    {
        var stored = row + recipe->ValueOffset;
        if (Changed(recipe, stored, value))
        {
            Buffer.MemoryCopy(value, stored, recipe->ValueSize, recipe->ValueSize);
            if (recipe->MaskSize != 0)
            {
                Set(row + recipe->DirtyOffset, recipe->MaskSize, recipe->Bit);
                if (recipe->ApiOffset >= 0)
                    Set(row + recipe->ApiOffset, recipe->MaskSize, recipe->Bit);
            }
        }

        // Changed or not: the write was made now, which is what a later report is weighed against
        if (recipe->TimeComponent >= 0 && times != null)
            *(uint*)(times + recipe->TimeOffset) = *(uint*)recipe->Clock;
    }

    private static bool Changed(RmWriteRecipe* recipe, byte* stored, byte* value)
    {
        switch (recipe->Test)
        {
            case Scalar when recipe->ValueSize == 4:
            {
                float a = *(float*)stored, b = *(float*)value;
                return (a == 0) != (b == 0) || MathF.Abs(a - b) > recipe->Tolerance;
            }
            case Scalar:
            {
                double a = *(double*)stored, b = *(double*)value;
                return (a == 0) != (b == 0) || Math.Abs(a - b) > recipe->Tolerance;
            }
            case Vector:
            {
                var squared = 0f;
                for (var i = 0; i < recipe->ValueSize / 4; i++)
                {
                    float a = ((float*)stored)[i], b = ((float*)value)[i];
                    if ((a == 0) != (b == 0))
                        return true;

                    squared += (a - b) * (a - b);
                }

                return squared > recipe->Tolerance;
            }
            default:
                return !new ReadOnlySpan<byte>(stored, recipe->ValueSize).SequenceEqual(new ReadOnlySpan<byte>(value, recipe->ValueSize));
        }
    }

    private static void Set(byte* mask, int size, int bit)
    {
        switch (size)
        {
            case 1: *mask |= (byte)(1 << bit); break;
            case 2: *(ushort*)mask |= (ushort)(1 << bit); break;
            case 4: *(uint*)mask |= 1u << bit; break;
            default: *(ulong*)mask |= 1ul << bit; break;
        }
    }
}
