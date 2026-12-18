using System;

namespace DiskMap.Services;

/// <summary>
/// Fixed-size chunked array: capacity grows by appending new chunks, existing elements are
/// never copied or reallocated. Avoids large-object-heap churn while data grows during scans.
/// </summary>
public sealed class ChunkedArray<T> where T : struct
{
    public const int Shift = 16;
    public const int ChunkSize = 1 << Shift;
    private const int Mask = ChunkSize - 1;

    private T[][] _chunks = Array.Empty<T[]>();

    public int Capacity { get; private set; }

    public void EnsureCapacity(int need)
    {
        if (need <= Capacity) return;
        int add = (need - Capacity + ChunkSize - 1) >> Shift;
        int oldLen = _chunks.Length;
        Array.Resize(ref _chunks, oldLen + add);
        for (int i = 0; i < add; i++)
        {
            _chunks[oldLen + i] = new T[ChunkSize];
        }
        Capacity = _chunks.Length << Shift;
    }

    public ref T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Capacity) throw new IndexOutOfRangeException();
            return ref _chunks[index >> Shift][index & Mask];
        }
    }

    public T[] Chunk(int chunkIndex) => _chunks[chunkIndex];
}
