using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Lumerith.GroupGraph
{
    public interface INode { string Id { get; } }
    public interface IEntry { string Id { get; } }

    // Definitions are supplied by nodes; they are not serialized into the graph.
    public class Slot
    {
        private readonly Func<NodeData, NodeData, Slot, bool> _canConnect;
        public string Id { get; }
        public string Name { get; }
        public bool Exclusive { get; }
        public Slot(string id, string name, bool exclusive = false, Func<NodeData, NodeData, Slot, bool> canConnect = null)
        { Id = id; Name = name; Exclusive = exclusive; _canConnect = canConnect; }
        public virtual bool CanConnect(NodeData owner, NodeData otherNode, Slot otherSlot) => _canConnect == null || _canConnect(owner, otherNode, otherSlot);
    }

    public static class SlotConnections
    {
        public static Slot Find(NodeData node, bool input, string id)
        {
            if (node == null || string.IsNullOrWhiteSpace(id)) return null;
            var slots = input ? node.InputSlots : node.OutputSlots;
            return slots?.FirstOrDefault(slot => slot != null && slot.Id == id);
        }

        public static bool CanConnect(NodeData source, string outputId, NodeData target, string inputId)
        {
            if (source == null || target == null || source.Id == target.Id) return false;
            var output = Find(source, false, outputId);
            var input = Find(target, true, inputId);
            return output != null && input != null && output.CanConnect(source, target, input) && input.CanConnect(target, source, output);
        }
    }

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
        public const string DefaultInputId = "in";
        private static readonly Slot[] DefaultInputs = { new Slot(DefaultInputId, "In") };
        public virtual IEnumerable<Slot> InputSlots => DefaultInputs;
        // A node family may require every output to be exclusive, even when a
        // derived node supplies its own Slot instances.
        protected virtual bool AllOutputSlotsExclusive => false;
        public bool IsSlotExclusive(Slot slot, bool isInput)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            return slot.Exclusive || !isInput && AllOutputSlotsExclusive;
        }
        // The legacy OutputPorts override remains supported for existing consumers.
        public virtual IEnumerable<Slot> OutputSlots => OutputPorts?.Select(id => new Slot(id, id, exclusive: AllOutputSlotsExclusive));
    }

    [Serializable]
    public abstract class EntryData : IEntry
    {
        [SerializeField, HideInInspector] private string _id = Guid.NewGuid().ToString("N");
        [SerializeField, HideInInspector] private string _name;
        public string Id => _id;
        // Legacy assets have no stored name. Resolve a stable default without modifying the asset.
        public string Name { get => string.IsNullOrWhiteSpace(_name) ? GetType().Name : _name; set => _name = value; }
    }

    [Serializable]
    public sealed class GraphEdge
    {
        [SerializeField] private string _sourceId;
        [SerializeField] private string _port;
        [SerializeField] private string _targetId;
        [SerializeField] private string _targetPort;
        public string SourceId => _sourceId;
        public string Port => _port;
        public string TargetId => _targetId;
        public string TargetPort => string.IsNullOrEmpty(_targetPort) ? NodeData.DefaultInputId : _targetPort;
        public GraphEdge(string sourceId, string port, string targetId)
            : this(sourceId, port, targetId, NodeData.DefaultInputId) { }
        public GraphEdge(string sourceId, string port, string targetId, string targetPort)
        { _sourceId = sourceId; _port = port; _targetId = targetId; _targetPort = targetPort; }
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
        public virtual bool CanRemoveNode(NodeData node) => true;
        public void RemoveNode(string id)
        {
            var existing = _nodes.Find(node => node != null && node.Id == id);
            if (existing != null && !CanRemoveNode(existing)) return;
            _nodes.RemoveAll(node => node != null && node.Id == id);
            _edges.RemoveAll(edge => edge != null && (edge.SourceId == id || edge.TargetId == id));
        }
        public void AddEdge(GraphEdge edge) { if (edge == null) throw new ArgumentNullException(nameof(edge)); _edges.Add(edge); }
        public void RemoveEdge(string source, string port, string target) => _edges.RemoveAll(edge => edge != null && edge.SourceId == source && edge.Port == port && edge.TargetId == target);
        public void RemoveEdge(string source, string port, string target, string targetPort) => _edges.RemoveAll(edge => edge != null && edge.SourceId == source && edge.Port == port && edge.TargetId == target && edge.TargetPort == targetPort);
    }

    public abstract class GroupDocument : ScriptableObject
    {
        [SerializeField] private int _version = 1;
        [SerializeReference] private List<EntryData> _entries = new List<EntryData>();
        public int Version => _version;
        public IReadOnlyList<EntryData> Entries => _entries;
        private void ValidateNewEntry(EntryData entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            if (string.IsNullOrWhiteSpace(entry.Id) || _entries.Exists(existing => existing != null && existing.Id == entry.Id))
                throw new ArgumentException("Entry ID must be nonempty and unique.", nameof(entry));
        }
        public void AddEntry(EntryData entry)
        {
            ValidateNewEntry(entry);
            _entries.Add(entry);
        }
        public void InsertEntry(int index, EntryData entry)
        {
            ValidateNewEntry(entry);
            _entries.Insert(index, entry);
        }
        public void RemoveEntryAt(int index) => _entries.RemoveAt(index);
        public void MoveEntry(int from, int to)
        {
            if (from < 0 || from >= _entries.Count) throw new ArgumentOutOfRangeException(nameof(from));
            if (to < 0 || to >= _entries.Count) throw new ArgumentOutOfRangeException(nameof(to));
            if (from == to) return;
            var entry = _entries[from];
            _entries.RemoveAt(from);
            _entries.Insert(to, entry);
        }
    }
}
