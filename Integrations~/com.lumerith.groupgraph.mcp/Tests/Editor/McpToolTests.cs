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
    [Serializable] public sealed class McpNode : McpNodeBase { public int Count = 1; }
    public sealed class McpGraphWindow : GraphEditorBase { protected override Type NodeBaseType => typeof(McpNodeBase); protected override Type DocumentType => typeof(McpTestGraph); }

    public sealed class McpToolTests
    {
        private const string Path = "Assets/GroupGraph_Mcp_Test.asset";
        [TearDown] public void Cleanup() { AssetDatabase.DeleteAsset(Path); }
        private static SuccessResponse Call(JObject args)
        {
            var response = CommandRegistry.ExecuteCommand("groupgraph", args, null);
            Assert.IsInstanceOf<SuccessResponse>(response, response is ErrorResponse error ? error.Error : "unknown response");
            return (SuccessResponse)response;
        }
        private static JObject Data(SuccessResponse response) => JObject.FromObject(response.Data);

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
