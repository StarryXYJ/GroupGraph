using System;
using System.Collections.Generic;
using System.Globalization;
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
    [McpForUnityTool("groupgraph", Description = "Inspect and edit a GroupGraph asset using a staged session. Use begin, types, inspect, fields, extensions, invoke, apply_operations, add_node, insert_entry, set_field, rename, move, connect, disconnect, remove, preview, commit, or cancel.")]
    public static class GroupGraphTool
    {
        public sealed class Parameters
        {
            [ToolParameter("Action: begin, types, inspect, fields, extensions, invoke, apply_operations, add_node, insert_entry, set_field, rename, move, connect, disconnect, remove, preview, commit, cancel.")]
            public string action { get; set; }
            [ToolParameter("For begin: explicit project asset path, e.g. Assets/Example.asset.", Required = false)] public string asset_path { get; set; }
            [ToolParameter("Session ID returned by begin; required for all other actions.", Required = false)] public string session_id { get; set; }
            [ToolParameter("Exact type ID returned by types.", Required = false)] public string type_id { get; set; }
            [ToolParameter("Node or entry ID.", Required = false)] public string item_id { get; set; }
            [ToolParameter("Visible field name returned by fields.", Required = false)] public string field { get; set; }
            [ToolParameter("JSON-encoded field value. Vectors/colors use arrays; object references use a project asset path, a {guid, local_file_id} object, or null.", Required = false)] public string value_json { get; set; }
            [ToolParameter("Entry insertion/reorder index (zero-based).", Required = false)] public int? index { get; set; }
            [ToolParameter("Node position x coordinate.", Required = false)] public float? x { get; set; }
            [ToolParameter("Node position y coordinate.", Required = false)] public float? y { get; set; }
            [ToolParameter("Node title or entry name.", Required = false)] public string name { get; set; }
            [ToolParameter("Source node ID.", Required = false)] public string source_id { get; set; }
            [ToolParameter("Output slot ID.", Required = false)] public string output_id { get; set; }
            [ToolParameter("Target node ID.", Required = false)] public string target_id { get; set; }
            [ToolParameter("Input slot ID.", Required = false)] public string input_id { get; set; }
            [ToolParameter("Ordered draft edit objects. Each has an action, its arguments, and optional alias for add_node or insert_entry. Refer to aliases as @name in item IDs; set_field accepts native value.", Required = false)] public object[] operations { get; set; }
            [ToolParameter("Namespaced business operation returned by extensions, for invoke.", Required = false)] public string operation { get; set; }
            [ToolParameter("Business operation arguments object, for invoke.", Required = false)] public object arguments { get; set; }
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
        private static readonly Dictionary<Type, IGroupGraphMcpDocumentExtension> DocumentExtensions = new Dictionary<Type, IGroupGraphMcpDocumentExtension>();
        private static readonly List<IGroupGraphMcpFieldAdapter> FieldAdapters = new List<IGroupGraphMcpFieldAdapter>();
        private static readonly Dictionary<string, IGroupGraphMcpOperation> Operations = new Dictionary<string, IGroupGraphMcpOperation>(StringComparer.Ordinal);
        private const double SessionTimeout = 900;
        private const int MaxSessions = 16;

        static GroupGraphTool()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
            EditorApplication.quitting += Clear;
            EditorApplication.update += Expire;
            RegisterAttributedExtensions();
        }

        private static void RegisterAttributedExtensions()
        {
            foreach (var type in TypeCache.GetTypesWithAttribute<GroupGraphMcpAutoRegisterAttribute>().OrderBy(type => type.FullName, StringComparer.Ordinal))
            {
                try
                {
                    if (type.IsAbstract || type.ContainsGenericParameters) throw new InvalidOperationException("Extension must be a concrete type.");
                    var instance = Activator.CreateInstance(type, true);
                    if (!(instance is IGroupGraphMcpDocumentExtension) && !(instance is IGroupGraphMcpGraphExtension) &&
                        !(instance is IGroupGraphMcpFieldAdapter) && !(instance is IGroupGraphMcpOperation))
                        throw new InvalidOperationException("Extension does not implement a supported MCP interface.");
                    if (instance is IGroupGraphMcpDocumentExtension document) RegisterDocumentExtension(document);
                    else if (instance is IGroupGraphMcpGraphExtension graph) RegisterGraphExtension(graph);
                    if (instance is IGroupGraphMcpFieldAdapter field) RegisterFieldAdapter(field);
                    if (instance is IGroupGraphMcpOperation operation) RegisterOperation(operation);
                }
                catch (Exception exception) { Debug.LogError($"Could not register GroupGraph MCP extension {type.FullName}: {exception.Message}"); }
            }
        }

        public static void RegisterGraphExtension(IGroupGraphMcpGraphExtension extension)
        {
            if (extension == null || extension.DocumentType == null || !typeof(GraphDocument).IsAssignableFrom(extension.DocumentType))
                throw new ArgumentException("A graph document extension is required.", nameof(extension));
            RegisterDocumentExtension(extension is IGroupGraphMcpDocumentExtension documentExtension
                ? documentExtension : new LegacyGraphExtension(extension));
        }

        private sealed class LegacyGraphExtension : IGroupGraphMcpDocumentExtension
        {
            public IGroupGraphMcpGraphExtension Extension { get; }
            public LegacyGraphExtension(IGroupGraphMcpGraphExtension extension) { Extension = extension; }
            public Type DocumentType => Extension.DocumentType;
            public void Validate(GroupGraphMcpSessionContext context) { }
            public object Preview(GroupGraphMcpSessionContext context) => Extension.Preview(context.Graph, (GraphDocument)context.Document);
            public void Commit(GroupGraphMcpSessionContext context) => Extension.Commit(context.Graph, (GraphDocument)context.Document);
        }

        public static void RegisterDocumentExtension(IGroupGraphMcpDocumentExtension extension)
        {
            var type = extension?.DocumentType;
            if (type == null || !typeof(GraphDocument).IsAssignableFrom(type) && !typeof(GroupDocument).IsAssignableFrom(type))
                throw new ArgumentException("A Graph or Group document extension is required.", nameof(extension));
            Type Implementation(IGroupGraphMcpDocumentExtension value) =>
                value is LegacyGraphExtension legacy ? legacy.Extension.GetType() : value.GetType();
            if (DocumentExtensions.TryGetValue(type, out var previous) &&
                (previous.GetType() != extension.GetType() || Implementation(previous) != Implementation(extension)))
                throw new InvalidOperationException("A different MCP document extension is already registered for " + type.FullName);
            DocumentExtensions[type] = extension;
        }

        public static void RegisterFieldAdapter(IGroupGraphMcpFieldAdapter adapter)
        {
            if (adapter == null) throw new ArgumentNullException(nameof(adapter));
            // Re-registration of the same implementation is idempotent (e.g. editor initialization).
            FieldAdapters.RemoveAll(existing => existing.GetType() == adapter.GetType());
            FieldAdapters.Add(adapter);
        }

        public static void RegisterOperation(IGroupGraphMcpOperation operation)
        {
            if (operation == null || string.IsNullOrWhiteSpace(operation.Name) ||
                !System.Text.RegularExpressions.Regex.IsMatch(operation.Name, @"^[a-zA-Z0-9_]+(?:\.[a-zA-Z0-9_]+)+$"))
                throw new ArgumentException("A namespaced operation name is required.", nameof(operation));
            if (Operations.TryGetValue(operation.Name, out var previous) && previous.GetType() != operation.GetType())
                throw new InvalidOperationException("A different MCP operation is already registered for " + operation.Name);
            Operations[operation.Name] = operation;
        }

        private static Session FindSession(string sessionId)
        {
            if (string.IsNullOrWhiteSpace(sessionId) || !Sessions.TryGetValue(sessionId, out var session))
                throw new InvalidOperationException("Session not found or expired; begin again.");
            session.LastUsed = EditorApplication.timeSinceStartup;
            return session;
        }

        private static GroupGraphMcpSessionContext Context(Session session)
        {
            var document = AssetDatabase.LoadMainAssetAtPath(session.Path) as ScriptableObject;
            bool matches = session.Graph != null
                ? document is GraphDocument graph && session.Graph.Targets(graph)
                : document is GroupDocument group && session.Group.Targets(group);
            if (!matches) throw new InvalidOperationException("The document asset is no longer available.");
            return new GroupGraphMcpSessionContext(session.Path, document, session.Graph, session.Group);
        }

        public static T UseSession<T>(string sessionId, Func<GroupGraphMcpSessionContext, T> action, string change = null)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            var session = FindSession(sessionId);
            var result = action(Context(session));
            if (change != null) session.Changes.Add(change);
            return result;
        }

        /// <summary>Lets an optional business integration inspect or edit the same staged Group session.</summary>
        public static T UseGroupSession<T>(string sessionId, Func<GroupEditSession, T> action, string change = null)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            return UseSession(sessionId, context => action(context.Group ??
                throw new InvalidOperationException("Group editing session required.")), change);
        }

        public static T UseGraphSession<T>(string sessionId, Func<GraphEditSession, GraphDocument, T> action, string change = null)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            return UseSession(sessionId, context => action(context.Graph ??
                throw new InvalidOperationException("Graph editing session required."), (GraphDocument)context.Document), change);
        }

        private static IGroupGraphMcpDocumentExtension Extension(GroupGraphMcpSessionContext context) =>
            DocumentExtensions.TryGetValue(context.Document.GetType(), out var extension) ? extension : null;

        public static object HandleCommand(JObject args)
        {
            try
            {
                if (args == null) throw new ArgumentException("Parameters are required.");
                var action = Required(args, "action");
                if (action == "begin") return Begin(Required(args, "asset_path"));
                var id = Required(args, "session_id");
                var session = FindSession(id);
                switch (action)
                {
                    case "types": return new SuccessResponse("Available types", Types(session));
                    case "inspect": return new SuccessResponse("Draft document", Inspect(session));
                    case "fields": return new SuccessResponse("Fields", Fields(session, Required(args, "item_id")));
                    case "extensions": return new SuccessResponse("Available extensions", DescribeExtensions(Context(session)));
                    case "apply_operations": return ApplyOperations(session, args);
                    case "preview":
                        var previewContext = Context(session);
                        var extension = Extension(previewContext);
                        extension?.Validate(previewContext);
                        return new SuccessResponse("Draft changes", new { changes = session.Changes.ToArray(), document = Inspect(session), extension = extension?.Preview(previewContext) });
                    case "commit":
                        var commitContext = Context(session);
                        var commitExtension = Extension(commitContext);
                        commitContext.ValidateCommit();
                        commitExtension?.Validate(commitContext);
                        if (commitExtension != null) commitExtension.Commit(commitContext);
                        else commitContext.Commit(session.Graph != null ? "MCP edit graph" : "MCP edit group");
                        Sessions.Remove(id); session.Dispose();
                        return new SuccessResponse("Changes applied with Undo. Save the asset in Unity when ready.", new { asset_path = session.Path });
                    case "cancel": Sessions.Remove(id); session.Dispose(); return new SuccessResponse("Draft discarded.");
                    default: return ExecuteEdit(session, action, args);
                }
            }
            catch (Exception exception) { return new ErrorResponse(exception.Message); }
        }

        private static SuccessResponse ExecuteEdit(Session session, string action, JObject args, bool batch = false)
        {
            int changeStart = batch ? session.Changes.Count : 0;
            switch (action)
            {
                    case "invoke": return new SuccessResponse("Business operation completed", InvokeOperation(session, Required(args, "operation"), OperationArguments(args)));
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
                    default: throw new ArgumentException("Unknown action: " + action);
            }
            return new SuccessResponse("Draft updated", new { changes = session.Changes.Skip(changeStart).ToArray() });
        }

        private static object DescribeExtensions(GroupGraphMcpSessionContext context) => new
        {
            document_extension = Extension(context)?.GetType().FullName,
            operations = Operations.Values.Where(operation => operation.CanHandle(context))
                .OrderBy(operation => operation.Name, StringComparer.Ordinal)
                .Select(operation => new { name = operation.Name, description = operation.Description,
                    parameters = operation.Parameters, item_id_arguments = operation.ItemIdArguments }).ToArray()
        };

        private static IGroupGraphMcpOperation FindOperation(GroupGraphMcpSessionContext context, string name)
        {
            if (!Operations.TryGetValue(name, out var operation) || !operation.CanHandle(context))
                throw new ArgumentException("Operation is not available for this document: " + name);
            return operation;
        }

        private static JObject OperationArguments(JObject args)
        {
            if (args["arguments"] == null || args["arguments"].Type == JTokenType.Null) return new JObject();
            return args["arguments"] as JObject ?? throw new ArgumentException("Expected an arguments object.");
        }

        public static object InvokeOperation(string sessionId, string name, JObject arguments) =>
            InvokeOperation(FindSession(sessionId), name, arguments ?? new JObject());

        private static object InvokeOperation(Session session, string name, JObject arguments)
        {
            var context = Context(session);
            var operation = FindOperation(context, name);
            var result = operation.Execute(context, arguments);
            session.Changes.Add(name + " " + arguments.ToString(Formatting.None));
            return result;
        }

        private static object ApplyOperations(Session session, JObject args)
        {
            if (!(args["operations"] is JArray operations) || operations.Count == 0)
                throw new ArgumentException("Expected a non-empty operations array.");
            var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
            var results = new List<object>();
            for (int index = 0; index < operations.Count; index++)
            {
                try
                {
                    if (!(operations[index] is JObject item)) throw new ArgumentException("Expected an operation object.");
                    var step = (JObject)item.DeepClone();
                    var action = Required(step, "action");
                    if (step.Property("session_id") != null)
                        throw new ArgumentException("Batch operations use the outer session_id.");
                    bool creates = action == "add_node" || action == "insert_entry";
                    string alias = null;
                    if (step.Property("alias") != null)
                    {
                        alias = Required(step, "alias");
                        if (!creates || !System.Text.RegularExpressions.Regex.IsMatch(alias, @"^[a-zA-Z0-9_-]+$") || aliases.ContainsKey(alias))
                            throw new ArgumentException("Alias must be unique and belongs to add_node or insert_entry.");
                    }
                    if (action == "invoke")
                    {
                        var operation = FindOperation(Context(session), Required(step, "operation"));
                        var arguments = OperationArguments(step);
                        foreach (var parameter in operation.ItemIdArguments ?? Array.Empty<string>())
                            ResolveAlias(arguments, parameter, aliases);
                    }
                    else
                    {
                        foreach (var parameter in new[] { "item_id", "source_id", "target_id" })
                            ResolveAlias(step, parameter, aliases);
                    }

                    // ExecuteEdit accepts only draft operations, so lifecycle actions cannot appear in a batch.
                    var response = ExecuteEdit(session, action, step, batch: true);
                    if (alias != null)
                        aliases.Add(alias, (string)JObject.FromObject(response.Data)["item_id"]);
                    results.Add(new { index, action, data = response.Data });
                }
                catch (Exception exception)
                {
                    return new ErrorResponse(exception.Message, new
                    {
                        failed_index = index, completed_count = results.Count, results, aliases
                    });
                }
            }
            return new SuccessResponse("Batch applied to draft", new { completed_count = results.Count, results, aliases });
        }

        private static void ResolveAlias(JObject args, string parameter, Dictionary<string, string> aliases)
        {
            var value = Optional(args, parameter);
            if (value == null || !value.StartsWith("@", StringComparison.Ordinal)) return;
            if (!aliases.TryGetValue(value.Substring(1), out var id))
                throw new ArgumentException("Unknown batch alias: " + value);
            args[parameter] = id;
        }

        private static object Begin(string path)
        {
            Expire();
            if (Sessions.Count >= MaxSessions) throw new InvalidOperationException("Too many active sessions; commit or cancel one first.");
            var document = AssetDatabase.LoadMainAssetAtPath(path);
            if (!(document is GraphDocument) && !(document is GroupDocument)) throw new ArgumentException("Asset path must identify a GroupGraph graph or group asset.");
            var session = new Session { Path = path, LastUsed = EditorApplication.timeSinceStartup };
            if (document is GraphDocument graphDocument)
                session.Graph = DocumentEditPolicies.FindGraph(document.GetType())?.BeginEdit(graphDocument);
            else if (document is GroupDocument groupDocument)
                session.Group = DocumentEditPolicies.FindGroup(document.GetType())?.BeginEdit(groupDocument);
            if (session.Graph == null && session.Group == null) BeginWithEditor(document, session);
            var id = Guid.NewGuid().ToString("N"); Sessions.Add(id, session);
            return new SuccessResponse("Editing session opened; changes stay in a draft until commit.", new { session_id = id, asset_path = path, kind = session.Graph != null ? "graph" : "group" });
        }

        private static void BeginWithEditor(UnityEngine.Object document, Session session)
        {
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
            if (windows[0] is GraphEditorBase graphWindow) session.Graph = graphWindow.BeginEdit();
            else session.Group = ((GroupEditorBase)windows[0]).BeginEdit();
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
            var context = Context(session);
            var fields = VisibleFieldContexts(context, id, null);
            return fields.Select(field =>
            {
                var fieldContext = field;
                var info = fieldContext.Field;
                var adapter = FindAdapter(fieldContext);
                return new { name = info.Name, display_name = info.DisplayName, property_type = info.PropertyType.ToString(),
                    value_type = info.ValueType?.FullName, writable = adapter != null || info.IsWritable,
                    enum_values = info.ValueType != null && info.ValueType.IsEnum ? Enum.GetNames(info.ValueType) : null,
                    value = adapter != null ? adapter.Read(fieldContext) : FieldValue(session, id, info),
                    value_schema = adapter != null ? adapter.ValueSchema(fieldContext) : DefaultValueSchema(info), metadata = adapter?.Describe(fieldContext) };
            }).ToArray();
        }

        private static IEnumerable<GroupGraphMcpFieldContext> VisibleFieldContexts(GroupGraphMcpSessionContext context, string id, string parentPath)
        {
            var fields = context.Graph != null ? context.Graph.Fields(id, parentPath) : context.Group.Fields(id, parentPath);
            foreach (var field in fields)
            {
                var fieldContext = new GroupGraphMcpFieldContext(context, id, field);
                yield return fieldContext;
                if (field.IsContainer && FindAdapter(fieldContext) == null)
                    foreach (var child in VisibleFieldContexts(context, id, field.Name)) yield return child;
            }
        }

        internal static GroupGraphMcpFieldContext ResolveField(GroupGraphMcpSessionContext context, string id, string path)
        {
            var parts = (path ?? "").Split('.');
            string parentPath = null;
            GroupGraphMcpFieldContext result = null;
            for (var index = 0; index < parts.Length; index++)
            {
                var fields = context.Graph != null ? context.Graph.Fields(id, parentPath) : context.Group.Fields(id, parentPath);
                var currentPath = parentPath == null ? parts[index] : parentPath + "." + parts[index];
                var field = fields.SingleOrDefault(candidate => candidate.Name == currentPath)
                    ?? throw new ArgumentException("Field is absent: " + path);
                result = new GroupGraphMcpFieldContext(context, id, field);
                if (index < parts.Length - 1 && (!field.IsContainer || FindAdapter(result) != null))
                    throw new ArgumentException("Field is absent: " + path);
                parentPath = field.Name;
            }
            return result;
        }

        private static JObject DefaultValueSchema(EditableFieldInfo field)
        {
            if (!field.IsWritable) return null;
            switch (field.PropertyType)
            {
                case SerializedPropertyType.Boolean: return new JObject { ["type"] = "boolean" };
                case SerializedPropertyType.Integer: return new JObject { ["type"] = "integer" };
                case SerializedPropertyType.Float: return new JObject { ["type"] = "number" };
                case SerializedPropertyType.String: return new JObject { ["type"] = "string" };
                case SerializedPropertyType.Enum: return new JObject { ["type"] = "string", ["enum"] = new JArray(Enum.GetNames(field.ValueType)) };
                case SerializedPropertyType.ObjectReference: return ObjectReferenceSchema();
                case SerializedPropertyType.Vector2: return NumberArraySchema(2);
                case SerializedPropertyType.Vector3: return NumberArraySchema(3);
                case SerializedPropertyType.Vector4: case SerializedPropertyType.Color: return NumberArraySchema(4);
                default: return null;
            }
        }

        private static JObject NumberArraySchema(int length) => new JObject
        {
            ["type"] = "array", ["minItems"] = length, ["maxItems"] = length,
            ["items"] = new JObject { ["type"] = "number" }
        };
        private static IGroupGraphMcpFieldAdapter FindAdapter(GroupGraphMcpFieldContext context)
        {
            var matches = FieldAdapters.Where(adapter => adapter.CanHandle(context)).ToArray();
            if (matches.Length > 1)
                throw new InvalidOperationException("Multiple MCP field adapters match " + context.Field.Name);
            return matches.SingleOrDefault();
        }
        private static object FieldValue(Session session, string id, EditableFieldInfo field)
        {
            if (!field.IsWritable) return null;
            var value = session.Graph != null ? session.Graph.GetField(id, field.Name) : session.Group.GetField(id, field.Name);
            if (value is UnityEngine.Object obj)
            {
                if (AssetDatabase.IsMainAsset(obj)) return AssetDatabase.GetAssetPath(obj);
                if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj, out string guid, out long localId))
                    return new { guid, local_file_id = localId.ToString(CultureInfo.InvariantCulture), asset_path = AssetDatabase.GetAssetPath(obj) };
                return null;
            }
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
            if (args.Property("value") != null && args.Property("value_json") != null)
                throw new ArgumentException("Specify either value or value_json.");
            var token = args.Property("value") != null ? args["value"] : JToken.Parse(Required(args, "value_json"));
            WriteField(session, id, name, token);
        }

        public static void WriteField(string sessionId, string itemId, string fieldName, JToken value) =>
            WriteField(FindSession(sessionId), itemId, fieldName, value ?? JValue.CreateNull());

        private static void WriteField(Session session, string id, string name, JToken token)
        {
            var fieldContext = Context(session).Field(id, name);
            var field = fieldContext.Field;
            var adapter = FindAdapter(fieldContext);
            if (adapter != null)
            {
                adapter.Validate(fieldContext, token);
                adapter.Write(fieldContext, token);
            }
            else
            {
                if (!field.IsWritable) throw new ArgumentException("Field is not supported for writing.");
                fieldContext.SetValue(ParseFieldValue(field, token));
            }
            session.Changes.Add("Set " + id + "." + name + " to " + token.ToString(Formatting.None));
        }

        public static JToken ReadAdaptedField(string sessionId, string itemId, string fieldName)
        {
            var fieldContext = Context(FindSession(sessionId)).Field(itemId, fieldName);
            var adapter = FindAdapter(fieldContext) ?? throw new ArgumentException("No field adapter matches " + fieldName);
            return adapter.Read(fieldContext);
        }

        private static object ParseFieldValue(EditableFieldInfo field, JToken token)
        {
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
                    value = ParseObjectReference(field.ValueType, token); break;
                case SerializedPropertyType.Vector2: { var n = Numbers(token, 2); value = new Vector2(n[0], n[1]); break; }
                case SerializedPropertyType.Vector3: { var n = Numbers(token, 3); value = new Vector3(n[0], n[1], n[2]); break; }
                case SerializedPropertyType.Vector4: { var n = Numbers(token, 4); value = new Vector4(n[0], n[1], n[2], n[3]); break; }
                case SerializedPropertyType.Color: { var n = Numbers(token, 4); value = new Color(n[0], n[1], n[2], n[3]); break; }
                default: throw new ArgumentException("Unsupported field type.");
            }
            return value;
        }
        private static JObject ObjectReferenceSchema() => new JObject
        {
            ["oneOf"] = new JArray(
                new JObject { ["type"] = "null" },
                new JObject { ["type"] = "string", ["description"] = "Project asset path" },
                new JObject
                {
                    ["type"] = "object",
                    ["required"] = new JArray("guid", "local_file_id"),
                    ["properties"] = new JObject
                    {
                        ["guid"] = new JObject { ["type"] = "string" },
                        ["local_file_id"] = new JObject { ["type"] = "string", ["description"] = "Unity local file ID in decimal" },
                        ["asset_path"] = new JObject { ["type"] = "string" }
                    }
                })
        };

        private static UnityEngine.Object ParseObjectReference(Type type, JToken token)
        {
            if (token.Type == JTokenType.Null) return null;
            if (token.Type == JTokenType.String)
                return AssetDatabase.LoadAssetAtPath(token.Value<string>(), type)
                    ?? throw new ArgumentException("Asset not found or incompatible with field type.");
            if (!(token is JObject identity) || identity["guid"]?.Type != JTokenType.String ||
                identity["local_file_id"]?.Type != JTokenType.String ||
                !long.TryParse(identity["local_file_id"].Value<string>(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long localId))
                throw new ArgumentException("Expected an asset path, an object with guid and decimal local_file_id, or null.");

            string guid = identity["guid"].Value<string>();
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!string.IsNullOrEmpty(path))
            {
                var assets = AssetDatabase.LoadAllAssetsAtPath(path).AsEnumerable();
                if (AssetDatabase.LoadMainAssetAtPath(path) is GameObject root)
                    assets = assets.Concat(root.GetComponentsInChildren<Transform>(true).Select(transform => transform.gameObject))
                        .Concat(root.GetComponentsInChildren<Component>(true));
                foreach (var asset in assets)
                {
                    if (asset != null && type.IsInstanceOfType(asset) &&
                        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string assetGuid, out long assetLocalId) &&
                        string.Equals(guid, assetGuid, StringComparison.OrdinalIgnoreCase) && localId == assetLocalId)
                        return asset;
                }
            }
            throw new ArgumentException("Asset identity not found or incompatible with field type.");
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
