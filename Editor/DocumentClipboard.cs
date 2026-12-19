using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Lumerith.GroupGraph.Editor
{
    // Clipboard snapshots are valid only in this Editor session. The OS clipboard holds an opaque token,
    // never project data. Unity cloning preserves serialized managed data and Unity object references.
    [InitializeOnLoad]
    internal static class DocumentClipboard
    {
        private static string _token;
        private static GraphClipboardSnapshot _graph;
        private static EntryClipboardSnapshot _entry;
        private static int _pasteCount;

        static DocumentClipboard() { AssemblyReloadEvents.beforeAssemblyReload += Clear; }

        public static string CopyGraph(GraphDocument document, IEnumerable<string> ids)
        {
            if (document == null || ManagedReferenceSafety.HasMissing(document)) return null;
            var selected = new HashSet<string>(ids);
            var nodes = document.Nodes.Where(node => node != null && selected.Contains(node.Id)).ToList();
            if (nodes.Count == 0 || nodes.Select(node => node.Id).Distinct().Count() != nodes.Count) return null;
            var source = ScriptableObject.CreateInstance<GraphClipboardSnapshot>();
            source.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                source.Nodes.AddRange(nodes);
                source.Edges.AddRange(document.Edges.Where(edge => edge != null && selected.Contains(edge.SourceId) && selected.Contains(edge.TargetId)));
                var copy = UnityEngine.Object.Instantiate(source);
                copy.hideFlags = HideFlags.HideAndDontSave;
                Clear();
                _graph = copy;
                _token = "Lumerith.GroupGraph.Graph:" + Guid.NewGuid().ToString("N");
                return _token;
            }
            finally { UnityEngine.Object.DestroyImmediate(source); }
        }

        public static bool CanPasteGraph(string token, Type nodeBaseType, Func<Type, bool> canCreateNode)
        {
            return _graph != null && token == _token && nodeBaseType != null && _graph.Nodes.Count != 0 &&
                _graph.Nodes.All(node => node != null && nodeBaseType.IsInstanceOfType(node) && (canCreateNode == null || canCreateNode(node.GetType())));
        }

        public static IReadOnlyList<string> PasteGraph(string token, GraphDocument document, Type nodeBaseType, Func<NodeData, string, NodeData, bool> canConnect, Func<Type, bool> canCreateNode)
        {
            if (document == null || ManagedReferenceSafety.HasMissing(document) || !CanPasteGraph(token, nodeBaseType, canCreateNode) || document.Nodes.Any(node => node == null)) return Array.Empty<string>();
            var clone = UnityEngine.Object.Instantiate(_graph);
            clone.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                var originalIds = clone.Nodes.Select(node => node.Id).ToArray();
                if (originalIds.Any(string.IsNullOrEmpty) || originalIds.Distinct().Count() != originalIds.Length) return Array.Empty<string>();
                var lookup = clone.Nodes.ToDictionary(node => node.Id);
                var serialized = new SerializedObject(clone);
                serialized.Update();
                var list = serialized.FindProperty("Nodes");
                var newIds = new string[originalIds.Length];
                for (int i = 0; i < newIds.Length; i++)
                {
                    newIds[i] = Guid.NewGuid().ToString("N");
                    list.GetArrayElementAtIndex(i).FindPropertyRelative("_id").stringValue = newIds[i];
                }
                serialized.ApplyModifiedPropertiesWithoutUndo();
                var map = new Dictionary<string, string>();
                for (int i = 0; i < newIds.Length; i++) map.Add(originalIds[i], newIds[i]);
                var references = new CopyReferenceMap(map, new Dictionary<string, string>());
                foreach (var node in clone.Nodes)
                    if (node is ICopyReferenceRemapper remapper) remapper.RemapCopiedReferences(references);
                var occupiedOutputs = new HashSet<(string, string)>();
                var occupiedInputs = new HashSet<(string, string)>();
                var connections = new HashSet<(string, string, string, string)>();
                foreach (var edge in clone.Edges)
                {
                    if (edge == null || !lookup.TryGetValue(edge.SourceId, out var source) || !lookup.TryGetValue(edge.TargetId, out var target) ||
                        !SlotConnections.CanConnect(source, edge.Port, target, edge.TargetPort) || (canConnect != null && !canConnect(source, edge.Port, target)) ||
                        !connections.Add((edge.SourceId, edge.Port, edge.TargetId, edge.TargetPort)) ||
                        source.IsSlotExclusive(SlotConnections.Find(source, false, edge.Port), false) && !occupiedOutputs.Add((edge.SourceId, edge.Port)) ||
                        target.IsSlotExclusive(SlotConnections.Find(target, true, edge.TargetPort), true) && !occupiedInputs.Add((edge.TargetId, edge.TargetPort)))
                    {
                        Debug.LogWarning("Copied connections are incompatible with the destination graph; paste was cancelled.");
                        return Array.Empty<string>();
                    }
                }
                var offset = new Vector2(32f, 32f) * (_pasteCount + 1);
                Undo.IncrementCurrentGroup();
                Undo.RecordObject(document, "Paste Nodes");
                foreach (var node in clone.Nodes) { node.Position += offset; document.AddNode(node); }
                foreach (var edge in clone.Edges) document.AddEdge(new GraphEdge(map[edge.SourceId], edge.Port, map[edge.TargetId], edge.TargetPort));
                EditorUtility.SetDirty(document);
                _pasteCount++;
                return newIds;
            }
            finally { UnityEngine.Object.DestroyImmediate(clone); }
        }

        public static string CopyEntry(EntryData entry)
        {
            if (entry == null) return null;
            var source = ScriptableObject.CreateInstance<EntryClipboardSnapshot>();
            source.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                source.Entry = entry;
                var copy = UnityEngine.Object.Instantiate(source);
                copy.hideFlags = HideFlags.HideAndDontSave;
                Clear();
                _entry = copy;
                _token = "Lumerith.GroupGraph.Entry:" + Guid.NewGuid().ToString("N");
                return _token;
            }
            finally { UnityEngine.Object.DestroyImmediate(source); }
        }

        public static bool CanPasteEntry(string token, Type entryBaseType) => CanPasteEntryWithPolicy(token, entryBaseType, null);

        public static bool CanPasteEntryWithPolicy(string token, Type entryBaseType, Func<Type, bool> canCreateEntry) =>
            _entry != null && _entry.Entry != null && token == _token && entryBaseType != null && entryBaseType.IsInstanceOfType(_entry.Entry)
            && (canCreateEntry == null || canCreateEntry(_entry.Entry.GetType()));

        public static string PasteEntry(string token, GroupDocument document, Type entryBaseType, int index) =>
            PasteEntryWithPolicy(token, document, entryBaseType, index, null);

        public static string PasteEntryWithPolicy(string token, GroupDocument document, Type entryBaseType, int index, Func<Type, bool> canCreateEntry)
        {
            if (document == null || ManagedReferenceSafety.HasMissing(document) || !CanPasteEntryWithPolicy(token, entryBaseType, canCreateEntry) || index < 0 || index > document.Entries.Count || document.Entries.Any(entry => entry == null)) return null;
            var clone = UnityEngine.Object.Instantiate(_entry);
            clone.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                var oldId = clone.Entry.Id;
                var id = Guid.NewGuid().ToString("N");
                var serialized = new SerializedObject(clone);
                serialized.Update();
                serialized.FindProperty("Entry").FindPropertyRelative("_id").stringValue = id;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                var entries = new Dictionary<string, string>();
                if (!string.IsNullOrEmpty(oldId)) entries.Add(oldId, id);
                if (clone.Entry is ICopyReferenceRemapper remapper)
                    remapper.RemapCopiedReferences(new CopyReferenceMap(new Dictionary<string, string>(), entries));
                Undo.IncrementCurrentGroup();
                Undo.RecordObject(document, "Paste Entry");
                document.InsertEntry(index, clone.Entry);
                EditorUtility.SetDirty(document);
                return id;
            }
            finally { UnityEngine.Object.DestroyImmediate(clone); }
        }

        private static void Clear()
        {
            if (_graph != null) UnityEngine.Object.DestroyImmediate(_graph);
            if (_entry != null) UnityEngine.Object.DestroyImmediate(_entry);
            _graph = null;
            _entry = null;
            _pasteCount = 0;
        }
    }

}
