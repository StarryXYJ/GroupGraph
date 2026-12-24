using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Lumerith.GroupGraph.Editor
{
    public sealed class SlotInfo
    {
        public string Id { get; }
        public string Name { get; }
        public bool Exclusive { get; }
        internal SlotInfo(NodeData node, Slot slot, bool isInput)
        { Id = slot.Id; Name = slot.Name; Exclusive = node.IsSlotExclusive(slot, isInput); }
    }

    public sealed class NodeInfo
    {
        public string Id { get; }
        public Type Type { get; }
        public string Title { get; }
        public Vector2 Position { get; }
        public IReadOnlyList<SlotInfo> Inputs { get; }
        public IReadOnlyList<SlotInfo> Outputs { get; }
        internal NodeInfo(NodeData node)
        {
            Id = node.Id; Type = node.GetType(); Title = node.Title; Position = node.Position;
            Inputs = (node.InputSlots ?? Array.Empty<Slot>()).Where(slot => slot != null).Select(slot => new SlotInfo(node, slot, true)).ToArray();
            Outputs = (node.OutputSlots ?? Array.Empty<Slot>()).Where(slot => slot != null).Select(slot => new SlotInfo(node, slot, false)).ToArray();
        }
    }

    public sealed class EntryInfo
    {
        public string Id { get; }
        public Type Type { get; }
        public string Name { get; }
        internal EntryInfo(EntryData entry) { Id = entry.Id; Type = entry.GetType(); Name = entry.Name; }
    }

    public sealed class EditableFieldInfo
    {
        public string Name { get; }
        public string DisplayName { get; }
        public SerializedPropertyType PropertyType { get; }
        public string TypeName { get; }
        public Type ValueType { get; }
        public bool IsContainer { get; }
        public bool IsWritable => PropertyType == SerializedPropertyType.Boolean || PropertyType == SerializedPropertyType.Integer && TypeName == "int" ||
            PropertyType == SerializedPropertyType.Float && TypeName == "float" || PropertyType == SerializedPropertyType.String || PropertyType == SerializedPropertyType.Vector2 ||
            PropertyType == SerializedPropertyType.Vector3 || PropertyType == SerializedPropertyType.Vector4 || PropertyType == SerializedPropertyType.Color ||
            PropertyType == SerializedPropertyType.Enum && ValueType != null && ValueType.IsEnum && Enum.GetUnderlyingType(ValueType) == typeof(int) ||
            PropertyType == SerializedPropertyType.ObjectReference && ValueType != null && typeof(UnityEngine.Object).IsAssignableFrom(ValueType);
        internal EditableFieldInfo(SerializedProperty property, Type valueType, string parentPath)
        { Name = string.IsNullOrEmpty(parentPath) ? property.name : parentPath + "." + property.name; DisplayName = property.displayName; PropertyType = property.propertyType; TypeName = property.type; ValueType = valueType; IsContainer = property.propertyType == SerializedPropertyType.Generic && !property.isArray; }
    }

    /// <summary>An isolated editor transaction. Changes become visible only after Commit.</summary>
    public abstract class DocumentEditSession<T> : IDisposable where T : ScriptableObject
    {
        private readonly T _original;
        private readonly string _baseline;
        private T _draft;

        protected DocumentEditSession(T document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (ManagedReferenceSafety.HasMissing(document)) throw new InvalidOperationException(ManagedReferenceSafety.Describe(document));
            _original = document;
            _baseline = EditorJsonUtility.ToJson(document);
            _draft = UnityEngine.Object.Instantiate(document);
            _draft.name = document.name;
            _draft.hideFlags = HideFlags.HideAndDontSave;
        }

        protected T Draft => _draft != null ? _draft : throw new ObjectDisposedException(GetType().Name);
        public bool Targets(T document) => _draft != null && ReferenceEquals(_original, document);
        protected abstract void ValidateDraft();
        public string PreviewJson() => EditorJsonUtility.ToJson(Draft, true);

        // Check both the original revision and draft before an integration creates dependent assets.
        public void ValidateCommit()
        {
            _ = Draft;
            if (_original == null) throw new InvalidOperationException("The original document no longer exists.");
            if (ManagedReferenceSafety.HasMissing(_original) || EditorJsonUtility.ToJson(_original) != _baseline)
                throw new InvalidOperationException("The document changed after this session began; reopen the session.");
            ValidateDraft();
        }

        public void Commit(string undoName = "Edit GroupGraph document")
        {
            ValidateCommit();
            var draft = Draft;
            Undo.IncrementCurrentGroup();
            Undo.RecordObject(_original, undoName);
            var name = _original.name;
            var flags = _original.hideFlags;
            EditorUtility.CopySerialized(draft, _original);
            _original.name = name;
            _original.hideFlags = flags;
            EditorUtility.SetDirty(_original);
            Dispose();
        }

        public void Dispose()
        {
            if (_draft != null) UnityEngine.Object.DestroyImmediate(_draft);
            _draft = null;
        }

        protected static SerializedProperty FindVisibleField(SerializedProperty item, string field)
        {
            var parent = item.Copy();
            var parts = (field ?? "").Split('.');
            for (var index = 0; index < parts.Length; index++)
            {
                if (index > 0 && (parent.propertyType != SerializedPropertyType.Generic || parent.isArray))
                    throw new ArgumentException($"No visible editable field '{field}'.", nameof(field));
                var cursor = parent.Copy();
                var end = cursor.GetEndProperty();
                SerializedProperty match = null;
                if (cursor.NextVisible(true))
                    do
                    {
                        if (SerializedProperty.EqualContents(cursor, end)) break;
                        if (cursor.name == parts[index] && (index != 0 || cursor.name != "_title")) { match = cursor.Copy(); break; }
                    } while (cursor.NextVisible(false));
                parent = match ?? throw new ArgumentException($"No visible editable field '{field}'.", nameof(field));
            }
            return parent;
        }

        protected static IReadOnlyList<EditableFieldInfo> VisibleFields(SerializedProperty item, string parentPath = null)
        {
            var fields = new List<EditableFieldInfo>();
            var parent = string.IsNullOrEmpty(parentPath) ? item : FindVisibleField(item, parentPath);
            if (!string.IsNullOrEmpty(parentPath) && (parent.propertyType != SerializedPropertyType.Generic || parent.isArray))
                throw new ArgumentException($"Field '{parentPath}' is not a supported container.", nameof(parentPath));
            var cursor = parent.Copy();
            var end = cursor.GetEndProperty();
            if (cursor.NextVisible(true))
                do
                {
                    if (SerializedProperty.EqualContents(cursor, end)) break;
                    if (!string.IsNullOrEmpty(parentPath) || cursor.name != "_title")
                    {
                        var path = string.IsNullOrEmpty(parentPath) ? cursor.name : parentPath + "." + cursor.name;
                        fields.Add(new EditableFieldInfo(cursor, FieldType(item, path), parentPath));
                    }
                } while (cursor.NextVisible(false));
            return fields;
        }

        private static Type FieldType(SerializedProperty item, string field)
        {
            var current = item.managedReferenceValue?.GetType();
            foreach (var part in field.Split('.'))
            {
                FieldInfo info = null;
                for (var type = current; type != null; type = type.BaseType)
                {
                    info = type.GetField(part, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    if (info != null) break;
                }
                if (info == null) return null;
                current = info.FieldType;
            }
            return current;
        }

        protected void SetField(SerializedProperty item, string field, object value)
        {
            var property = FindVisibleField(item, field);
            switch (property.propertyType)
            {
                case SerializedPropertyType.Boolean when value is bool b: property.boolValue = b; break;
                case SerializedPropertyType.Integer when property.type == "int" && value is int i: property.intValue = i; break;
                case SerializedPropertyType.Float when property.type == "float" && value is float f: property.floatValue = f; break;
                case SerializedPropertyType.String when value is string s: property.stringValue = s; break;
                case SerializedPropertyType.Vector2 when value is Vector2 v2: property.vector2Value = v2; break;
                case SerializedPropertyType.Vector3 when value is Vector3 v3: property.vector3Value = v3; break;
                case SerializedPropertyType.Vector4 when value is Vector4 v4: property.vector4Value = v4; break;
                case SerializedPropertyType.Color when value is Color color: property.colorValue = color; break;
                case SerializedPropertyType.Enum when value is Enum enumValue && FieldType(item, field) == value.GetType() && Enum.GetUnderlyingType(value.GetType()) == typeof(int):
                    property.intValue = Convert.ToInt32(enumValue); break;
                case SerializedPropertyType.ObjectReference when value == null || value is UnityEngine.Object:
                    var objectValue = (UnityEngine.Object)value;
                    var fieldType = FieldType(item, field);
                    if (fieldType == null || !typeof(UnityEngine.Object).IsAssignableFrom(fieldType) || objectValue != null && !fieldType.IsInstanceOfType(objectValue))
                        throw new ArgumentException($"Object reference is incompatible with field '{field}'.", nameof(value));
                    if (objectValue != null && EditorUtility.IsPersistent(_original) && !EditorUtility.IsPersistent(objectValue))
                        throw new ArgumentException("A saved document cannot reference a scene object.", nameof(value));
                    property.objectReferenceValue = objectValue; break;
                default: throw new ArgumentException($"Unsupported value for field '{field}' ({property.propertyType}).", nameof(value));
            }
        }

        protected static object GetField(SerializedProperty item, string field)
        {
            var property = FindVisibleField(item, field);
            switch (property.propertyType)
            {
                case SerializedPropertyType.Boolean: return property.boolValue;
                case SerializedPropertyType.Integer when property.type == "int": return property.intValue;
                case SerializedPropertyType.Float when property.type == "float": return property.floatValue;
                case SerializedPropertyType.String: return property.stringValue;
                case SerializedPropertyType.Vector2: return property.vector2Value;
                case SerializedPropertyType.Vector3: return property.vector3Value;
                case SerializedPropertyType.Vector4: return property.vector4Value;
                case SerializedPropertyType.Color: return property.colorValue;
                case SerializedPropertyType.Enum:
                    var enumType = FieldType(item, field);
                    if (enumType == null || !enumType.IsEnum || Enum.GetUnderlyingType(enumType) != typeof(int)) break;
                    return Enum.ToObject(enumType, property.intValue);
                case SerializedPropertyType.ObjectReference: return property.objectReferenceValue;
            }
            throw new NotSupportedException($"Reading field '{field}' ({property.propertyType}) is not supported yet.");
        }

        protected static string GetNestedString(SerializedProperty item, string field, string child)
        {
            var parent = FindVisibleField(item, field);
            var value = parent.FindPropertyRelative(child);
            if (value == null || value.propertyType != SerializedPropertyType.String)
                throw new ArgumentException($"Field '{field}.{child}' is not a string.");
            return value.stringValue;
        }

        protected static void SetNestedString(SerializedProperty item, string field, string child, string value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            var parent = FindVisibleField(item, field);
            var property = parent.FindPropertyRelative(child);
            if (property == null || property.propertyType != SerializedPropertyType.String)
                throw new ArgumentException($"Field '{field}.{child}' is not a string.");
            property.stringValue = value;
        }
    }

    public sealed class GraphEditSession : DocumentEditSession<GraphDocument>
    {
        private readonly Type _nodeFamily;
        private readonly Func<NodeData, string, NodeData, bool> _policy;
        private readonly Func<Type, bool> _canCreateNode;

        public GraphEditSession(GraphDocument document, Type nodeFamily, Func<NodeData, string, NodeData, bool> policy = null)
            : this(document, nodeFamily, policy, null) { }

        public GraphEditSession(GraphDocument document, Type nodeFamily, Func<NodeData, string, NodeData, bool> policy, Func<Type, bool> canCreateNode)
            : base(document)
        {
            if (nodeFamily == null || !typeof(NodeData).IsAssignableFrom(nodeFamily)) { Dispose(); throw new ArgumentException("Expected a NodeData family.", nameof(nodeFamily)); }
            _nodeFamily = nodeFamily;
            _policy = policy;
            _canCreateNode = canCreateNode;
        }
        internal GraphEditSession(GraphDocument document, GraphDocumentEditPolicy policy)
            : this(document, policy.NodeBaseType)
        {
            _canCreateNode = type => policy.CanCreateNode(Draft, type);
            _policy = (source, output, target) => policy.CanConnect(Draft, source, output, target);
        }
        public IReadOnlyList<Type> AvailableTypes => _canCreateNode == null
            ? TypeDiscovery.ConcreteTypes(_nodeFamily)
            : TypeDiscovery.ConcreteTypes(_nodeFamily).Where(_canCreateNode).ToArray();
        public IReadOnlyList<string> NodeIds => Draft.Nodes.Select(node => node?.Id).ToArray();
        public IReadOnlyList<NodeInfo> Nodes => Draft.Nodes.Where(node => node != null).Select(node => new NodeInfo(node)).ToArray();
        public IReadOnlyList<GraphEdge> Edges => Draft.Edges.Where(edge => edge != null).ToArray();
        public IReadOnlyList<GraphIssue> Issues => GraphValidation.Validate(Draft);
        private int Index(string id)
        {
            var matches = Draft.Nodes.Select((node, index) => (node, index)).Where(pair => pair.node != null && pair.node.Id == id).ToArray();
            if (matches.Length != 1) throw new ArgumentException("Node ID is missing or ambiguous.", nameof(id));
            return matches[0].index;
        }
        private SerializedProperty Item(SerializedObject serialized, string id) => serialized.FindProperty("_nodes").GetArrayElementAtIndex(Index(id));
        public IReadOnlyList<EditableFieldInfo> Fields(string id) { var serialized = new SerializedObject(Draft); return VisibleFields(Item(serialized, id)); }
        public IReadOnlyList<EditableFieldInfo> Fields(string id, string parentPath) { var serialized = new SerializedObject(Draft); return VisibleFields(Item(serialized, id), parentPath); }
        public object GetField(string id, string field) { var serialized = new SerializedObject(Draft); return GetField(Item(serialized, id), field); }
        public void SetField(string id, string field, object value)
        { var serialized = new SerializedObject(Draft); serialized.Update(); SetField(Item(serialized, id), field, value); serialized.ApplyModifiedPropertiesWithoutUndo(); }
        public string GetNestedStringField(string id, string field, string child)
        { var serialized = new SerializedObject(Draft); return GetNestedString(Item(serialized, id), field, child); }
        public void SetNestedStringField(string id, string field, string child, string value)
        { var serialized = new SerializedObject(Draft); serialized.Update(); SetNestedString(Item(serialized, id), field, child, value); serialized.ApplyModifiedPropertiesWithoutUndo(); }
        public string AddNode(Type type, Vector2 position, string title = null)
        {
            if (!TypeDiscovery.ConcreteTypes(_nodeFamily).Contains(type)) throw new ArgumentException("Node type is not in the configured family.", nameof(type));
            if (_canCreateNode != null && !_canCreateNode(type)) throw new InvalidOperationException($"Node type '{type.Name}' cannot be created.");
            var node = (NodeData)Activator.CreateInstance(type); node.Title = title ?? type.Name; node.Position = position; Draft.AddNode(node); return node.Id;
        }
        public void RenameNode(string id, string title) { Draft.Nodes[Index(id)].Title = title ?? throw new ArgumentNullException(nameof(title)); }
        public void MoveNode(string id, Vector2 position) { Draft.Nodes[Index(id)].Position = position; }
        public void RemoveNode(string id)
        {
            var node = Draft.Nodes[Index(id)];
            if (!Draft.CanRemoveNode(node)) throw new InvalidOperationException($"Node '{node.Title}' cannot be deleted.");
            Draft.RemoveNode(id);
        }
        public void Disconnect(string sourceId, string outputId, string targetId, string inputId)
        { Index(sourceId); Index(targetId); Draft.RemoveEdge(sourceId, outputId, targetId, inputId); }
        public void Connect(string sourceId, string outputId, string targetId, string inputId)
        { GraphEditing.Connect(Draft, Draft.Nodes[Index(sourceId)], outputId, Draft.Nodes[Index(targetId)], inputId, _policy); }
        protected override void ValidateDraft()
        {
            if (ManagedReferenceSafety.HasMissing(Draft)) throw new InvalidOperationException(ManagedReferenceSafety.Describe(Draft));
            var issue = GraphValidation.Validate(Draft).FirstOrDefault(item =>
                item.Code == "node.missing" || item.Code == "node.id.empty" || item.Code == "node.id.duplicate" ||
                item.Code == "edge.output.exclusive" || item.Code == "edge.input.exclusive" || item.Code == "edge.self");
            if (issue != null) throw new InvalidOperationException(issue.Message);
        }
    }

    public sealed class GroupEditSession : DocumentEditSession<GroupDocument>
    {
        private readonly Type _entryFamily;
        private readonly Func<Type, bool> _canCreateEntry;
        public GroupEditSession(GroupDocument document, Type entryFamily) : this(document, entryFamily, null) { }
        public GroupEditSession(GroupDocument document, Type entryFamily, Func<Type, bool> canCreateEntry) : base(document)
        {
            if (entryFamily == null || !typeof(EntryData).IsAssignableFrom(entryFamily)) { Dispose(); throw new ArgumentException("Expected an EntryData family.", nameof(entryFamily)); }
            _entryFamily = entryFamily;
            _canCreateEntry = canCreateEntry;
        }
        internal GroupEditSession(GroupDocument document, GroupDocumentEditPolicy policy)
            : this(document, policy.EntryBaseType)
        {
            _canCreateEntry = type => policy.CanCreateEntry(Draft, type);
        }
        public IReadOnlyList<Type> AvailableTypes => _canCreateEntry == null ? TypeDiscovery.ConcreteTypes(_entryFamily) : TypeDiscovery.ConcreteTypes(_entryFamily).Where(_canCreateEntry).ToArray();
        public IReadOnlyList<string> EntryIds => Draft.Entries.Select(entry => entry?.Id).ToArray();
        public IReadOnlyList<EntryInfo> Entries => Draft.Entries.Where(entry => entry != null).Select(entry => new EntryInfo(entry)).ToArray();
        private int Index(string id)
        {
            var matches = Draft.Entries.Select((entry, index) => (entry, index)).Where(pair => pair.entry != null && pair.entry.Id == id).ToArray();
            if (matches.Length != 1) throw new ArgumentException("Entry ID is missing or ambiguous.", nameof(id));
            return matches[0].index;
        }
        private SerializedProperty Item(SerializedObject serialized, string id) => serialized.FindProperty("_entries").GetArrayElementAtIndex(Index(id));
        public IReadOnlyList<EditableFieldInfo> Fields(string id) { var serialized = new SerializedObject(Draft); return VisibleFields(Item(serialized, id)); }
        public IReadOnlyList<EditableFieldInfo> Fields(string id, string parentPath) { var serialized = new SerializedObject(Draft); return VisibleFields(Item(serialized, id), parentPath); }
        public object GetField(string id, string field) { var serialized = new SerializedObject(Draft); return GetField(Item(serialized, id), field); }
        public void SetField(string id, string field, object value)
        { var serialized = new SerializedObject(Draft); serialized.Update(); SetField(Item(serialized, id), field, value); serialized.ApplyModifiedPropertiesWithoutUndo(); }
        public string GetNestedStringField(string id, string field, string child)
        { var serialized = new SerializedObject(Draft); return GetNestedString(Item(serialized, id), field, child); }
        public void SetNestedStringField(string id, string field, string child, string value)
        { var serialized = new SerializedObject(Draft); serialized.Update(); SetNestedString(Item(serialized, id), field, child, value); serialized.ApplyModifiedPropertiesWithoutUndo(); }
        public string InsertEntry(Type type, int index, string name = null)
        {
            if (!AvailableTypes.Contains(type)) throw new ArgumentException("Entry type is not in the configured family.", nameof(type));
            if (index < 0 || index > Draft.Entries.Count) throw new ArgumentOutOfRangeException(nameof(index));
            var entry = (EntryData)Activator.CreateInstance(type);
            var metadata = (EntryMenuAttribute)Attribute.GetCustomAttribute(type, typeof(EntryMenuAttribute));
            entry.Name = name ?? (string.IsNullOrWhiteSpace(metadata?.Name) ? ObjectNames.NicifyVariableName(type.Name) : metadata.Name);
            Draft.InsertEntry(index, entry); return entry.Id;
        }
        public void RenameEntry(string id, string name) { Draft.Entries[Index(id)].Name = name ?? throw new ArgumentNullException(nameof(name)); }
        public void RemoveEntry(string id) => Draft.RemoveEntryAt(Index(id));
        public void MoveEntry(string id, int index)
        { if (index < 0 || index >= Draft.Entries.Count) throw new ArgumentOutOfRangeException(nameof(index)); Draft.MoveEntry(Index(id), index); }
        protected override void ValidateDraft()
        {
            if (ManagedReferenceSafety.HasMissing(Draft)) throw new InvalidOperationException(ManagedReferenceSafety.Describe(Draft));
            if (Draft.Entries.Any(entry => entry == null || string.IsNullOrWhiteSpace(entry.Id)) || Draft.Entries.Select(entry => entry.Id).Distinct().Count() != Draft.Entries.Count)
                throw new InvalidOperationException("Entry identities are missing or duplicated.");
        }
    }

    internal static class GraphEditing
    {
        public static bool CanConnect(NodeData from, string output, NodeData to, string input, Func<NodeData, string, NodeData, bool> policy) =>
            SlotConnections.CanConnect(from, output, to, input) && (policy == null || policy(from, output, to));
        public static void Connect(GraphDocument graph, NodeData from, string output, NodeData to, string input, Func<NodeData, string, NodeData, bool> policy)
        {
            if (!CanConnect(from, output, to, input, policy)) throw new InvalidOperationException("Connection is not permitted.");
            if (graph.Edges.Any(edge => edge != null && edge.SourceId == from.Id && edge.Port == output && edge.TargetId == to.Id && edge.TargetPort == input))
                throw new InvalidOperationException("Connection already exists.");
            bool outputExclusive = from.IsSlotExclusive(SlotConnections.Find(from, false, output), false);
            bool inputExclusive = to.IsSlotExclusive(SlotConnections.Find(to, true, input), true);
            foreach (var edge in graph.Edges.Where(edge => edge != null &&
                (outputExclusive && edge.SourceId == from.Id && edge.Port == output || inputExclusive && edge.TargetId == to.Id && edge.TargetPort == input)).ToArray())
                graph.RemoveEdge(edge.SourceId, edge.Port, edge.TargetId, edge.TargetPort);
            graph.AddEdge(new GraphEdge(from.Id, output, to.Id, input));
        }
    }
}
