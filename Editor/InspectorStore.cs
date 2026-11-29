using System;
using System.Collections.Generic;
using UnityEngine;

namespace Lumerith.GroupGraph.Editor
{
    // Instances belong to one window/document and authored object identity, never the global type registry.
    internal sealed class InspectorStore<T> where T : class
    {
        private sealed class Item { public Type DataType; public T Inspector; }
        private readonly Dictionary<string, Item> _items = new Dictionary<string, Item>(StringComparer.Ordinal);
        private readonly Func<Type, T> _create;
        private readonly Action<T> _close;

        public InspectorStore(Func<Type, T> create, Action<T> close) { _create = create; _close = close; }

        public T Get(string id, Type dataType)
        {
            if (string.IsNullOrEmpty(id) || dataType == null) return null;
            if (_items.TryGetValue(id, out var item))
            {
                if (item.DataType == dataType) return item.Inspector;
                _items.Remove(id);
                Close(item.Inspector);
            }
            var inspector = _create(dataType);
            if (inspector != null) _items.Add(id, new Item { DataType = dataType, Inspector = inspector });
            return inspector;
        }

        public void Retain(IEnumerable<KeyValuePair<string, Type>> valid)
        {
            var identities = new Dictionary<string, Type>(StringComparer.Ordinal);
            foreach (var pair in valid) if (!string.IsNullOrEmpty(pair.Key)) identities[pair.Key] = pair.Value;
            var removed = new List<string>();
            foreach (var pair in _items)
                if (!identities.TryGetValue(pair.Key, out var type) || type != pair.Value.DataType) removed.Add(pair.Key);
            foreach (var id in removed)
            {
                if (!_items.TryGetValue(id, out var item)) continue;
                _items.Remove(id);
                Close(item.Inspector);
            }
        }

        public void Clear()
        {
            var owned = new List<Item>(_items.Values);
            _items.Clear();
            foreach (var item in owned) Close(item.Inspector);
        }

        private void Close(T inspector)
        {
            try { _close(inspector); }
            catch (Exception exception) { Debug.LogException(exception); }
        }
    }
}
