// SPDX-License-Identifier: MPL-2.0
using System;
using System.Runtime.InteropServices;

namespace MapSynth;

// One lexical owner per operation. Each allocation carries a link in a
// 16-byte prefix so even a partially constructed kernel can be unwound.
// Only unmanaged data goes here. No pointer leaves the caller's using scope.
internal sealed unsafe class Scratch : IDisposable
{
    private void* head;

    internal void* Alloc(int count, int stride, bool clear = false)
    {
        nuint bytes = (nuint)checked(count * stride + 16);
        void* block = clear ? NativeMemory.AllocZeroed(bytes) : NativeMemory.Alloc(bytes);
        *(void**)block = head;
        head = block;
        return (byte*)block + 16;
    }

    internal float* Floats(int length, bool clear = false) => (float*)Alloc(length, sizeof(float), clear);

    public void Dispose()
    {
        while (head != null)
        {
            void* block = head;
            head = *(void**)block;
            NativeMemory.Free(block);
        }
    }
}
