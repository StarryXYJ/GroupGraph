using System;
using System.Linq;
using Lumerith.GroupGraph.Editor;
using Lumerith.GroupGraph.Mcp.Editor;
using MCPForUnity.Editor.Helpers;
using MCPForUnity.Editor.Services;
using MCPForUnity.Editor.Tools;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Lumerith.GroupGraph.Mcp.Tests
{
    [Serializable] public abstract class McpEntryBase : EntryData { }
    [Serializable, EntryMenu("Wait", "Timing")] public sealed class McpWait : McpEntryBase { public float Seconds = 1; }
    public sealed class McpGroupWindow : GroupEditorBase { protected override Type EntryBaseType => typeof(McpEntryBase); protected override Type DocumentType => typeof(McpTestGroup); }
    [Serializable] public abstract class McpNodeBase : NodeData { }
    [Serializable] public sealed class McpNode : McpNodeBase { public int Count = 1; public McpTestGroup Target; }
    public enum McpMetadataMode { First, Second }
    [Serializable] public struct McpNestedLeaf
    {
        public int Count;
        public int Conflict;
        public McpMetadataMode Mode;
        public McpTestGroup Target;
        [HideInInspector] public int Hidden;
    }
    [Serializable] public sealed class McpNestedData { public McpNestedLeaf Leaf; public int[] Values = { 1 }; }
    [Serializable] public sealed class McpNestedNode : McpNodeBase { public McpNestedData Settings = new McpNestedData(); }
    [Serializable] public sealed class McpNestedEntry : McpEntryBase { public McpNestedData Settings = new McpNestedData(); }
    [Serializable] public sealed class McpMetadataNode : McpNodeBase
    {
        public bool Enabled; public int Count; public float Amount; public string Text;
        public McpMetadataMode Mode; public Vector2 Offset; public Vector3 Point; public Vector4 Bounds; public Color Tint;
    }
    public sealed class McpGraphWindow : GraphEditorBase { protected override Type NodeBaseType => typeof(McpNodeBase); protected override Type DocumentType => typeof(McpTestGraph); }
    [Serializable] public sealed class McpConflictNode : McpNodeBase { public int Conflict; }

    public sealed class McpToolTests
    {
        private sealed class GroupExtension : IGroupGraphMcpDocumentExtension
        {
            public Type DocumentType => typeof(McpTestGroup);
            public void Validate(GroupGraphMcpSessionContext context) { }
            public object Preview(GroupGraphMcpSessionContext context) => new { count = context.Group.Entries.Count };
            public void Commit(GroupGraphMcpSessionContext context) => context.Commit();
        }
        private sealed class OtherGroupExtension : IGroupGraphMcpDocumentExtension
        {
            public Type DocumentType => typeof(McpTestGroup);
            public void Validate(GroupGraphMcpSessionContext context) { }
            public object Preview(GroupGraphMcpSessionContext context) => null;
            public void Commit(GroupGraphMcpSessionContext context) => context.Commit();
        }
        private class ConflictAdapter : IGroupGraphMcpFieldAdapter
        {
            public bool CanHandle(GroupGraphMcpFieldContext context) => context.Field.Name == "Conflict" && context.Session.Document is McpTestGraph;
            public JObject ValueSchema(GroupGraphMcpFieldContext context) => new JObject { ["type"] = "integer" };
            public object Describe(GroupGraphMcpFieldContext context) => null;
            public JToken Read(GroupGraphMcpFieldContext context) => JToken.FromObject(context.GetValue());
            public void Validate(GroupGraphMcpFieldContext context, JToken value) { }
            public void Write(GroupGraphMcpFieldContext context, JToken value) => context.SetValue(value.Value<int>());
        }
        private sealed class OtherConflictAdapter : ConflictAdapter { }
        private class TestOperation : IGroupGraphMcpOperation
        {
            public string Name => "mcp_test.operation";
            public string Description => "Test registration";
            public JObject Parameters => new JObject { ["type"] = "object" };
            public string[] ItemIdArguments => Array.Empty<string>();
            public bool CanHandle(GroupGraphMcpSessionContext context) => false;
            public object Execute(GroupGraphMcpSessionContext context, JObject arguments) => null;
        }
        private sealed class OtherTestOperation : TestOperation { }

        [GroupGraphMcpAutoRegister]
        private sealed class AutoOperation : IGroupGraphMcpOperation
        {
            public string Name => "mcp_test.automatic";
            public string Description => "Test automatic registration";
            public JObject Parameters => new JObject { ["type"] = "object" };
            public string[] ItemIdArguments => Array.Empty<string>();
            public bool CanHandle(GroupGraphMcpSessionContext context) => context.Document is McpTestGraph;
            public object Execute(GroupGraphMcpSessionContext context, JObject arguments) => new { registered = true };
        }

        [Test]
        public void OperationRegistrationRejectsDifferentOwners()
        {
            GroupGraphTool.RegisterOperation(new TestOperation());
            GroupGraphTool.RegisterOperation(new TestOperation());
            Assert.Throws<InvalidOperationException>(() => GroupGraphTool.RegisterOperation(new OtherTestOperation()));
        }

        private const string Path = "Assets/GroupGraph_Mcp_Test.asset";
        [TearDown] public void Cleanup() { AssetDatabase.DeleteAsset(Path); }
        private static SuccessResponse Call(JObject args)
        {
            var response = CommandRegistry.ExecuteCommand("groupgraph", args, null);
            Assert.IsInstanceOf<SuccessResponse>(response, response is ErrorResponse error ? error.Error : "unknown response");
            return (SuccessResponse)response;
        }
        private static JObject Data(SuccessResponse response) => JObject.FromObject(response.Data);
        private static string TypeId(Type type) => type.FullName + ", " + type.Assembly.GetName().Name;
        private static JObject Step(string action, params (string name, JToken value)[] values)
        {
            var step = new JObject { ["action"] = action };
            foreach (var pair in values) step[pair.name] = pair.value;
            return step;
        }
        private static JObject SessionArgs(string action, string id) => new JObject { ["action"] = action, ["session_id"] = id };
        private static JObject Batch(string id, params JObject[] operations)
        {
            var args = SessionArgs("apply_operations", id);
            args["operations"] = new JArray(operations);
            return args;
        }

        [Test]
        public void AttributedOperationIsAvailableWithoutManualRegistration()
        {
            var graph = ScriptableObject.CreateInstance<McpTestGraph>();
            AssetDatabase.CreateAsset(graph, Path);
            var window = DocumentEditorOpening.Open(graph, typeof(McpGraphWindow));
            string id = null;
            try
            {
                id = (string)Data(Call(new JObject { ["action"] = "begin", ["asset_path"] = Path }))["session_id"];
                var extensions = Data(Call(SessionArgs("extensions", id)));
                Assert.IsTrue(((JArray)extensions["operations"]).Any(operation => (string)operation["name"] == "mcp_test.automatic"));
                var invocation = SessionArgs("invoke", id); invocation["operation"] = "mcp_test.automatic";
                Assert.IsTrue((bool)Data(Call(invocation))["registered"]);
            }
            finally { if (id != null) Call(SessionArgs("cancel", id)); window.Close(); }
        }

        [Test]
        public void CommonFieldSchemasAreGeneratedWithoutAdapters()
        {
            var graph = ScriptableObject.CreateInstance<McpTestGraph>();
            var node = new McpMetadataNode(); graph.AddNode(node);
            AssetDatabase.CreateAsset(graph, Path);
            var window = DocumentEditorOpening.Open(graph, typeof(McpGraphWindow));
            string id = null;
            try
            {
                id = (string)Data(Call(new JObject { ["action"] = "begin", ["asset_path"] = Path }))["session_id"];
                var request = SessionArgs("fields", id); request["item_id"] = node.Id;
                var fields = JArray.FromObject(Call(request).Data);
                JObject Schema(string name) => (JObject)fields.Single(field => (string)field["name"] == name)["value_schema"];
                Assert.AreEqual("boolean", (string)Schema("Enabled")["type"]);
                Assert.AreEqual("integer", (string)Schema("Count")["type"]);
                Assert.AreEqual("number", (string)Schema("Amount")["type"]);
                Assert.AreEqual("string", (string)Schema("Text")["type"]);
                CollectionAssert.AreEqual(new[] { "First", "Second" }, Schema("Mode")["enum"].Values<string>().ToArray());
                foreach (var pair in new[] { ("Offset", 2), ("Point", 3), ("Bounds", 4), ("Tint", 4) })
                {
                    var schema = Schema(pair.Item1);
                    Assert.AreEqual("array", (string)schema["type"]);
                    Assert.AreEqual(pair.Item2, (int)schema["minItems"]);
                    Assert.AreEqual(pair.Item2, (int)schema["maxItems"]);
                    Assert.AreEqual("number", (string)schema["items"]["type"]);
                }
            }
            finally { if (id != null) Call(SessionArgs("cancel", id)); window.Close(); }
        }

        [Test]
        public void NestedGraphFieldsExposeSchemasAndRejectInvalidEditsWithoutChangingDraft()
        {
            GroupGraphTool.RegisterFieldAdapter(new ConflictAdapter());
            GroupGraphTool.RegisterFieldAdapter(new OtherConflictAdapter());
            var graph = ScriptableObject.CreateInstance<McpTestGraph>();
            var node = new McpNestedNode(); graph.AddNode(node);
            AssetDatabase.CreateAsset(graph, Path);
            var target = ScriptableObject.CreateInstance<McpTestGroup>();
            AssetDatabase.AddObjectToAsset(target, graph);
            AssetDatabase.SaveAssets();
            Assert.IsTrue(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(target, out string guid, out long localId));
            var window = DocumentEditorOpening.Open(graph, typeof(McpGraphWindow));
            string id = null;
            try
            {
                id = (string)Data(Call(new JObject { ["action"] = "begin", ["asset_path"] = Path }))["session_id"];
                JObject Fields()
                {
                    var request = SessionArgs("fields", id); request["item_id"] = node.Id;
                    return new JObject(((JArray)JToken.FromObject(Call(request).Data)).Select(field => new JProperty((string)field["name"], field)));
                }
                JObject Set(string field, JToken value) => Step("set_field", ("item_id", node.Id), ("field", field), ("value", value));
                var fields = Fields();
                Assert.AreEqual("integer", (string)fields["Settings.Leaf.Count"]["value_schema"]["type"]);
                Assert.AreEqual("integer", (string)fields["Settings.Leaf.Conflict"]["value_schema"]["type"]);
                CollectionAssert.AreEqual(new[] { "First", "Second" }, fields["Settings.Leaf.Mode"]["value_schema"]["enum"].Values<string>().ToArray());
                Assert.IsNotNull(fields["Settings.Leaf.Target"]["value_schema"]["oneOf"]);
                Assert.IsNull(fields["Settings.Leaf.Hidden"]);
                Assert.IsNull(fields["Settings.Values.Array"]);
                Call(Batch(id,
                    Set("Settings.Leaf.Count", 7), Set("Settings.Leaf.Mode", "Second"),
                    Set("Settings.Leaf.Target", new JObject { ["guid"] = guid, ["local_file_id"] = localId.ToString(System.Globalization.CultureInfo.InvariantCulture) })));
                Assert.IsInstanceOf<ErrorResponse>(CommandRegistry.ExecuteCommand("groupgraph", Batch(id, Set("Settings.Leaf.Count", "invalid")), null));
                Assert.IsInstanceOf<ErrorResponse>(CommandRegistry.ExecuteCommand("groupgraph", Batch(id, Set("Settings.Leaf.Hidden", 9)), null));
                Assert.IsInstanceOf<ErrorResponse>(CommandRegistry.ExecuteCommand("groupgraph", Batch(id, Set("Settings.Values.Array", 9)), null));
                fields = Fields();
                Assert.AreEqual(7, (int)fields["Settings.Leaf.Count"]["value"]);
                Assert.AreEqual("Second", (string)fields["Settings.Leaf.Mode"]["value"]);
                Assert.AreEqual(guid, (string)fields["Settings.Leaf.Target"]["value"]["guid"]);
                Assert.AreEqual(0, node.Settings.Leaf.Count);
                Call(SessionArgs("commit", id)); id = null;
                var committed = (McpNestedNode)graph.Nodes.Single();
                Assert.AreEqual(7, committed.Settings.Leaf.Count);
                Assert.AreEqual(McpMetadataMode.Second, committed.Settings.Leaf.Mode);
                Assert.AreSame(target, committed.Settings.Leaf.Target);
            }
            finally { if (id != null) Call(SessionArgs("cancel", id)); window.Close(); }
        }

        [Test]
        public void NestedGroupFieldsRespectCancelAndCommit()
        {
            var group = ScriptableObject.CreateInstance<McpTestGroup>();
            AssetDatabase.CreateAsset(group, Path);
            var window = DocumentEditorOpening.Open(group, typeof(McpGroupWindow));
            string id = null;
            try
            {
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    id = (string)Data(Call(new JObject { ["action"] = "begin", ["asset_path"] = Path }))["session_id"];
                    var result = Data(Call(Batch(id,
                        Step("insert_entry", ("type_id", TypeId(typeof(McpNestedEntry))), ("index", 0), ("alias", "entry")),
                        Step("set_field", ("item_id", "@entry"), ("field", "Settings.Leaf.Count"), ("value", 12)))));
                    var request = SessionArgs("fields", id); request["item_id"] = (string)result["aliases"]["entry"];
                    Assert.AreEqual(12, (int)JToken.FromObject(Call(request).Data).Single(field => (string)field["name"] == "Settings.Leaf.Count")["value"]);
                    Assert.IsEmpty(group.Entries);
                    Call(SessionArgs(attempt == 0 ? "cancel" : "commit", id)); id = null;
                    if (attempt == 0) Assert.IsEmpty(group.Entries);
                }
                Assert.AreEqual(12, ((McpNestedEntry)group.Entries.Single()).Settings.Leaf.Count);
            }
            finally { if (id != null) Call(SessionArgs("cancel", id)); window.Close(); }
        }

        [Test]
        public void ObjectReferenceRoundTripsExactSubasset()
        {
            var graph = ScriptableObject.CreateInstance<McpTestGraph>();
            var node = new McpNode();
            graph.AddNode(node);
            AssetDatabase.CreateAsset(graph, Path);
            var first = ScriptableObject.CreateInstance<McpTestGroup>();
            var second = ScriptableObject.CreateInstance<McpTestGroup>();
            first.name = "First"; second.name = "Second";
            AssetDatabase.AddObjectToAsset(first, graph);
            AssetDatabase.AddObjectToAsset(second, graph);
            AssetDatabase.SaveAssets();
            Assert.IsTrue(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(second, out string guid, out long localId));
            var window = DocumentEditorOpening.Open(graph, typeof(McpGraphWindow));
            string id = null;
            try
            {
                id = (string)Data(Call(new JObject { ["action"] = "begin", ["asset_path"] = Path }))["session_id"];
                var set = SessionArgs("set_field", id);
                set["item_id"] = node.Id; set["field"] = "Target";
                set["value_json"] = new JObject { ["guid"] = guid, ["local_file_id"] = localId.ToString(System.Globalization.CultureInfo.InvariantCulture) }.ToString();
                Call(set);
                var fields = SessionArgs("fields", id); fields["item_id"] = node.Id;
                var value = JToken.FromObject(Call(fields).Data).Single(field => (string)field["name"] == "Target")["value"];
                Assert.AreEqual(guid, (string)value["guid"]);
                Assert.AreEqual(localId.ToString(System.Globalization.CultureInfo.InvariantCulture), (string)value["local_file_id"]);
                Assert.IsNull(node.Target);
                Call(SessionArgs("preview", id));
                Call(SessionArgs("commit", id)); id = null;
                Assert.AreSame(second, ((McpNode)graph.Nodes.Single()).Target);
            }
            finally
            {
                if (id != null) Call(SessionArgs("cancel", id));
                window.Close();
            }
        }

        [Test]
        public void GraphBatch_ResolvesAliasesAndPreservesSuccessOnFailure()
        {
            var graph = ScriptableObject.CreateInstance<McpTestGraph>();
            AssetDatabase.CreateAsset(graph, Path);
            var window = DocumentEditorOpening.Open(graph, typeof(McpGraphWindow));
            string id = null;
            try
            {
                id = (string)Data(Call(new JObject { ["action"] = "begin", ["asset_path"] = Path }))["session_id"];
                JObject Add(string alias) => Step("add_node", ("type_id", TypeId(typeof(McpNode))), ("x", 0), ("y", 5), ("alias", alias));
                var failed = CommandRegistry.ExecuteCommand("groupgraph", Batch(id, Add("a"), Add("b"),
                    Step("connect", ("source_id", "@a"), ("target_id", "@b"), ("output_id", "next"), ("input_id", "in")),
                    Step("set_field", ("item_id", "@a"), ("field", "Count"), ("value", 7)),
                    Step("rename", ("item_id", "@missing"), ("name", "invalid")), Add("c")), null);
                Assert.IsInstanceOf<ErrorResponse>(failed);
                var data = JObject.FromObject(((ErrorResponse)failed).Data);
                Assert.AreEqual(4, (int)data["failed_index"]);
                Assert.AreEqual(4, (int)data["completed_count"]);
                Assert.AreEqual(2, ((JObject)data["aliases"]).Count);
                Assert.AreEqual(4, ((JArray)data["results"]).Count);
                Assert.IsEmpty(graph.Nodes);
                var draft = Data(Call(SessionArgs("inspect", id)));
                Assert.AreEqual(2, ((JArray)draft["nodes"]).Count);
                Assert.AreEqual(1, ((JArray)draft["edges"]).Count);
                string a = (string)data["aliases"]["a"];
                var fields = SessionArgs("fields", id); fields["item_id"] = a;
                Assert.AreEqual(7, (int)JToken.FromObject(Call(fields).Data).Single(field => (string)field["name"] == "Count")["value"]);
                // Lifecycle operations cannot be smuggled into a batch.
                Assert.IsInstanceOf<ErrorResponse>(CommandRegistry.ExecuteCommand("groupgraph", Batch(id, Step("commit")), null));
                Assert.IsEmpty(graph.Nodes);
                Call(SessionArgs("preview", id)); Call(SessionArgs("commit", id)); id = null;
                Assert.AreEqual(2, graph.Nodes.Count);
                Assert.AreEqual(7, graph.Nodes.OfType<McpNode>().Single(node => node.Id == a).Count);
            }
            finally { if (id != null) Call(SessionArgs("cancel", id)); window.Close(); }
        }

        [Test]
        public void GroupBatch_UsesDocumentExtensionAndCommitsOrCancels()
        {
            GroupGraphTool.RegisterDocumentExtension(new GroupExtension());
            Assert.Throws<InvalidOperationException>(() => GroupGraphTool.RegisterDocumentExtension(new OtherGroupExtension()));
            var group = ScriptableObject.CreateInstance<McpTestGroup>();
            AssetDatabase.CreateAsset(group, Path);
            var window = DocumentEditorOpening.Open(group, typeof(McpGroupWindow));
            string id = null;
            try
            {
                string Begin() => (string)Data(Call(new JObject { ["action"] = "begin", ["asset_path"] = Path }))["session_id"];
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    id = Begin();
                    var result = Data(Call(Batch(id,
                        Step("insert_entry", ("type_id", TypeId(typeof(McpWait))), ("index", 0), ("alias", "wait")),
                        Step("set_field", ("item_id", "@wait"), ("field", "Seconds"), ("value", 3.5)),
                        Step("rename", ("item_id", "@wait"), ("name", "@literal")))));
                    Assert.AreEqual(3, (int)result["completed_count"]);
                    Assert.IsEmpty(group.Entries);
                    Assert.AreEqual(1, (int)Data(Call(SessionArgs("preview", id)))["extension"]["count"]);
                    Call(SessionArgs(attempt == 0 ? "cancel" : "commit", id)); id = null;
                }
                Assert.AreEqual(3.5f, ((McpWait)group.Entries.Single()).Seconds);
                Assert.AreEqual("@literal", group.Entries.Single().Name);
            }
            finally { if (id != null) Call(SessionArgs("cancel", id)); window.Close(); }
        }

        [Test]
        public void MatchingFieldAdapterConflictIsReported()
        {
            GroupGraphTool.RegisterFieldAdapter(new ConflictAdapter());
            GroupGraphTool.RegisterFieldAdapter(new OtherConflictAdapter());
            var graph = ScriptableObject.CreateInstance<McpTestGraph>();
            AssetDatabase.CreateAsset(graph, Path);
            var node = new McpConflictNode(); graph.AddNode(node);
            var window = DocumentEditorOpening.Open(graph, typeof(McpGraphWindow));
            string id = null;
            try
            {
                id = (string)Data(Call(new JObject { ["action"] = "begin", ["asset_path"] = Path }))["session_id"];
                var fields = SessionArgs("fields", id); fields["item_id"] = node.Id;
                var result = CommandRegistry.ExecuteCommand("groupgraph", fields, null);
                Assert.IsInstanceOf<ErrorResponse>(result);
                StringAssert.Contains("Multiple MCP field adapters", ((ErrorResponse)result).Error);
                var write = Step("set_field", ("session_id", id), ("item_id", node.Id), ("field", "Conflict"), ("value_json", "4"));
                Assert.IsInstanceOf<ErrorResponse>(CommandRegistry.ExecuteCommand("groupgraph", write, null));
                Assert.AreEqual(0, node.Conflict);
            }
            finally { if (id != null) Call(SessionArgs("cancel", id)); window.Close(); }
        }

        [Test]
        public void GraphCommandsUseSlotRulesAndRejectStaleCommit()
        {
            var graph = ScriptableObject.CreateInstance<McpTestGraph>();
            AssetDatabase.CreateAsset(graph, Path);
            var window = DocumentEditorOpening.Open(graph, typeof(McpGraphWindow));
            try
            {
                var id = (string)Data(Call(new JObject { ["action"] = "begin", ["asset_path"] = Path }))["session_id"];
                var types = (JArray)JToken.FromObject(Call(new JObject { ["action"] = "types", ["session_id"] = id }).Data);
                var typeId = (string)types.Single(item => ((string)item["type_id"]).StartsWith(typeof(McpNode).FullName + ","))["type_id"];
                Func<string> add = () => (string)Data(Call(new JObject { ["action"] = "add_node", ["session_id"] = id, ["type_id"] = typeId, ["x"] = 0, ["y"] = 5 }))["item_id"];
                var a = add(); var b = add();
                var invalid = CommandRegistry.ExecuteCommand("groupgraph", new JObject { ["action"] = "connect", ["session_id"] = id, ["source_id"] = a, ["output_id"] = "missing", ["target_id"] = b, ["input_id"] = "in" }, null);
                Assert.IsInstanceOf<ErrorResponse>(invalid);
                Call(new JObject { ["action"] = "connect", ["session_id"] = id, ["source_id"] = a, ["output_id"] = "next", ["target_id"] = b, ["input_id"] = "in" });
                var state = Data(Call(new JObject { ["action"] = "inspect", ["session_id"] = id }));
                Assert.AreEqual(2, ((JArray)state["nodes"]).Count);
                Assert.AreEqual(1, ((JArray)state["edges"]).Count);
                Assert.AreEqual(0, graph.Nodes.Count);
                graph.AddNode(new McpNode());
                Assert.IsInstanceOf<ErrorResponse>(CommandRegistry.ExecuteCommand("groupgraph", new JObject { ["action"] = "commit", ["session_id"] = id }, null));
                Assert.AreEqual(1, graph.Nodes.Count);
                Call(new JObject { ["action"] = "cancel", ["session_id"] = id });
            }
            finally { window.Close(); }
        }

        [Test]
        public void ProviderDiscoversToolAndGroupCanBeEditedAndUndone()
        {
            var metadata = new ToolDiscoveryService().DiscoverAllTools().Single(tool => tool.Name == "groupgraph");
            Assert.IsTrue(metadata.Parameters.Any(parameter => parameter.Name == "action"));
            var group = ScriptableObject.CreateInstance<McpTestGroup>();
            AssetDatabase.CreateAsset(group, Path);
            var window = DocumentEditorOpening.Open(group, typeof(McpGroupWindow));
            try
            {
                var id = (string)Data(Call(new JObject { ["action"] = "begin", ["asset_path"] = Path }))["session_id"];
                var types = (JArray)JToken.FromObject(Call(new JObject { ["action"] = "types", ["session_id"] = id }).Data);
                var typeId = (string)types.Single(item => (string)item["name"] == "Wait")["type_id"];
                var item = (string)Data(Call(new JObject { ["action"] = "insert_entry", ["session_id"] = id, ["type_id"] = typeId, ["index"] = 0 }))["item_id"];
                Call(new JObject { ["action"] = "set_field", ["session_id"] = id, ["item_id"] = item, ["field"] = "Seconds", ["value_json"] = "2.5" });
                Assert.AreEqual(0, group.Entries.Count);
                var preview = Data(Call(new JObject { ["action"] = "preview", ["session_id"] = id }));
                Assert.AreEqual(2, ((JArray)preview["changes"]).Count);
                Call(new JObject { ["action"] = "commit", ["session_id"] = id });
                Assert.AreEqual(2.5f, ((McpWait)group.Entries.Single()).Seconds);
                Undo.FlushUndoRecordObjects(); Undo.PerformUndo();
                Assert.IsEmpty(group.Entries);
                Assert.IsInstanceOf<ErrorResponse>(CommandRegistry.ExecuteCommand("groupgraph", new JObject { ["action"] = "inspect", ["session_id"] = id }, null));
            }
            finally { window.Close(); }
        }
    }
}
