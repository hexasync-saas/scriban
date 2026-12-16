// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license. See license.txt file in the project root for full license information.

#nullable enable

using System;
#if NET8_0_OR_GREATER
using System.Buffers;
#endif

namespace Scriban.Helpers
{
    // Short-lived DFS storage. Unlike a context stack, the high-water buffer should not
    // stay attached to the model or context. The embedded netstandard build has no pool dependency.
    internal sealed class TraversalStack<T> : IDisposable
    {
        private T[] _items = Array.Empty<T>();
        public int Count { get; private set; }
        public T this[int index] => _items[index];
        public ref T Peek() => ref _items[Count - 1];

        public void Push(T item)
        {
            if (Count == _items.Length)
            {
                var capacity = Count == 0 ? 16 : checked(Count * 2);
#if NET8_0_OR_GREATER
                var next = ArrayPool<T>.Shared.Rent(capacity);
                if (Count > 0)
                {
                    Array.Copy(_items, next, Count);
                    ArrayPool<T>.Shared.Return(_items, clearArray: true);
                }
                _items = next;
#else
                Array.Resize(ref _items, capacity);
#endif
            }
            _items[Count++] = item;
        }

        public T Pop()
        {
            var item = _items[--Count];
            _items[Count] = default!; // Vacated slots must not keep completed branches alive.
            return item;
        }

        public void Dispose()
        {
#if NET8_0_OR_GREATER
            if (_items.Length > 0) ArrayPool<T>.Shared.Return(_items, clearArray: true);
#endif
            _items = Array.Empty<T>();
            Count = 0;
        }
    }
}
