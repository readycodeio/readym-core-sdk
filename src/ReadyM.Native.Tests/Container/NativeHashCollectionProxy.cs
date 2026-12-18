using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ReadyM.Native.LowLevel;
using ReadyM.Native.Container;

namespace ReadyM.Native.Tests.Container;

public static unsafe class NativeHashCollectionProxy<TKey, TValue>
    where TKey : unmanaged, IEquatable<TKey>
    where TValue : unmanaged
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DisposeArgs
    {
        public void* TargetPtr;
    }

    public static int Dispose(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(DisposeArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<DisposeArgs>();
        ref var target = ref Unsafe.AsRef<NativeHashCollection<TKey, TValue>>(values.TargetPtr);
        target.Dispose();
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IsCreatedArgs
    {
        public void* TargetPtr;
        public byte Result;
    }

    public static int IsCreated(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(IsCreatedArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<IsCreatedArgs>();
        ref var target = ref Unsafe.AsRef<NativeHashCollection<TKey, TValue>>(values.TargetPtr);
        values.Result = (byte)(target.IsCreated ? 1 : 0);
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GetCountArgs
    {
        public void* TargetPtr;
        public int Result;
    }

    public static int GetCount(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(GetCountArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<GetCountArgs>();
        ref var target = ref Unsafe.AsRef<NativeHashCollection<TKey, TValue>>(values.TargetPtr);
        values.Result = target.Count;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GetCapacityArgs
    {
        public void* TargetPtr;
        public int Result;
    }

    public static int GetCapacity(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(GetCapacityArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<GetCapacityArgs>();
        ref var target = ref Unsafe.AsRef<NativeHashCollection<TKey, TValue>>(values.TargetPtr);
        values.Result = target.Capacity;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InsertArgs
    {
        public void* TargetPtr;
        public TKey Key;
        public uint ValueHash;
        public TValue Value;
        public void* Result;
    }

    public static int Insert(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(InsertArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<InsertArgs>();
        ref var target = ref Unsafe.AsRef<NativeHashCollection<TKey, TValue>>(values.TargetPtr);
        values.Result = target.Insert(values.Key, values.ValueHash, values.Value).GetPointer();
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RemoveArgs
    {
        public void* TargetPtr;
        public TKey Key;
        public uint ValueHash;
        public byte Result;
    }

    public static int Remove(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(RemoveArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<RemoveArgs>();
        ref var target = ref Unsafe.AsRef<NativeHashCollection<TKey, TValue>>(values.TargetPtr);
        values.Result = (byte)(target.Remove(values.Key, values.ValueHash) ? 1 : 0);
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FindArgs
    {
        public void* TargetPtr;
        public TKey Key;
        public uint ValueHash;
        public void* Result;
    }

    public static int Find(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(FindArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<FindArgs>();
        ref var target = ref Unsafe.AsRef<NativeHashCollection<TKey, TValue>>(values.TargetPtr);
        values.Result = target.Find(values.Key, values.ValueHash).GetPointer();
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ClearArgs
    {
        public void* TargetPtr;
    }

    public static int Clear(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(ClearArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<ClearArgs>();
        ref var target = ref Unsafe.AsRef<NativeHashCollection<TKey, TValue>>(values.TargetPtr);
        target.Clear();
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EntryGetHashArgs
    {
        public void* EntryPtr;
        public uint Result;
    }

    public static int EntryGetHash(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(EntryGetHashArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<EntryGetHashArgs>();
        ref var entry = ref Unsafe.AsRef<NativeHashCollection<TKey, TValue>.Entry>(values.EntryPtr);
        values.Result = entry.Hash;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EntryGetKeyArgs
    {
        public void* EntryPtr;
        public TKey Result;
    }

    public static int EntryGetKey(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(EntryGetKeyArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<EntryGetKeyArgs>();
        ref var entry = ref Unsafe.AsRef<NativeHashCollection<TKey, TValue>.Entry>(values.EntryPtr);
        values.Result = entry.Key;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EntryGetValueArgs
    {
        public void* EntryPtr;
        public TValue Result;
    }

    public static int EntryGetValue(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(EntryGetValueArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<EntryGetValueArgs>();
        ref var entry = ref Unsafe.AsRef<NativeHashCollection<TKey, TValue>.Entry>(values.EntryPtr);
        values.Result = entry.Value;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EntryNextIsNullArgs
    {
        public void* EntryPtr;
        public byte Result;
    }

    public static int EntryNextIsNull(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(EntryNextIsNullArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<EntryNextIsNullArgs>();
        ref var entry = ref Unsafe.AsRef<NativeHashCollection<TKey, TValue>.Entry>(values.EntryPtr);
        values.Result = (byte)(entry.Next.IsNull ? 1 : 0);
        return 0;
    }
}
