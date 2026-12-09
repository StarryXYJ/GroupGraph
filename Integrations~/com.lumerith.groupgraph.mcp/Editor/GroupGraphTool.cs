using System;
using System.Collections.Generic;
using System.Linq;
using Lumerith.GroupGraph.Editor;
using MCPForUnity.Editor.Helpers;
using MCPForUnity.Editor.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Lumerith.GroupGraph.Mcp.Editor
{
    /// <summary>Optional business-specific preview and commit behavior for a graph document type.</summary>
    public interface IGroupGraphMcpGraphExtension
    {
        Type DocumentType { get; }
        object Preview(GraphEditSession session, GraphDocument document);
        void Commit(GraphEditSession session, GraphDocument document);
    }

    [InitializeOnLoad]
    [McpForUnityTool("groupgraph", Description = "Inspect and edit a GroupGraph asset using a staged session. Use begin, types, inspect, fields, add_node, insert_entry, set_field, rename, move, connect, disconnect, remove, preview, commit, or cancel.")]
    public static class GroupGraphTool
    {
        public sealed class Parameters
        {
            [ToolParameter("Action: begin, types, inspect, fields, add_node, insert_entry, set_field, rename, move, connect, disconnect, remove, preview, commit, cancel.")]
            public string action { get; set; }
            [ToolParameter("For begin: explicit project asset path, e.g. Assets/Example.asset.", Required = false)] public string asset_path { get; set; }
            [ToolParameter("Session ID returned by begin; required for all other actions.", Required = false)] public string session_id { get; set; }
            [ToolParameter("Exact type ID returned by types.", Required = false)] public string type_id { get; set; }
            [ToolParameter("Node or entry ID.", Required = false)] public string item_id { get; set; }
            [ToolParameter("Visible field name returned by fields.", Required = false)] public string field { get; set; }
            [ToolParameter("JSON-encoded field value. Vectors/colors use arrays; object references use a project asset path or null.", Required = false)] public string value_json { get; set; }
            [ToolParameter("Entry insertion/reorder index (zero-based).", Required = false)] public int? index { get; set; }
            [ToolParameter("Node position x coordinate.", Required = false)] public float? x { get; set; }
            [ToolParameter("Node position y coordinate.", Required = false)] public float? y { get; set; }
            [ToolParameter("Node title or entry name.", Required = false)] public string name { get; set; }
            [ToolParameter("Source node ID.", Required = false)] public string source_id { get; set; }
            [ToolParameter("Output slot ID.", Required = false)] public string output_id { get; set; }
            [ToolParameter("Target node ID.", Required = false)] public string target_id { get; set; }
            [ToolParameter("Input slot ID.", Required = false)] public string input_id { get; set; }
        }

        private sealed class Session
        {
            public string Path;
            public GraphEditSession Graph;
            public GroupEditSession Group;
            public double LastUsed;
            public readonly List<string> Changes = new List<string>();
            public void Dispose() { Graph?.Dispose(); Group?.Dispose(); }
        }
        private static readonly Dictionary<string, Session> Sessions = new Dictionary<string, Session>();
        private static readonly Dictionary<Type, IGroupGraphMcpGraphExtension> GraphExtensions = new Dictionary<Type, IGroupGraphMcpGraphExtension>();
        private const double SessionTimeout = 900;
        private const int MaxSessions = 16;

        static GroupGraphTool()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
            EditorApplication.quitting += Clear;
            EditorApplication.update += Expire;
        }

        public static void RegisterGraphExtension(IGroupGraphMcpGraphExtension extension)
        {
            if (extension == null || extension.DocumentType == null || !typeof(GraphDocument).IsAssignableFrom(extension.DocumentType))
                throw new ArgumentException("A graph document extension is required.", nameof(extension));
            if (GraphExtensions.TryGetValue(extension.DocumentType, out var previous) && previous.GetType() != extension.GetType())
                throw new InvalidOperationException($"A different MCP graph extension is already registered for {extension.DocumentType.FullName}.");
            GraphExtensions[extension.DocumentType] = extension;
        }

        /// <summary>Lets an optional business integration inspect or edit the same staged Group session.</summary>
        public static T UseGroupSession<T>(string sessionId, Func<GroupEditSession, T> action, string change = null)
        {
            if (string.IsNullOrWhiteSpace(sessionId) || action == null) throw new ArgumentException("A session ID and operation are required.");
            if (!Sessions.TryGetValue(sessionId, out var session) || session.Group == null)
                throw new InvalidOperationException("Group editing session not found or expired.");
            session.LastUsed = EditorApplication.timeSinceStartup;
            var result = action(session.Group);
            if (change != null) session.Changes.Add(change);
            return result;
        }

        public static T UseGraphSession<T>(string sessionId, Func<GraphEditSession, GraphDocument, T> action, string change = null)
        {
            if (string.IsNullOrWhiteSpace(sessionId) || action == null) throw new ArgumentException("A session ID and operation are required.");
            if (!Sessions.TryGetValue(sessionId, out var session) || session.Graph == null)
                throw new InvalidOperationException("Graph editing session not found or expired.");
            var document = AssetDatabase.LoadMainAssetAtPath(session.Path) as GraphDocument;
            if (document == null || !session.Graph.Targets(document)) throw new InvalidOperationException("The Graph asset is no longer available.");
            session.LastUsed = EditorApplication.timeSinceStartup;
            var result = action(session.Graph, document);
            if (change != null) session.Changes.Add(change);
            return result;
        }

        private static IGroupGraphMcpGraphExtension Extension(Session session, out GraphDocument document)
        {
            document = session.Graph == null ? null : AssetDatabase.LoadMainAssetAtPath(session.Path) as GraphDocument;
            return document != null && GraphExtensions.TryGetValue(document.GetType(), out var extension) ? extension : null;
        }

        public static object HandleCommand(JObject args)
        {
            try
            {
                if (args == null) throw new ArgumentException("Parameters are required.");
                var action = Required(args, "action");
                if (action == "begin") return Begin(Required(args, "asset_path"));
                var id = Required(args, "session_id");
                if (!Sessions.TryGetValue(id, out var session)) throw new InvalidOperationException("Session not found or expired; begin again.");
                session.LastUsed = EditorApplication.timeSinceStartup;
                switch (action)
                {
                    case "types": return new SuccessResponse("Available types", Types(session));
                    case "inspect": return new SuccessResponse("Draft document", Inspect(session));
                    case "fields": return new SuccessResponse("Fields", Fields(session, Required(args, "item_id")));
                    case "preview":
                        var extension = Extension(session, out var previewDocument);
                        return new SuccessResponse("Draft changes", new { changes = session.Changes.ToArray(), document = Inspect(session), extension = extension?.Preview(session.Graph, previewDocument) });
                    case "add_node":
                        RequireGraph(session); var node = session.Graph.AddNode(FindType(session, Required(args, "type_id")), Position(args), Optional(args, "name"));
                        session.Changes.Add("Added node " + node); return new SuccessResponse("Node added to draft", new { item_id = node });
                    case "insert_entry":
                        RequireGroup(session); var entry = session.Group.InsertEntry(FindType(session, Required(args, "type_id")), RequiredInt(args, "index"), Optional(args, "name"));
                        session.Changes.Add("Inserted entry " + entry); return new SuccessResponse("Entry added to draft", new { item_id = entry });
                    case "set_field": SetField(session, args); break;
                    case "rename":
                        var renamed = Required(args, "item_id"); var name = Required(args, "name");
                        if (session.Graph != null) session.Graph.RenameNode(renamed, name); else session.Group.RenameEntry(renamed, name);
                        session.Changes.Add("Renamed " + renamed + " to " + name); break;
                    case "move":
                        var moved = Required(args, "item_id");
                        if (session.Graph != null) session.Graph.MoveNode(moved, Position(args)); else session.Group.MoveEntry(moved, RequiredInt(args, "index"));
                        session.Changes.Add("Moved " + moved); break;
                    case "remove":
                        var removed = Required(args, "item_id");
                        var beforeRemoval = session.Graph?.Edges.Select(EdgeLabel).ToArray();
                        if (session.Graph != null) session.Graph.RemoveNode(removed); else session.Group.RemoveEntry(removed);
                        session.Changes.Add("Removed " + removed);
                        if (beforeRemoval != null) foreach (var removedEdge in beforeRemoval.Except(session.Graph.Edges.Select(EdgeLabel))) session.Changes.Add("Removed connection " + removedEdge);
                        break;
                    case "connect": case "disconnect":
                        RequireGraph(session);
                        var source = Required(args, "source_id"); var output = Required(args, "output_id");
                        var target = Required(args, "target_id"); var input = Required(args, "input_id");
                        var previousEdges = session.Graph.Edges.Select(EdgeLabel).ToArray();
                        if (action == "connect") session.Graph.Connect(source, output, target, input);
                        else session.Graph.Disconnect(source, output, target, input);
                        session.Changes.Add(action + " " + source + ":" + output + " -> " + target + ":" + input);
                        foreach (var replaced in previousEdges.Except(session.Graph.Edges.Select(EdgeLabel))) session.Changes.Add("Removed connection " + replaced);
                        break;
                    case "commit":
                        var commitExtension = Extension(session, out var commitDocument);
                        if (commitExtension != null) commitExtension.Commit(session.Graph, commitDocument);
                        else if (session.Graph != null) session.Graph.Commit("MCP edit graph"); else session.Group.Commit("MCP edit group");
                        Sessions.Remove(id); session.Dispose();
                        return new SuccessResponse("Changes applied with Undo. Save the asset in Unity when ready.", new { asset_path = session.Path });
                    case "cancel": Sessions.Remove(id); session.Dispose(); return new SuccessResponse("Draft discarded.");
                    default: throw new ArgumentException("Unknown action: " + action);
                }
                return new SuccessResponse("Draft updated", new { changes = session.Changes.ToArray() });
            }
            catch (Exception exception) { return new ErrorResponse(exception.Message); }
        }

        private static object Begin(string path)
        {
            Expire();
            if (Sessions.Count >= MaxSessions) throw new InvalidOperationException("Too many active sessions; commit or cancel one first.");
            var document = AssetDatabase.LoadMainAssetAtPath(path);
            if (!(document is GraphDocument) && !(document is GroupDocument)) throw new ArgumentException("Asset path must identify a GroupGraph graph or group asset.");
            var windows = Resources.FindObjectsOfTypeAll<EditorWindow>().Where(window =>
                window is GraphEditorBase graph && graph.Document == document || window is GroupEditorBase group && group.Document == document).ToArray();
            if (windows.Length == 0)
            {
                var types = TypeCache.GetTypesWithAttribute<DocumentEditorAttribute>().Where(type => !type.IsAbstract &&
                    ((DocumentEditorAttribute)Attribute.GetCustomAttribute(type, typeof(DocumentEditorAttribute))).DocumentType == document.GetType() &&
                    (document is GraphDocument ? typeof(GraphEditorBase).IsAssignableFrom(type) : typeof(GroupEditorBase).IsAssignableFrom(type))).ToArray();
                if (types.Length != 1) throw new InvalidOperationException("The asset needs exactly one registered document editor, or an already open editor window.");
                windows = new[] { DocumentEditorOpening.Open(document, types[0]) };
            }
            if (windows.Length != 1) throw new InvalidOperationException("More than one editor window is open for this asset; close the extra windows.");
            var session = new Session { Path = path, LastUsed = EditorApplication.timeSinceStartup };
            if (windows[0] is GraphEditorBase graphWindow) session.Graph = graphWindow.BeginEdit();
            else session.Group = ((GroupEditorBase)windows[0]).BeginEdit();
            var id = Guid.NewGuid().ToString("N"); Sessions.Add(id, session);
            return new SuccessResponse("Editing session opened; changes stay in a draft until commit.", new { session_id = id, asset_path = path, kind = session.Graph != null ? "graph" : "group" });
        }

        private static object Types(Session session) => (session.Graph != null ? session.Graph.AvailableTypes : session.Group.AvailableTypes).Select(type =>
        {
            var node = (NodeMenuAttribute)Attribute.GetCustomAttribute(type, typeof(NodeMenuAttribute));
            var entry = (EntryMenuAttribute)Attribute.GetCustomAttribute(type, typeof(EntryMenuAttribute));
            return new { type_id = TypeId(type), name = node?.Name ?? entry?.Name ?? ObjectNames.NicifyVariableName(type.Name), category = node?.Category ?? entry?.Category ?? "" };
        }).ToArray();
        private static string TypeId(Type type) => type.FullName + ", " + type.Assembly.GetName().Name;
        private static string EdgeLabel(GraphEdge edge) => edge.SourceId + ":" + edge.Port + " -> " + edge.TargetId + ":" + edge.TargetPort;
        private static Type FindType(Session session, string id) => (session.Graph != null ? session.Graph.AvailableTypes : session.Group.AvailableTypes).SingleOrDefault(type => TypeId(type) == id)
            ?? throw new ArgumentException("Type ID is not in this document's available types.");

        private static object Inspect(Session session)
        {
            if (session.Graph != null) return new {
                kind = "graph", nodes = session.Graph.Nodes.Select(node => new { id = node.Id, type_id = TypeId(node.Type), title = node.Title,
                    position = new[] { node.Position.x, node.Position.y }, inputs = node.Inputs, outputs = node.Outputs }).ToArray(),
                edges = session.Graph.Edges.Select(edge => new { source_id = edge.SourceId, output_id = edge.Port, target_id = edge.TargetId, input_id = edge.TargetPort }).ToArray(),
                issues = session.Graph.Issues.Select(issue => new { code = issue.Code, message = issue.Message }).ToArray() };
            return new { kind = "group", entries = session.Group.Entries.Select((entry, index) => new { id = entry.Id, type_id = TypeId(entry.Type), name = entry.Name, index }).ToArray() };
        }
        private static object Fields(Session session, string id)
        {
            var fields = session.Graph != null ? session.Graph.Fields(id) : session.Group.Fields(id);
            return fields.Select(field => new { name = field.Name, display_name = field.DisplayName, property_type = field.PropertyType.ToString(),
                value_type = field.ValueType?.FullName, writable = field.IsWritable,
                enum_values = field.ValueType != null && field.ValueType.IsEnum ? Enum.GetNames(field.ValueType) : null,
                value = FieldValue(session, id, field) }).ToArray();
        }
        private static object FieldValue(Session session, string id, EditableFieldInfo field)
        {
            if (!field.IsWritable) return null;
            var value = session.Graph != null ? session.Graph.GetField(id, field.Name) : session.Group.GetField(id, field.Name);
            if (value is UnityEngine.Object obj) return AssetDatabase.GetAssetPath(obj);
            if (value is Enum) return value.ToString();
            if (value is Vector2 v2) return new[] { v2.x, v2.y };
            if (value is Vector3 v3) return new[] { v3.x, v3.y, v3.z };
            if (value is Vector4 v4) return new[] { v4.x, v4.y, v4.z, v4.w };
            if (value is Color color) return new[] { color.r, color.g, color.b, color.a };
            return value;
        }
        private static void SetField(Session session, JObject args)
        {
            var id = Required(args, "item_id"); var name = Required(args, "field");
            var fields = session.Graph != null ? session.Graph.Fields(id) : session.Group.Fields(id);
            var field = fields.SingleOrDefault(item => item.Name == name && item.IsWritable) ?? throw new ArgumentException("Field is absent or not supported for writing.");
            var raw = Required(args, "value_json"); var token = JToken.Parse(raw);
            object value;
            switch (field.PropertyType)
            {
                case SerializedPropertyType.Boolean: if (token.Type != JTokenType.Boolean) throw new ArgumentException("Expected boolean."); value = token.Value<bool>(); break;
                case SerializedPropertyType.Integer: if (token.Type != JTokenType.Integer) throw new ArgumentException("Expected integer."); value = token.Value<int>(); break;
                case SerializedPropertyType.Float: value = FiniteNumber(token); break;
                case SerializedPropertyType.String: if (token.Type != JTokenType.String) throw new ArgumentException("Expected string."); value = token.Value<string>(); break;
                case SerializedPropertyType.Enum:
                    if (token.Type != JTokenType.String || !Enum.IsDefined(field.ValueType, token.Value<string>())) throw new ArgumentException("Expected a named enum value.");
                    value = Enum.Parse(field.ValueType, token.Value<string>()); break;
                case SerializedPropertyType.ObjectReference:
                    if (token.Type == JTokenType.Null) { value = null; break; }
                    if (token.Type != JTokenType.String) throw new ArgumentException("Expected an asset path or null.");
                    value = AssetDatabase.LoadAssetAtPath(token.Value<string>(), field.ValueType);
                    if (value == null) throw new ArgumentException("Asset not found or incompatible with field type."); break;
                case SerializedPropertyType.Vector2: { var n = Numbers(token, 2); value = new Vector2(n[0], n[1]); break; }
                case SerializedPropertyType.Vector3: { var n = Numbers(token, 3); value = new Vector3(n[0], n[1], n[2]); break; }
                case SerializedPropertyType.Vector4: { var n = Numbers(token, 4); value = new Vector4(n[0], n[1], n[2], n[3]); break; }
                case SerializedPropertyType.Color: { var n = Numbers(token, 4); value = new Color(n[0], n[1], n[2], n[3]); break; }
                default: throw new ArgumentException("Unsupported field type.");
            }
            if (session.Graph != null) session.Graph.SetField(id, name, value); else session.Group.SetField(id, name, value);
            session.Changes.Add("Set " + id + "." + name + " to " + token.ToString(Formatting.None));
        }
        private static float[] Numbers(JToken token, int count)
        {
            if (!(token is JArray array) || array.Count != count || array.Any(item => item.Type != JTokenType.Integer && item.Type != JTokenType.Float))
                throw new ArgumentException("Expected an array of " + count + " numbers.");
            return array.Select(FiniteNumber).ToArray();
        }
        private static float FiniteNumber(JToken token)
        {
            if (token == null || token.Type != JTokenType.Integer && token.Type != JTokenType.Float) throw new ArgumentException("Expected a finite number.");
            var number = token.Value<float>();
            if (float.IsNaN(number) || float.IsInfinity(number)) throw new ArgumentException("Expected a finite number.");
            return number;
        }
        private static string Optional(JObject args, string key) => args[key]?.Type == JTokenType.String ? args[key].Value<string>() : null;
        private static string Required(JObject args, string key) => !string.IsNullOrWhiteSpace(Optional(args, key)) ? Optional(args, key) : throw new ArgumentException("Missing string parameter: " + key);
        private static int RequiredInt(JObject args, string key) => args[key]?.Type == JTokenType.Integer ? args[key].Value<int>() : throw new ArgumentException("Missing integer parameter: " + key);
        private static Vector2 Position(JObject args)
        {
            var x = args["x"]; var y = args["y"];
            if (x == null || y == null || (x.Type != JTokenType.Integer && x.Type != JTokenType.Float) || (y.Type != JTokenType.Integer && y.Type != JTokenType.Float)) throw new ArgumentException("Numeric x and y are required.");
            return new Vector2(FiniteNumber(x), FiniteNumber(y));
        }
        private static void RequireGraph(Session session) { if (session.Graph == null) throw new InvalidOperationException("This action requires a graph session."); }
        private static void RequireGroup(Session session) { if (session.Group == null) throw new InvalidOperationException("This action requires a group session."); }
        private static void Expire()
        {
            var now = EditorApplication.timeSinceStartup;
            foreach (var pair in Sessions.Where(pair => now - pair.Value.LastUsed > SessionTimeout).ToArray()) { pair.Value.Dispose(); Sessions.Remove(pair.Key); }
        }
        private static void Clear() { foreach (var session in Sessions.Values) session.Dispose(); Sessions.Clear(); }
    }
}
