using System;
using System.Collections.Generic;
using UnityEngine;

namespace Lumerith.GroupGraph
{
    public interface INode { string Id { get; } }
    public interface IEntry { string Id { get; } }

    [Serializable]
    public abstract class NodeData : INode
    {
        [SerializeField, HideInInspector] private string _id = Guid.NewGuid().ToString("N");
        [SerializeField] private string _title = "Node";
        [SerializeField, HideInInspector] private Vector2 _position;
        public string Id => _id;
        public string Title { get => _title; set => _title = value; }
        public Vector2 Position { get => _position; set => _position = value; }
        // Port keys are stable identities, not display labels. Override for multiple outputs.
        public virtual IEnumerable<string> OutputPorts => new[] { "next" };
    }

    [Serializable]
    public abstract class EntryData : IEntry
    {
        [SerializeField, HideInInspector] private string _id = Guid.NewGuid().ToString("N");
        public string Id => _id;
    }

    [Serializable]
    public sealed class GraphEdge
    {
        [SerializeField] private string _sourceId;
        [SerializeField] private string _port;
        [SerializeField] private string _targetId;
        public string SourceId => _sourceId;
        public string Port => _port;
        public string TargetId => _targetId;
        public GraphEdge(string sourceId, string port, string targetId)
        { _sourceId = sourceId; _port = port; _targetId = targetId; }
    }

    // Business-specific documents derive from these types; neither document depends on the other.
    public abstract class GraphDocument : ScriptableObject
    {
        [SerializeField] private int _version = 1;
        [SerializeReference] private List<NodeData> _nodes = new List<NodeData>();
        [SerializeField] private List<GraphEdge> _edges = new List<GraphEdge>();
        public int Version => _version;
        public IReadOnlyList<NodeData> Nodes => _nodes;
        public IReadOnlyList<GraphEdge> Edges => _edges;
        public void AddNode(NodeData node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            if (string.IsNullOrWhiteSpace(node.Id) || _nodes.Exists(existing => existing != null && existing.Id == node.Id))
                throw new ArgumentException("Node ID must be nonempty and unique.", nameof(node));
            _nodes.Add(node);
        }
        public void RemoveNode(string id)
        {
            _nodes.RemoveAll(node => node != null && node.Id == id);
            _edges.RemoveAll(edge => edge != null && (edge.SourceId == id || edge.TargetId == id));
        }
        public void AddEdge(GraphEdge edge) { if (edge == null) throw new ArgumentNullException(nameof(edge)); _edges.Add(edge); }
        public void RemoveEdge(string source, string port, string target) => _edges.RemoveAll(edge => edge != null && edge.SourceId == source && edge.Port == port && edge.TargetId == target);
    }

    public abstract class GroupDocument : ScriptableObject
    {
        [SerializeField] private int _version = 1;
        [SerializeReference] private List<EntryData> _entries = new List<EntryData>();
        public int Version => _version;
        public IReadOnlyList<EntryData> Entries => _entries;
        public void AddEntry(EntryData entry) { if (entry == null) throw new ArgumentNullException(nameof(entry)); _entries.Add(entry); }
        public void InsertEntry(int index, EntryData entry) { if (entry == null) throw new ArgumentNullException(nameof(entry)); _entries.Insert(index, entry); }
        public void RemoveEntryAt(int index) => _entries.RemoveAt(index);
        public void MoveEntry(int from, int to)
        {
            var entry = _entries[from];
            _entries.RemoveAt(from);
            _entries.Insert(to, entry);
        }
    }
}
