using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Lumerith.GroupGraph
{
    /// <summary>Implemented by authored data that stores references to node or entry IDs.</summary>
    public interface ICopyReferenceRemapper
    {
        /// <summary>Rewrites references within this copy. IDs absent from the map refer outside the copied selection.</summary>
        void RemapCopiedReferences(CopyReferenceMap references);
    }

    public sealed class CopyReferenceMap
    {
        private readonly IReadOnlyDictionary<string, string> _nodes;
        private readonly IReadOnlyDictionary<string, string> _entries;

        public CopyReferenceMap(IDictionary<string, string> nodes, IDictionary<string, string> entries)
        {
            _nodes = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(nodes ?? throw new ArgumentNullException(nameof(nodes)), StringComparer.Ordinal));
            _entries = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(entries ?? throw new ArgumentNullException(nameof(entries)), StringComparer.Ordinal));
        }

        public bool TryGetNodeId(string originalId, out string copiedId)
        {
            copiedId = null;
            return originalId != null && _nodes.TryGetValue(originalId, out copiedId);
        }

        public bool TryGetEntryId(string originalId, out string copiedId)
        {
            copiedId = null;
            return originalId != null && _entries.TryGetValue(originalId, out copiedId);
        }
    }
}
