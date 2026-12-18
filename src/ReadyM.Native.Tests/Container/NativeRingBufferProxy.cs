using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ReadyM.Native.LowLevel;
using ReadyM.Native.Container;

namespace ReadyM.Native.Tests.Container;

public static unsafe class NativeRingBufferProxy<T, TStorage>
    where T : unmanaged
    where TStorage : unmanaged, IStorage<T>
{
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
        ref var target = ref Unsafe.AsRef<NativeRingBuffer<T, TStorage>>(values.TargetPtr);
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
        ref var target = ref Unsafe.AsRef<NativeRingBuffer<T, TStorage>>(values.TargetPtr);
        values.Result = target.Capacity;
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
        ref var target = ref Unsafe.AsRef<NativeRingBuffer<T, TStorage>>(values.TargetPtr);
        target.Clear();
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PushArgs
    {
        public void* TargetPtr;
        public T Value;
        public byte Result;
    }

    public static int Push(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(PushArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<PushArgs>();
        ref var target = ref Unsafe.AsRef<NativeRingBuffer<T, TStorage>>(values.TargetPtr);
        values.Result = (byte)(target.Push(values.Value) ? 1 : 0);
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PopArgs
    {
        public void* TargetPtr;
    }

    public static int Pop(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(PopArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<PopArgs>();
        ref var target = ref Unsafe.AsRef<NativeRingBuffer<T, TStorage>>(values.TargetPtr);
        target.Pop();
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GetItemArgs
    {
        public void* TargetPtr;
        public int Index;
        public T Result;
    }

    public static int GetItem(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(GetItemArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<GetItemArgs>();
        ref var target = ref Unsafe.AsRef<NativeRingBuffer<T, TStorage>>(values.TargetPtr);
        values.Result = target[values.Index];
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SetItemArgs
    {
        public void* TargetPtr;
        public int Index;
        public T Value;
    }

    public static int SetItem(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(SetItemArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<SetItemArgs>();
        ref var target = ref Unsafe.AsRef<NativeRingBuffer<T, TStorage>>(values.TargetPtr);
        target[values.Index] = values.Value;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GetNewestArgs
    {
        public void* TargetPtr;
        public T Result;
    }

    public static int GetNewest(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(GetNewestArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<GetNewestArgs>();
        ref var target = ref Unsafe.AsRef<NativeRingBuffer<T, TStorage>>(values.TargetPtr);
        values.Result = target.Newest;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SetNewestArgs
    {
        public void* TargetPtr;
        public T Value;
    }

    public static int SetNewest(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(SetNewestArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<SetNewestArgs>();
        ref var target = ref Unsafe.AsRef<NativeRingBuffer<T, TStorage>>(values.TargetPtr);
        target.Newest = values.Value;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GetOldestArgs
    {
        public void* TargetPtr;
        public T Result;
    }

    public static int GetOldest(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(GetOldestArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<GetOldestArgs>();
        ref var target = ref Unsafe.AsRef<NativeRingBuffer<T, TStorage>>(values.TargetPtr);
        values.Result = target.Oldest;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SetOldestArgs
    {
        public void* TargetPtr;
        public T Value;
    }

    public static int SetOldest(IntPtr args, int sizeBytes)
    {
        if (sizeBytes != sizeof(SetOldestArgs))
        {
            return 1;
        }

        var mem = new Memory(args, sizeBytes);
        ref var values = ref mem.ReadRef<SetOldestArgs>();
        ref var target = ref Unsafe.AsRef<NativeRingBuffer<T, TStorage>>(values.TargetPtr);
        target.Oldest = values.Value;
        return 0;
    }
}
