using System;
using System.Collections;
using System.Linq;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.TestTools;
using UnityEditor.Experimental.GraphView;
using UnityEngine.Scripting.APIUpdating;
using Lumerith.GroupGraph.Editor;

namespace Lumerith.GroupGraph.Tests
{
    [Serializable] public abstract class TestNodeBase : NodeData { }
    [Serializable] public sealed class TestPayload { public int Value = 314; }
    [Serializable] public sealed class TestNode : TestNodeBase { public int Value = 7; public UnityEngine.Object Reference; [SerializeReference] public TestPayload Payload; }
    [Serializable, HideFromGroupGraphMenu] public sealed class HiddenTestNode : TestNodeBase { }
    [Serializable, MovedFrom(true, "Lumerith.GroupGraph.Tests", "Lumerith.GroupGraph.Tests", "LegacyMovedNode")]
    public sealed class RenamedNode : TestNodeBase { public int Value = 42; }
    [Serializable] public sealed class InvalidPortsNode : TestNodeBase { public override System.Collections.Generic.IEnumerable<string> OutputPorts => new[] { "", "next", "next" }; }
    [Serializable] public sealed class DynamicPortNode : TestNodeBase
    {
        public bool Extra;
        public override System.Collections.Generic.IEnumerable<string> OutputPorts => Extra ? new[] { "next", "extra" } : new[] { "next" };
    }
    [Serializable] public sealed class MultipleOutputNode : TestNodeBase
    {
        public override System.Collections.Generic.IEnumerable<string> OutputPorts => new[] { "first", "allowed" };
    }
    [Serializable] public sealed class SlotTestNode : TestNodeBase
    {
        public bool Block;
        public bool Extra = true;
        private static readonly Slot First = new Slot("first", "First", true, (owner, other, slot) => !((SlotTestNode)owner).Block);
        private static readonly Slot Second = new Slot("second", "Second");
        private static readonly Slot Output = new Slot("out", "Output");
        public override System.Collections.Generic.IEnumerable<Slot> InputSlots => Extra ? new[] { First, Second } : new[] { First };
        public override System.Collections.Generic.IEnumerable<Slot> OutputSlots => new[] { Output };
    }
    [Serializable] public sealed class CustomInspectorNode : TestNodeBase { [Header("Settings")] public int Amount = 2; }
    [Serializable] public sealed class StatefulNode : TestNodeBase { }
    [NodeInspector(typeof(StatefulNode))]
    public sealed class StatefulNodeInspector : NodeInspector
    {
        public static int Closed;
        public int State;
        public override void OnClose() { Closed++; }
    }
    [NodeInspector(typeof(CustomInspectorNode))]
    public sealed class CustomInspectorNodeEditor : NodeInspector { }
    [Serializable, NodeMenu("Labeled Node", "Tools/Testing")] public sealed class CategorizedTestNode : TestNodeBase { }
    [Serializable] public sealed class ReferenceNode : TestNodeBase, ICopyReferenceRemapper
    {
        public string TargetId;
        public bool Fail;
        public void RemapCopiedReferences(CopyReferenceMap references)
        {
            if (Fail) throw new InvalidOperationException("Remapping failed");
            if (references.TryGetNodeId(TargetId, out var mapped)) TargetId = mapped;
        }
    }
    [Serializable] public abstract class OtherNodeBase : NodeData { }
    [Serializable] public sealed class OtherNode : OtherNodeBase { }
    [Serializable] public abstract class TestEntryBase : EntryData { }
    public enum TestMode { Start = 2, Stop = 7 }
    [Serializable] public sealed class TestEntry : TestEntryBase { public string Text = "example"; public TestMode Mode; public TestGroup Target; [SerializeReference] public TestPayload Payload; }
    [Serializable, HideFromGroupGraphMenu] public sealed class HiddenTestEntry : TestEntryBase { }
    [Serializable] public sealed class ReferenceEntry : TestEntryBase, ICopyReferenceRemapper
    {
        public string ReferenceId;
        public void RemapCopiedReferences(CopyReferenceMap references)
        {
            if (references.TryGetEntryId(ReferenceId, out var mapped)) ReferenceId = mapped;
        }
    }
    [Serializable, EntryMenu("Labeled Entry", "Tools/Testing")] public sealed class CategorizedTestEntry : TestEntryBase { [Header("Settings")] public int Amount; }
    [Serializable] public sealed class StatefulEntry : TestEntryBase { }
    [EntryInspector(typeof(StatefulEntry))]
    public sealed class StatefulEntryInspector : EntryInspector
    {
        public static int Closed;
        public int State;
        public override void OnClose() { Closed++; }
    }
    [EntryInspector(typeof(CategorizedTestEntry))]
    public sealed class CategorizedTestEntryInspector : EntryInspector { }
    public sealed class TestGraphWindow : GraphEditorBase
    {
        protected override Type NodeBaseType => typeof(TestNodeBase);
        protected override Type DocumentType => typeof(TestGraph);
        public void SetIndicator(string id, string label, Color color) => SetNodeIndicator(id, label, color);
    }
    public sealed class StyledGraphWindow : GraphEditorBase
    {
        public bool Custom = true;
        protected override Type NodeBaseType => typeof(TestNodeBase);
        protected override Type DocumentType => typeof(TestGraph);
        protected override Color? GetNodeColor(NodeData node) => Custom ? Color.red : (Color?)null;
        protected override Color? GetSlotColor(NodeData node, Slot slot, bool isInput) => Custom ? Color.green : (Color?)null;
        protected override Color? GetEdgeColor(NodeData source, Slot output, NodeData target, Slot input) => Custom ? Color.blue : (Color?)null;
        public void RefreshForTest() => RefreshGraphStyles();
        public void SetIndicatorForTest(string id, string text, Color color) => SetNodeIndicator(id, text, color);
    }
    public sealed class TestGroupWindow : GroupEditorBase
    {
        protected override Type EntryBaseType => typeof(TestEntryBase);
        protected override Type DocumentType => typeof(TestGroup);
    }
    public sealed class FilteredGraphWindow : GraphEditorBase
    {
        protected override Type NodeBaseType => typeof(TestNodeBase);
        protected override Type DocumentType => typeof(TestGraph);
        protected override bool CanConnect(NodeData source, string port, NodeData target) =>
            source is TestNode && target is CategorizedTestNode && port == "next" ||
            source is MultipleOutputNode && target is TestNode && port == "allowed";
    }

    public sealed class PolicyTestGroup : GroupDocument { }
    public sealed class ConflictPolicyTestGroup : GroupDocument { }
    internal class LimitedEntryPolicy : GroupDocumentEditPolicy
    {
        public override Type DocumentType => typeof(PolicyTestGroup);
        public override Type EntryBaseType => typeof(TestEntryBase);
        public override bool CanCreateEntry(GroupDocument document, Type entryType) =>
            entryType != typeof(TestEntry) || !document.Entries.OfType<TestEntry>().Any();
    }
    internal class ConflictEntryPolicy : LimitedEntryPolicy
    {
        public override Type DocumentType => typeof(ConflictPolicyTestGroup);
    }
    internal sealed class OtherConflictEntryPolicy : ConflictEntryPolicy { }

    public sealed class GraphFoundationTests
    {
        [Test]
        public void GroupDocumentPolicySeesDraftAndRejectsConflictingRegistrations()
        {
            Assert.Throws<InvalidOperationException>(() => DocumentEditPolicies.FindGroup(typeof(ConflictPolicyTestGroup)));
            var group = ScriptableObject.CreateInstance<PolicyTestGroup>();
            try
            {
                var entry = new TestEntry();
                group.AddEntry(entry);
                var policy = DocumentEditPolicies.FindGroup(typeof(PolicyTestGroup));
                Assert.IsNotNull(policy);
                using (var edit = policy.BeginEdit(group))
                {
                    Assert.IsFalse(edit.AvailableTypes.Contains(typeof(TestEntry)));
                    edit.RemoveEntry(entry.Id);
                    Assert.IsTrue(edit.AvailableTypes.Contains(typeof(TestEntry)));
                    edit.InsertEntry(typeof(TestEntry), 0);
                    Assert.IsFalse(edit.AvailableTypes.Contains(typeof(TestEntry)));
                    Assert.AreEqual(entry.Id, group.Entries.Single().Id);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(group); }
        }

        [Test]
        public void DocumentWindows_SelectExistingItemsWithoutChangingDocuments()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>(); var group = ScriptableObject.CreateInstance<TestGroup>();
            var graphWindow = ScriptableObject.CreateInstance<TestGraphWindow>(); var groupWindow = ScriptableObject.CreateInstance<TestGroupWindow>();
            try
            {
                var node = new TestNode(); graph.AddNode(node);
                var first = new TestEntry(); var second = new TestEntry(); group.AddEntry(first); group.AddEntry(second);
                graphWindow.OpenDocument(graph); groupWindow.OpenDocument(group);
                Assert.IsTrue(graphWindow.SelectNode(node.Id)); Assert.AreEqual(node.Id, graphWindow.SelectedNodeId);
                Assert.IsFalse(graphWindow.SelectNode("missing")); Assert.AreEqual(node.Id, graphWindow.SelectedNodeId);
                Assert.IsTrue(groupWindow.SelectEntry(second.Id)); Assert.AreEqual(second.Id, groupWindow.SelectedEntryId);
                Assert.IsFalse(groupWindow.SelectEntry("missing")); Assert.AreEqual(second.Id, groupWindow.SelectedEntryId);
                Assert.AreEqual(2, group.Entries.Count);
            }
            finally { UnityEngine.Object.DestroyImmediate(graphWindow); UnityEngine.Object.DestroyImmediate(groupWindow); UnityEngine.Object.DestroyImmediate(graph); UnityEngine.Object.DestroyImmediate(group); }
        }

        [Test]
        public void NodeIndicatorUpdatesAndSurvivesCanvasRebuild()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            var window = ScriptableObject.CreateInstance<TestGraphWindow>();
            try
            {
                var node = new TestNode { Title = "Node" };
                graph.AddNode(node);
                window.OpenDocument(graph);
                window.SetIndicator(node.Id, "Running", Color.blue);
                Assert.That(window.rootVisualElement.Query<UnityEditor.Experimental.GraphView.Node>().ToList().Any(view => view.title == "Node  [Running]"));
                window.OpenDocument(graph);
                Assert.That(window.rootVisualElement.Query<UnityEditor.Experimental.GraphView.Node>().ToList().Any(view => view.title == "Node  [Running]"));
                window.SetIndicator(null, null, Color.clear);
                Assert.That(window.rootVisualElement.Query<UnityEditor.Experimental.GraphView.Node>().ToList().Any(view => view.title == "Node"));
            }
            finally { UnityEngine.Object.DestroyImmediate(window); UnityEngine.Object.DestroyImmediate(graph); }
        }

        private string _graphPath;
        private string _groupPath;

        [UnityTest]
        public IEnumerator StylesRefreshWithoutChangingGraphOrSelection()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            var first = new TestNode { Title = "First" };
            var second = new TestNode { Title = "Second" };
            graph.AddNode(first); graph.AddNode(second);
            graph.AddEdge(new GraphEdge(first.Id, "next", second.Id));
            var window = ScriptableObject.CreateInstance<StyledGraphWindow>();
            window.Show(); window.OpenDocument(graph);
            try
            {
                yield return null;
                var canvas = window.rootVisualElement.Q<GraphView>();
                var nodes = canvas.graphElements.OfType<Node>().ToDictionary(node => node.title);
                var source = nodes["First"];
                var port = source.outputContainer.Query<Port>().ToList().Single();
                var edge = canvas.edges.ToList().Single();
                Assert.AreEqual(Color.red, source.titleContainer.style.backgroundColor.value);
                Assert.AreEqual(Color.green, port.portColor);
                Assert.IsTrue(edge.UpdateEdgeControl());
                Assert.AreEqual(Color.blue, edge.edgeControl.outputColor);
                Assert.AreEqual(Color.blue, edge.edgeControl.inputColor);
                canvas.AddToSelection(edge);
                Assert.AreEqual(edge.selectedColor, edge.edgeControl.outputColor);
                canvas.RemoveFromSelection(edge);
                Assert.AreEqual(Color.blue, edge.edgeControl.outputColor);
                canvas.AddToSelection(source);
                window.SetIndicatorForTest(first.Id, "Running", Color.yellow);
                Assert.AreEqual(Color.yellow, source.titleContainer.style.backgroundColor.value);
                window.SetIndicatorForTest(null, null, Color.clear);
                Assert.AreEqual(Color.red, source.titleContainer.style.backgroundColor.value);
                window.Custom = false; window.RefreshForTest();
                Assert.That(canvas.selection, Does.Contain(source));
                Assert.AreEqual(StyleKeyword.Null, source.titleContainer.style.backgroundColor.keyword);
                Assert.AreNotEqual(Color.green, port.portColor);
                Assert.IsTrue(edge.UpdateEdgeControl());
                Assert.AreEqual(port.portColor, edge.edgeControl.outputColor);
                Assert.AreEqual(1, graph.Edges.Count);
            }
            finally { window.Close(); UnityEngine.Object.DestroyImmediate(graph); }
        }

        [SetUp]
        public void SetUp()
        {
            _graphPath = AssetDatabase.GenerateUniqueAssetPath("Assets/GroupGraph_Test_Graph.asset");
            _groupPath = AssetDatabase.GenerateUniqueAssetPath("Assets/GroupGraph_Test_Group.asset");
        }

        [TearDown]
        public void CleanUp()
        {
            AssetDatabase.DeleteAsset(_graphPath);
            AssetDatabase.DeleteAsset(_groupPath);
        }

        [Test]
        public void DragSearchFiltersBothDirectionsAndCreatesAnUndoableConnection()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            FilteredGraphWindow window = null;
            try
            {
                var origin = new TestNode();
                graph.AddNode(origin);
                window = (FilteredGraphWindow)DocumentEditorOpening.Open(graph, typeof(FilteredGraphWindow));
                var canvas = window.rootVisualElement.Q<UnityEditor.Experimental.GraphView.GraphView>();
                var view = canvas.graphElements.OfType<UnityEditor.Experimental.GraphView.Node>().Single();
                var show = canvas.GetType().GetMethod("ShowConnectedNodeMenu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var field = typeof(GraphEditorBase).GetField("_nodeSearch", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var context = new UnityEditor.Experimental.GraphView.SearchWindowContext(Vector2.zero);
                show.Invoke(canvas, new object[] { view.outputContainer.Q<UnityEditor.Experimental.GraphView.Port>(), Vector2.zero });
                var search = (UnityEditor.Experimental.GraphView.ISearchWindowProvider)field.GetValue(window);
                var choices = search.CreateSearchTree(context).Where(item => item.userData != null).ToArray();
                CollectionAssert.AreEquivalent(new[] { typeof(CategorizedTestNode) }, choices.Select(item => CandidateType(item.userData)));
                search.OnSelectEntry(choices.Single(), context);
                Assert.AreEqual(2, graph.Nodes.Count);
                Assert.AreEqual(origin.Id, graph.Edges.Single().SourceId);
                Assert.AreEqual(graph.Nodes[1].Id, graph.Edges.Single().TargetId);
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                Assert.AreEqual(1, graph.Nodes.Count);
                Assert.IsEmpty(graph.Edges);

                // A candidate's actual output keys determine input-side compatibility.
                var testInput = canvas.graphElements.OfType<UnityEditor.Experimental.GraphView.Node>().Single().inputContainer.Q<UnityEditor.Experimental.GraphView.Port>();
                show.Invoke(canvas, new object[] { testInput, Vector2.zero });
                search = (UnityEditor.Experimental.GraphView.ISearchWindowProvider)field.GetValue(window);
                choices = search.CreateSearchTree(context).Where(item => item.userData != null).ToArray();
                CollectionAssert.AreEquivalent(new[] { typeof(MultipleOutputNode) }, choices.Select(item => CandidateType(item.userData)));
                search.OnSelectEntry(choices.Single(), context);
                Assert.AreEqual("allowed", graph.Edges.Single().Port);
                Assert.AreEqual(origin.Id, graph.Edges.Single().TargetId);
                Assert.IsInstanceOf<MultipleOutputNode>(graph.Nodes.Single(node => node.Id == graph.Edges.Single().SourceId));
            }
            finally { if (window != null) window.Close(); UnityEngine.Object.DestroyImmediate(graph); }
        }

        private static Type CandidateType(object candidate) => ((NodeData)candidate.GetType().GetField("Node").GetValue(candidate)).GetType();

        [Test]
        public void NormalPortDropHonorsConnectionPolicyAndRejectsDuplicates()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            FilteredGraphWindow window = null;
            try
            {
                graph.AddNode(new TestNode { Title = "Source" });
                graph.AddNode(new CategorizedTestNode { Title = "Allowed" });
                graph.AddNode(new TestNode { Title = "Rejected" });
                window = (FilteredGraphWindow)DocumentEditorOpening.Open(graph, typeof(FilteredGraphWindow));
                var canvas = window.rootVisualElement.Q<UnityEditor.Experimental.GraphView.GraphView>();
                var views = canvas.graphElements.OfType<UnityEditor.Experimental.GraphView.Node>().ToDictionary(node => node.title);
                var output = views["Source"].outputContainer.Q<UnityEditor.Experimental.GraphView.Port>();
                var allowed = views["Allowed"].inputContainer.Q<UnityEditor.Experimental.GraphView.Port>();
                var rejected = views["Rejected"].inputContainer.Q<UnityEditor.Experimental.GraphView.Port>();
                var compatible = canvas.GetCompatiblePorts(output, null);
                Assert.Contains(allowed, compatible);
                Assert.IsFalse(compatible.Contains(rejected));
                var listener = (UnityEditor.Experimental.GraphView.IEdgeConnectorListener)canvas.GetType().GetField("_edgeConnector", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(canvas);
                listener.OnDrop(canvas, new UnityEditor.Experimental.GraphView.Edge { output = output, input = allowed });
                listener.OnDrop(canvas, new UnityEditor.Experimental.GraphView.Edge { output = output, input = allowed });
                listener.OnDrop(canvas, new UnityEditor.Experimental.GraphView.Edge { output = output, input = rejected });
                Assert.AreEqual(1, graph.Edges.Count);
                Assert.AreEqual(1, canvas.edges.Count());
            }
            finally { if (window != null) window.Close(); UnityEngine.Object.DestroyImmediate(graph); }
        }

        [Test]
        public void DragSearchShowsEachCompatibleInputAndConnectsTheSelectedOne()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            TestGraphWindow window = null;
            try
            {
                var source = new TestNode(); graph.AddNode(source);
                window = (TestGraphWindow)DocumentEditorOpening.Open(graph, typeof(TestGraphWindow));
                var canvas = window.rootVisualElement.Q<UnityEditor.Experimental.GraphView.GraphView>();
                var view = canvas.graphElements.OfType<UnityEditor.Experimental.GraphView.Node>().Single();
                var show = canvas.GetType().GetMethod("ShowConnectedNodeMenu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                show.Invoke(canvas, new object[] { view.outputContainer.Q<UnityEditor.Experimental.GraphView.Port>(), Vector2.zero });
                var field = typeof(GraphEditorBase).GetField("_nodeSearch", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var search = (UnityEditor.Experimental.GraphView.ISearchWindowProvider)field.GetValue(window);
                var context = new UnityEditor.Experimental.GraphView.SearchWindowContext(Vector2.zero);
                var choices = search.CreateSearchTree(context).Where(item => item.userData != null && CandidateType(item.userData) == typeof(SlotTestNode)).ToArray();
                Assert.AreEqual(2, choices.Length);
                search.OnSelectEntry(choices.Single(choice => choice.content.text.EndsWith("Second")), context);
                Assert.AreEqual("second", graph.Edges.Single().TargetPort);
            }
            finally { if (window != null) window.Close(); UnityEngine.Object.DestroyImmediate(graph); }
        }

        [Test]
        public void SlotsEnforceBothRulesReplaceExclusiveEdgesAndPreserveMissingConnections()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            TestGraphWindow window = null;
            try
            {
                var first = new SlotTestNode { Title = "First" };
                var second = new SlotTestNode { Title = "Second" };
                var target = new SlotTestNode { Title = "Target" };
                graph.AddNode(first); graph.AddNode(second); graph.AddNode(target);
                Assert.IsTrue(SlotConnections.CanConnect(first, "out", target, "first"));
                target.Block = true;
                Assert.IsFalse(SlotConnections.CanConnect(first, "out", target, "first"));
                Assert.IsTrue(SlotConnections.CanConnect(first, "out", target, "second"));
                target.Block = false;
                window = (TestGraphWindow)DocumentEditorOpening.Open(graph, typeof(TestGraphWindow));
                var canvas = window.rootVisualElement.Q<UnityEditor.Experimental.GraphView.GraphView>();
                var listener = (UnityEditor.Experimental.GraphView.IEdgeConnectorListener)canvas.GetType().GetField("_edgeConnector", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(canvas);
                Action<string, string> connect = (source, input) =>
                {
                    var views = canvas.graphElements.OfType<UnityEditor.Experimental.GraphView.Node>().ToDictionary(node => node.title);
                    var output = views[source].outputContainer.Query<UnityEditor.Experimental.GraphView.Port>().ToList().Single(port => (string)port.userData == "out");
                    var destination = views["Target"].inputContainer.Query<UnityEditor.Experimental.GraphView.Port>().ToList().Single(port => (string)port.userData == input);
                    listener.OnDrop(canvas, new UnityEditor.Experimental.GraphView.Edge { output = output, input = destination });
                };
                connect("First", "first");
                Undo.FlushUndoRecordObjects();
                Undo.IncrementCurrentGroup();
                connect("Second", "first");
                Assert.AreEqual(1, graph.Edges.Count);
                Assert.AreEqual(second.Id, graph.Edges[0].SourceId);
                Assert.AreEqual("first", graph.Edges[0].TargetPort);
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                Assert.AreEqual(first.Id, graph.Edges.Single().SourceId);
                connect("Second", "second");
                ((SlotTestNode)graph.Nodes.Single(node => node.Title == "Target")).Extra = false;
                CollectionAssert.Contains(GraphValidation.Validate(graph).Select(issue => issue.Code), "edge.input.invalid");
                Assert.AreEqual(2, graph.Edges.Count);
            }
            finally { if (window != null) window.Close(); UnityEngine.Object.DestroyImmediate(graph); }
        }

        [Test]
        public void ValidationReportsExclusiveInputWithoutDeletingExistingEdges()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            try
            {
                var first = new SlotTestNode();
                var second = new SlotTestNode();
                var target = new SlotTestNode();
                graph.AddNode(first); graph.AddNode(second); graph.AddNode(target);
                graph.AddEdge(new GraphEdge(first.Id, "out", target.Id, "first"));
                graph.AddEdge(new GraphEdge(second.Id, "out", target.Id, "first"));
                Assert.AreEqual(2, graph.Edges.Count);
                CollectionAssert.Contains(GraphValidation.Validate(graph).Select(issue => issue.Code), "edge.input.exclusive");
                using (var edit = new GraphEditSession(graph, typeof(TestNodeBase)))
                {
                    Assert.Throws<InvalidOperationException>(edit.ValidateCommit);
                    edit.Disconnect(second.Id, "out", target.Id, "first");
                    edit.ValidateCommit();
                }
                Assert.AreEqual(2, graph.Edges.Count);
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); }
        }

        [Test]
        public void ValidationReportsSelfConnectionsAndRequiresRepairBeforeCommit()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            try
            {
                var node = new TestNode();
                graph.AddNode(node);
                graph.AddEdge(new GraphEdge(node.Id, "next", node.Id));
                Assert.IsFalse(SlotConnections.CanConnect(node, "next", node, "in"));
                CollectionAssert.Contains(GraphValidation.Validate(graph).Select(issue => issue.Code), "edge.self");
                Assert.AreEqual(1, graph.Edges.Count);
                using (var edit = new GraphEditSession(graph, typeof(TestNodeBase)))
                {
                    Assert.Throws<InvalidOperationException>(edit.ValidateCommit);
                    edit.Disconnect(node.Id, "next", node.Id, "in");
                    edit.ValidateCommit();
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); }
        }

        [Test]
        public void OrdinaryOutputCanStillConnectToMultipleTargets()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            try
            {
                var source = new TestNode();
                var first = new TestNode();
                var second = new TestNode();
                graph.AddNode(source); graph.AddNode(first); graph.AddNode(second);
                using (var edit = new GraphEditSession(graph, typeof(TestNodeBase)))
                {
                    Assert.IsFalse(edit.Nodes.Single(node => node.Id == source.Id).Outputs.Single().Exclusive);
                    edit.Connect(source.Id, "next", first.Id, "in");
                    edit.Connect(source.Id, "next", second.Id, "in");
                    Assert.AreEqual(2, edit.Edges.Count);
                    Assert.IsEmpty(edit.Issues);
                    edit.ValidateCommit();
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); }
        }

        [Test]
        public void CopyGraphPreservesInputSlotAndRejectsInvalidSlotRules()
        {
            var source = ScriptableObject.CreateInstance<TestGraph>();
            var destination = ScriptableObject.CreateInstance<TestGraph>();
            try
            {
                var a = new SlotTestNode(); var b = new SlotTestNode();
                source.AddNode(a); source.AddNode(b);
                source.AddEdge(new GraphEdge(a.Id, "out", b.Id, "second"));
                var clipboard = typeof(GraphEditorBase).Assembly.GetType("Lumerith.GroupGraph.Editor.DocumentClipboard");
                var token = (string)clipboard.GetMethod("CopyGraph").Invoke(null, new object[] { source, new[] { a.Id, b.Id } });
                clipboard.GetMethod("PasteGraph").Invoke(null, new object[] { token, destination, typeof(TestNodeBase), null, null });
                Assert.AreEqual("second", destination.Edges.Single().TargetPort);
                Assert.AreNotEqual(a.Id, destination.Edges.Single().SourceId);
                b.Extra = false;
                token = (string)clipboard.GetMethod("CopyGraph").Invoke(null, new object[] { source, new[] { a.Id, b.Id } });
                UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, "Copied connections are incompatible with the destination graph; paste was cancelled.");
                clipboard.GetMethod("PasteGraph").Invoke(null, new object[] { token, destination, typeof(TestNodeBase), null, null });
                Assert.AreEqual(2, destination.Nodes.Count);
                Assert.AreEqual(1, destination.Edges.Count);
            }
            finally { UnityEngine.Object.DestroyImmediate(source); UnityEngine.Object.DestroyImmediate(destination); }
        }

        [Test]
        public void LegacyEdgesResolveDefaultInputWithoutChangingStoredData()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            try
            {
                var source = new TestNode(); var target = new TestNode();
                graph.AddNode(source); graph.AddNode(target);
                graph.AddEdge(new GraphEdge(source.Id, "next", target.Id));
                var serialized = new SerializedObject(graph);
                serialized.FindProperty("_edges").GetArrayElementAtIndex(0).FindPropertyRelative("_targetPort").stringValue = "";
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Assert.AreEqual(NodeData.DefaultInputId, graph.Edges[0].TargetPort);
                Assert.IsEmpty(GraphValidation.Validate(graph));
                Assert.AreEqual("", new SerializedObject(graph).FindProperty("_edges").GetArrayElementAtIndex(0).FindPropertyRelative("_targetPort").stringValue);
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); }
        }

        [Test]
        public void GroupSpaceOpensPickerAndInsertsAfterSelection()
        {
            var group = ScriptableObject.CreateInstance<TestGroup>();
            TestGroupWindow window = null;
            try
            {
                group.AddEntry(new TestEntry());
                group.AddEntry(new TestEntry());
                window = (TestGroupWindow)DocumentEditorOpening.Open(group, typeof(TestGroupWindow));
                window.SendEvent(new Event { type = EventType.Layout });
                var listField = typeof(GroupEditorBase).GetField("_list", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var list = (UnityEditorInternal.ReorderableList)listField.GetValue(window);
                list.index = 0;
                list.onSelectCallback(list);
                window.SendEvent(new Event { type = EventType.Layout });
                window.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Space });
                var field = typeof(GroupEditorBase).GetField("_entrySearch", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var search = (UnityEditor.Experimental.GraphView.ISearchWindowProvider)field.GetValue(window);
                Assert.NotNull(search);
                var context = new UnityEditor.Experimental.GraphView.SearchWindowContext(Vector2.zero);
                var choice = search.CreateSearchTree(context).Single(item => Equals(item.userData, typeof(CategorizedTestEntry)));
                search.OnSelectEntry(choice, context);
                Assert.IsInstanceOf<CategorizedTestEntry>(group.Entries[1]);
                Assert.AreEqual("Labeled Entry", group.Entries[1].Name);
                Assert.AreEqual(3, group.Entries.Count);
                var popups = Resources.FindObjectsOfTypeAll<UnityEditor.Experimental.GraphView.SearchWindow>();
                Assert.AreEqual(1, popups.Length);
                window.Close(); window = null;
                foreach (var popup in popups) Assert.IsTrue(popup == null, "The owning editor must close its search popup.");
            }
            finally { if (window != null) window.Close(); UnityEngine.Object.DestroyImmediate(group); }
        }

        [Test]
        public void EntryNamesPersistThroughCopyAndUndoAndOldEntriesHaveDefaults()
        {
            var group = ScriptableObject.CreateInstance<TestGroup>();
            try
            {
                var entry = new TestEntry();
                Assert.IsNotEmpty(entry.Name);
                entry.Name = "Opening scene";
                group.AddEntry(entry);
                var clipboard = typeof(GraphEditorBase).Assembly.GetType("Lumerith.GroupGraph.Editor.DocumentClipboard");
                var token = (string)clipboard.GetMethod("CopyEntry").Invoke(null, new object[] { entry });
                var id = (string)clipboard.GetMethod("PasteEntry").Invoke(null, new object[] { token, group, typeof(TestEntryBase), 1 });
                Assert.AreEqual("Opening scene", group.Entries.Single(item => item.Id == id).Name);
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                Assert.AreEqual(1, group.Entries.Count);
                Assert.AreEqual("Opening scene", group.Entries[0].Name);
            }
            finally { UnityEngine.Object.DestroyImmediate(group); }
        }

        [Test]
        public void GeneralSessionRejectsSceneReferencesInPersistentDocuments()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            var sceneObject = new GameObject("GroupGraph reference test");
            try
            {
                var node = new TestNode(); graph.AddNode(node);
                AssetDatabase.CreateAsset(graph, _graphPath);
                using (var edit = new GraphEditSession(graph, typeof(TestNodeBase)))
                {
                    Assert.Throws<ArgumentException>(() => edit.SetField(node.Id, "Reference", sceneObject));
                    Assert.IsNull(edit.GetField(node.Id, "Reference"));
                }
                Assert.IsNull(((TestNode)graph.Nodes[0]).Reference);
            }
            finally { UnityEngine.Object.DestroyImmediate(sceneObject); }
        }

        [Test]
        public void GeneralSessionHandlesEnumsAndTypedObjectReferences()
        {
            var group = ScriptableObject.CreateInstance<TestGroup>();
            var other = ScriptableObject.CreateInstance<TestGroup>();
            var wrong = ScriptableObject.CreateInstance<TestGraph>();
            try
            {
                var entry = new TestEntry(); group.AddEntry(entry);
                using (var edit = new GroupEditSession(group, typeof(TestEntryBase)))
                {
                    Assert.IsTrue(edit.Fields(entry.Id).Single(field => field.Name == "Mode").IsWritable);
                    edit.SetField(entry.Id, "Mode", TestMode.Stop);
                    edit.SetField(entry.Id, "Target", other);
                    Assert.AreEqual(TestMode.Stop, edit.GetField(entry.Id, "Mode"));
                    Assert.AreSame(other, edit.GetField(entry.Id, "Target"));
                    Assert.Throws<ArgumentException>(() => edit.SetField(entry.Id, "Target", wrong));
                    edit.Commit();
                }
                Assert.AreEqual(TestMode.Stop, ((TestEntry)group.Entries[0]).Mode);
                Assert.AreSame(other, ((TestEntry)group.Entries[0]).Target);
            }
            finally { UnityEngine.Object.DestroyImmediate(group); UnityEngine.Object.DestroyImmediate(other); UnityEngine.Object.DestroyImmediate(wrong); }
        }

        [Test]
        public void GeneralGraphSessionPreviewsValidatesCommitsAndUndoesAsOneChange()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            var reference = ScriptableObject.CreateInstance<TestGroup>();
            try
            {
                var existing = new TestNode { Reference = reference };
                graph.AddNode(existing);
                using (var edit = new GraphEditSession(graph, typeof(TestNodeBase)))
                {
                    Assert.IsTrue(edit.AvailableTypes.Contains(typeof(TestNode)));
                    Assert.AreEqual(7, edit.GetField(existing.Id, "Value"));
                    Assert.AreSame(reference, edit.GetField(existing.Id, "Reference"));
                    Assert.IsFalse(edit.Fields(existing.Id).Any(field => field.Name == "_id"));
                    Assert.Throws<ArgumentException>(() => edit.SetField(existing.Id, "_id", "changed"));
                    edit.SetField(existing.Id, "Value", 42);
                    var next = edit.AddNode(typeof(SlotTestNode), Vector2.one);
                    edit.Connect(existing.Id, "next", next, "second");
                    Assert.AreEqual(2, edit.Nodes.Count);
                    Assert.AreEqual("second", edit.Edges.Single().TargetPort);
                    Assert.AreEqual(1, graph.Nodes.Count);
                    StringAssert.Contains("second", edit.PreviewJson());
                    edit.Commit();
                }
                Assert.AreEqual(2, graph.Nodes.Count);
                Assert.AreEqual(42, ((TestNode)graph.Nodes[0]).Value);
                Assert.AreSame(reference, ((TestNode)graph.Nodes[0]).Reference);
                Assert.AreEqual("second", graph.Edges.Single().TargetPort);
                Undo.FlushUndoRecordObjects(); Undo.PerformUndo();
                Assert.AreEqual(1, graph.Nodes.Count);
                Assert.AreEqual(7, ((TestNode)graph.Nodes[0]).Value);
                Assert.AreSame(reference, ((TestNode)graph.Nodes[0]).Reference);
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); UnityEngine.Object.DestroyImmediate(reference); }
        }

        [Test]
        public void GeneralGroupSessionDetectsConflictsAndAppliesOrderedEntries()
        {
            var group = ScriptableObject.CreateInstance<TestGroup>();
            try
            {
                var first = new TestEntry(); group.AddEntry(first);
                using (var edit = new GroupEditSession(group, typeof(TestEntryBase)))
                {
                    var added = edit.InsertEntry(typeof(TestEntry), 1, "Wait");
                    edit.SetField(added, "Text", "two seconds");
                    edit.MoveEntry(added, 0);
                    Assert.AreEqual("two seconds", edit.GetField(added, "Text"));
                    Assert.AreEqual(1, group.Entries.Count);
                    edit.Commit();
                }
                Assert.AreEqual("Wait", group.Entries[0].Name);
                Assert.AreEqual("two seconds", ((TestEntry)group.Entries[0]).Text);
                using (var stale = new GroupEditSession(group, typeof(TestEntryBase)))
                {
                    stale.RemoveEntry(group.Entries[0].Id);
                    group.AddEntry(new TestEntry());
                    Assert.Throws<InvalidOperationException>(() => stale.Commit());
                    Assert.AreEqual(3, group.Entries.Count);
                }
                Undo.FlushUndoRecordObjects();
            }
            finally { UnityEngine.Object.DestroyImmediate(group); }
        }

        [Test]
        public void WindowEditSessionUsesItsBusinessConnectionPolicy()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            FilteredGraphWindow window = null;
            try
            {
                window = (FilteredGraphWindow)DocumentEditorOpening.Open(graph, typeof(FilteredGraphWindow));
                using (var edit = window.BeginEdit())
                {
                    var a = edit.AddNode(typeof(TestNode), Vector2.zero);
                    var b = edit.AddNode(typeof(TestNode), Vector2.one);
                    Assert.Throws<InvalidOperationException>(() => edit.Connect(a, "next", b, "in"));
                    Assert.IsEmpty(edit.Edges);
                    var c = edit.AddNode(typeof(CategorizedTestNode), Vector2.one);
                    edit.Connect(a, "next", c, "in");
                    edit.Commit();
                }
                Assert.AreEqual(1, graph.Edges.Count);
            }
            finally { if (window != null) window.Close(); UnityEngine.Object.DestroyImmediate(graph); }
        }

        [Test]
        public void DiscoveryFiltersBusinessFamilies()
        {
            CollectionAssert.Contains(TypeDiscovery.ConcreteTypes(typeof(TestNodeBase)), typeof(TestNode));
            CollectionAssert.DoesNotContain(TypeDiscovery.ConcreteTypes(typeof(TestNodeBase)), typeof(OtherNode));
            CollectionAssert.Contains(TypeDiscovery.ConcreteTypes(typeof(TestEntryBase)), typeof(TestEntry));
            CollectionAssert.DoesNotContain(TypeDiscovery.ConcreteTypes(typeof(TestNodeBase)), typeof(HiddenTestNode));
            CollectionAssert.DoesNotContain(TypeDiscovery.ConcreteTypes(typeof(TestEntryBase)), typeof(HiddenTestEntry));
        }

        [Test]
        public void DiscoveryIncludesEligibleConcreteFamilyAndHonorsFilters()
        {
            CollectionAssert.Contains(TypeDiscovery.ConcreteTypes(typeof(TestNode)), typeof(TestNode));
            CollectionAssert.Contains(TypeDiscovery.ConcreteTypes(typeof(TestEntry)), typeof(TestEntry));
            CollectionAssert.DoesNotContain(TypeDiscovery.ConcreteTypes(typeof(TestNodeBase)), typeof(TestNodeBase));
            CollectionAssert.DoesNotContain(TypeDiscovery.ConcreteTypes(typeof(TestEntryBase)), typeof(TestEntryBase));
            CollectionAssert.DoesNotContain(TypeDiscovery.ConcreteTypes(typeof(HiddenTestNode)), typeof(HiddenTestNode));
            CollectionAssert.DoesNotContain(TypeDiscovery.ConcreteTypes(typeof(HiddenTestEntry)), typeof(HiddenTestEntry));
        }

        [Test]
        public void ValidationReportsCorruptTopologyWithoutChangingTheDocument()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            EditorWindow window = null;
            try
            {
                var first = new InvalidPortsNode();
                var second = new TestNode();
                graph.AddNode(first);
                graph.AddNode(second);
                Assert.Throws<ArgumentException>(() => graph.AddNode(first));
                var serialized = new SerializedObject(graph);
                serialized.Update();
                serialized.FindProperty("_nodes").GetArrayElementAtIndex(1).FindPropertyRelative("_id").stringValue = first.Id;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                graph.AddEdge(new GraphEdge(null, "next", "missing"));
                graph.AddEdge(new GraphEdge(first.Id, "absent", first.Id));
                var codes = GraphValidation.Validate(graph).Select(issue => issue.Code).ToArray();
                CollectionAssert.Contains(codes, "node.id.duplicate");
                CollectionAssert.Contains(codes, "port.id.empty");
                CollectionAssert.Contains(codes, "port.id.duplicate");
                CollectionAssert.Contains(codes, "edge.source.invalid");
                CollectionAssert.Contains(codes, "edge.target.invalid");
                Assert.AreEqual(2, graph.Nodes.Count);
                Assert.AreEqual(2, graph.Edges.Count);
                window = DocumentEditorOpening.Open(graph, typeof(TestGraphWindow));
                Assert.NotNull(window);
                Assert.AreEqual(2, graph.Nodes.Count);
                Assert.AreEqual(2, graph.Edges.Count);
            }
            finally { if (window != null) window.Close(); UnityEngine.Object.DestroyImmediate(graph); }
        }

        [Test]
        public void GraphWindowValidationCacheInvalidatesOnEditAndRefresh()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            var window = ScriptableObject.CreateInstance<TestGraphWindow>();
            try
            {
                var node = new DynamicPortNode { Extra = true };
                var target = new TestNode();
                graph.AddNode(node); graph.AddNode(target);
                graph.AddEdge(new GraphEdge(node.Id, "extra", target.Id));
                window.OpenDocument(graph);
                var validation = typeof(GraphEditorBase).GetMethod("ValidationIssues", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var first = validation.Invoke(window, null);
                Assert.AreSame(first, validation.Invoke(window, null));
                node.Extra = false;
                EditorUtility.SetDirty(graph);
                var second = (System.Collections.Generic.IReadOnlyList<GraphIssue>)validation.Invoke(window, null);
                CollectionAssert.Contains(second.Select(issue => issue.Code), "edge.port.invalid");
                Assert.AreNotSame(first, second);
                node.Extra = true;
                window.OpenDocument(graph);
                Assert.IsEmpty((System.Collections.Generic.IReadOnlyList<GraphIssue>)validation.Invoke(window, null));
            }
            finally { UnityEngine.Object.DestroyImmediate(window); UnityEngine.Object.DestroyImmediate(graph); }
        }

        [Test]
        public void RefreshNodeKeepsOtherViewsAndSelectionAndUpdatesPorts()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            EditorWindow window = null;
            try
            {
                var first = new DynamicPortNode();
                var second = new TestNode();
                graph.AddNode(first);
                graph.AddNode(second);
                graph.AddEdge(new GraphEdge(first.Id, "next", second.Id));
                window = DocumentEditorOpening.Open(graph, typeof(TestGraphWindow));
                var canvas = window.rootVisualElement.Q<UnityEditor.Experimental.GraphView.GraphView>();
                var views = canvas.graphElements.OfType<UnityEditor.Experimental.GraphView.Node>().ToArray();
                var firstView = views[0];
                var secondView = views[1];
                canvas.AddToSelection(firstView);
                canvas.AddToSelection(secondView);
                first.Title = "Renamed";
                var refresh = canvas.GetType().GetMethod("RefreshNode");
                refresh.Invoke(canvas, new object[] { first.Id });
                Assert.AreSame(firstView, canvas.graphElements.OfType<UnityEditor.Experimental.GraphView.Node>().First());
                Assert.AreEqual("Renamed", firstView.title);
                Assert.AreEqual(2, canvas.selection.Count);
                first.Extra = true;
                refresh.Invoke(canvas, new object[] { first.Id });
                var updated = canvas.graphElements.OfType<UnityEditor.Experimental.GraphView.Node>().ToArray();
                Assert.Contains(secondView, updated);
                Assert.AreEqual(2, canvas.selection.Count);
                Assert.AreEqual(1, canvas.graphElements.OfType<UnityEditor.Experimental.GraphView.Edge>().Count());
                Assert.AreEqual(2, updated.First(node => node.title == "Renamed").outputContainer.childCount);
            }
            finally { if (window != null) window.Close(); UnityEngine.Object.DestroyImmediate(graph); }
        }

        [Test]
        public void NodeSearchUsesOptionalCategoriesAndSelectsTheConcreteType()
        {
            var providerType = typeof(GraphEditorBase).Assembly.GetType("Lumerith.GroupGraph.Editor.TypeSearchProvider");
            var provider = ScriptableObject.CreateInstance(providerType);
            try
            {
                Type selected = null;
                var configure = providerType.GetMethod("Configure");
                configure.Invoke(provider, new object[] { new[] { typeof(TestNode), typeof(CategorizedTestNode) }, (Action<Type>)(type => selected = type) });
                var search = (UnityEditor.Experimental.GraphView.ISearchWindowProvider)provider;
                var context = new UnityEditor.Experimental.GraphView.SearchWindowContext(Vector2.zero);
                var tree = search.CreateSearchTree(context);
                var rootNode = tree.Find(entry => Equals(entry.userData, typeof(TestNode)));
                var labeledNode = tree.Find(entry => Equals(entry.userData, typeof(CategorizedTestNode)));
                Assert.NotNull(rootNode);
                Assert.AreEqual(1, rootNode.level);
                Assert.NotNull(labeledNode);
                Assert.AreEqual("Labeled Node", labeledNode.content.text);
                Assert.AreEqual(3, labeledNode.level);
                Assert.IsTrue(search.OnSelectEntry(labeledNode, context));
                Assert.AreEqual(typeof(CategorizedTestNode), selected);
            }
            finally { UnityEngine.Object.DestroyImmediate(provider); }
        }

        [Test]
        public void NodeFieldsHideMetadataAndFindCustomInspector()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            try
            {
                graph.AddNode(new CustomInspectorNode());
                var serialized = new SerializedObject(graph);
                serialized.Update();
                var node = serialized.FindProperty("_nodes").GetArrayElementAtIndex(0);
                var child = node.Copy();
                var end = child.GetEndProperty();
                var names = new System.Collections.Generic.List<string>();
                if (child.NextVisible(true))
                {
                    do
                    {
                        if (SerializedProperty.EqualContents(child, end)) break;
                        names.Add(child.name);
                    } while (child.NextVisible(false));
                }
                CollectionAssert.Contains(names, "Amount");
                CollectionAssert.DoesNotContain(names, "_id");
                CollectionAssert.DoesNotContain(names, "_position");
                var registry = typeof(GraphEditorBase).Assembly.GetType("Lumerith.GroupGraph.Editor.NodeInspectorRegistry");
                var inspector = registry.GetMethod("Find").Invoke(null, new object[] { typeof(CustomInspectorNode) });
                Assert.IsInstanceOf<CustomInspectorNodeEditor>(inspector);
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); }
        }

        [Test]
        public void EntrySearchUsesItsOwnCategoriesAndCustomInspector()
        {
            var providerType = typeof(GraphEditorBase).Assembly.GetType("Lumerith.GroupGraph.Editor.TypeSearchProvider");
            var provider = ScriptableObject.CreateInstance(providerType);
            try
            {
                Type selected = null;
                providerType.GetMethod("ConfigureEntries").Invoke(provider, new object[] { new[] { typeof(TestEntry), typeof(CategorizedTestEntry) }, (Action<Type>)(type => selected = type) });
                var search = (UnityEditor.Experimental.GraphView.ISearchWindowProvider)provider;
                var context = new UnityEditor.Experimental.GraphView.SearchWindowContext(Vector2.zero);
                var tree = search.CreateSearchTree(context);
                Assert.AreEqual("Add Entry", tree[0].content.text);
                var plain = tree.Find(entry => Equals(entry.userData, typeof(TestEntry)));
                var categorized = tree.Find(entry => Equals(entry.userData, typeof(CategorizedTestEntry)));
                Assert.AreEqual(1, plain.level);
                Assert.AreEqual(3, categorized.level);
                Assert.AreEqual("Labeled Entry", categorized.content.text);
                Assert.IsTrue(search.OnSelectEntry(categorized, context));
                Assert.AreEqual(typeof(CategorizedTestEntry), selected);
                var registry = typeof(GraphEditorBase).Assembly.GetType("Lumerith.GroupGraph.Editor.EntryInspectorRegistry");
                Assert.IsInstanceOf<CategorizedTestEntryInspector>(registry.GetMethod("Find").Invoke(null, new object[] { typeof(CategorizedTestEntry) }));
            }
            finally { UnityEngine.Object.DestroyImmediate(provider); }
        }

        [Test]
        public void GroupDocumentRejectsInvalidEntryIdentitiesWithoutChangingEntries()
        {
            var group = ScriptableObject.CreateInstance<TestGroup>();
            try
            {
                var first = new TestEntry();
                var second = new TestEntry();
                group.AddEntry(first);
                group.InsertEntry(1, second);

                var idField = typeof(EntryData).GetField("_id", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var duplicate = new TestEntry();
                idField.SetValue(duplicate, first.Id);
                var missing = new TestEntry();
                idField.SetValue(missing, " ");

                Assert.Throws<ArgumentNullException>(() => group.AddEntry(null));
                Assert.Throws<ArgumentNullException>(() => group.InsertEntry(0, null));
                Assert.Throws<ArgumentException>(() => group.AddEntry(first));
                Assert.Throws<ArgumentException>(() => group.InsertEntry(0, duplicate));
                Assert.Throws<ArgumentException>(() => group.AddEntry(missing));
                Assert.Throws<ArgumentException>(() => group.InsertEntry(1, missing));
                Assert.Throws<ArgumentOutOfRangeException>(() => group.InsertEntry(3, new TestEntry()));
                CollectionAssert.AreEqual(new[] { first, second }, group.Entries);
            }
            finally { UnityEngine.Object.DestroyImmediate(group); }
        }

        [Test]
        public void GroupDocumentValidatesMoveIndicesBeforeRemovingTheEntry()
        {
            var group = ScriptableObject.CreateInstance<TestGroup>();
            try
            {
                var first = new TestEntry();
                var second = new TestEntry();
                var third = new TestEntry();
                group.AddEntry(first); group.AddEntry(second); group.AddEntry(third);
                Assert.Throws<ArgumentOutOfRangeException>(() => group.MoveEntry(-1, 1));
                Assert.Throws<ArgumentOutOfRangeException>(() => group.MoveEntry(3, 1));
                Assert.Throws<ArgumentOutOfRangeException>(() => group.MoveEntry(0, -1));
                Assert.Throws<ArgumentOutOfRangeException>(() => group.MoveEntry(0, 3));
                CollectionAssert.AreEqual(new[] { first, second, third }, group.Entries);
                group.MoveEntry(0, 0);
                CollectionAssert.AreEqual(new[] { first, second, third }, group.Entries);
                group.MoveEntry(0, 2);
                CollectionAssert.AreEqual(new[] { second, third, first }, group.Entries);
                group.MoveEntry(2, 0);
                CollectionAssert.AreEqual(new[] { first, second, third }, group.Entries);
            }
            finally { UnityEngine.Object.DestroyImmediate(group); }
        }

        [Test]
        public void InsertAndReorderKeepEntryIdentityAndUndo()
        {
            var group = ScriptableObject.CreateInstance<TestGroup>();
            try
            {
                var first = new TestEntry();
                var second = new TestEntry();
                var inserted = new TestEntry();
                group.AddEntry(first);
                group.AddEntry(second);
                Undo.RecordObject(group, "Insert Entry");
                group.InsertEntry(1, inserted);
                Undo.FlushUndoRecordObjects();
                CollectionAssert.AreEqual(new[] { first.Id, inserted.Id, second.Id }, new[] { group.Entries[0].Id, group.Entries[1].Id, group.Entries[2].Id });
                Undo.PerformUndo();
                Assert.AreEqual(2, group.Entries.Count);
                Undo.PerformRedo();
                Assert.AreEqual(inserted.Id, group.Entries[1].Id);
                group.MoveEntry(1, 0);
                Assert.AreEqual(inserted.Id, group.Entries[0].Id);
            }
            finally { UnityEngine.Object.DestroyImmediate(group); }
        }

        [Test]
        public void SerializedListReorderPreservesEntryDataAndSupportsUndoRedo()
        {
            var group = ScriptableObject.CreateInstance<TestGroup>();
            try
            {
                var first = new TestEntry { Text = "first" };
                var second = new TestEntry { Text = "second" };
                group.AddEntry(first);
                group.AddEntry(second);
                var serialized = new SerializedObject(group);
                serialized.Update();
                serialized.FindProperty("_entries").MoveArrayElement(0, 1);
                serialized.ApplyModifiedProperties();
                Undo.FlushUndoRecordObjects();
                Assert.AreEqual(second.Id, group.Entries[0].Id);
                Assert.AreEqual("first", ((TestEntry)group.Entries[1]).Text);
                Undo.PerformUndo();
                Assert.AreEqual(first.Id, group.Entries[0].Id);
                Undo.PerformRedo();
                Assert.AreEqual(second.Id, group.Entries[0].Id);
            }
            finally { UnityEngine.Object.DestroyImmediate(group); }
        }

        [Test]
        public void GraphClipboardCopiesSnapshotAndInternalEdgesWithNewIdentities()
        {
            var source = ScriptableObject.CreateInstance<TestGraph>();
            var target = ScriptableObject.CreateInstance<TestGraph>();
            var asset = new Texture2D(1, 1);
            try
            {
                var first = new TestNode { Value = 12, Reference = asset };
                var second = new TestNode { Value = 17 };
                var outside = new TestNode();
                source.AddNode(first);
                source.AddNode(second);
                source.AddNode(outside);
                source.AddEdge(new GraphEdge(first.Id, "next", second.Id));
                source.AddEdge(new GraphEdge(second.Id, "next", outside.Id));
                var clipboard = typeof(GraphEditorBase).Assembly.GetType("Lumerith.GroupGraph.Editor.DocumentClipboard");
                var token = (string)clipboard.GetMethod("CopyGraph").Invoke(null, new object[] { source, new[] { first.Id, second.Id } });
                first.Value = 999;
                var paste = clipboard.GetMethod("PasteGraph");
                var pastedIds = (System.Collections.Generic.IReadOnlyList<string>)paste.Invoke(null, new object[] { token, target, typeof(TestNodeBase), null, null });
                Assert.AreEqual(2, target.Nodes.Count);
                Assert.AreEqual(1, target.Edges.Count);
                Assert.AreNotEqual(first.Id, pastedIds[0]);
                Assert.AreNotEqual(second.Id, pastedIds[1]);
                Assert.AreEqual(12, ((TestNode)target.Nodes[0]).Value);
                Assert.AreSame(asset, ((TestNode)target.Nodes[0]).Reference);
                Assert.AreEqual(pastedIds[0], target.Edges[0].SourceId);
                Assert.AreEqual(pastedIds[1], target.Edges[0].TargetId);
                var again = (System.Collections.Generic.IReadOnlyList<string>)paste.Invoke(null, new object[] { token, target, typeof(TestNodeBase), null, null });
                Assert.AreNotEqual(pastedIds[0], again[0]);
                Assert.AreNotEqual(target.Nodes[0].Position, target.Nodes[2].Position);
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                Assert.AreEqual(2, target.Nodes.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(source);
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void ClipboardRemapsDeclaredReferencesAndCancelsOnFailure()
        {
            var source = ScriptableObject.CreateInstance<TestGraph>();
            var target = ScriptableObject.CreateInstance<TestGraph>();
            var group = ScriptableObject.CreateInstance<TestGroup>();
            try
            {
                var first = new ReferenceNode();
                var second = new ReferenceNode();
                first.TargetId = second.Id;
                second.TargetId = "external";
                source.AddNode(first);
                source.AddNode(second);
                var clipboard = typeof(GraphEditorBase).Assembly.GetType("Lumerith.GroupGraph.Editor.DocumentClipboard");
                var copyGraph = clipboard.GetMethod("CopyGraph");
                var pasteGraph = clipboard.GetMethod("PasteGraph");
                var token = (string)copyGraph.Invoke(null, new object[] { source, new[] { first.Id, second.Id } });
                var ids = (System.Collections.Generic.IReadOnlyList<string>)pasteGraph.Invoke(null, new object[] { token, target, typeof(TestNodeBase), null, null });
                Assert.AreEqual(ids[1], ((ReferenceNode)target.Nodes[0]).TargetId);
                Assert.AreEqual("external", ((ReferenceNode)target.Nodes[1]).TargetId);
                Assert.AreEqual(second.Id, first.TargetId);
                first.Fail = true;
                token = (string)copyGraph.Invoke(null, new object[] { source, new[] { first.Id } });
                Assert.Throws<System.Reflection.TargetInvocationException>(() => pasteGraph.Invoke(null, new object[] { token, target, typeof(TestNodeBase), null, null }));
                Assert.AreEqual(2, target.Nodes.Count);
                var entry = new ReferenceEntry();
                entry.ReferenceId = entry.Id;
                var entryToken = (string)clipboard.GetMethod("CopyEntry").Invoke(null, new object[] { entry });
                var newId = (string)clipboard.GetMethod("PasteEntry").Invoke(null, new object[] { entryToken, group, typeof(TestEntryBase), 0 });
                Assert.AreEqual(newId, ((ReferenceEntry)group.Entries[0]).ReferenceId);
                Assert.AreEqual(entry.Id, entry.ReferenceId);
            }
            finally { UnityEngine.Object.DestroyImmediate(source); UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(group); }
        }

        [Test]
        public void GraphCanvasConnectsCopyPasteCallbacks()
        {
            var document = ScriptableObject.CreateInstance<TestGraph>();
            EditorWindow window = null;
            try
            {
                var first = new TestNode();
                var second = new TestNode();
                document.AddNode(first);
                document.AddNode(second);
                document.AddEdge(new GraphEdge(first.Id, "next", second.Id));
                window = DocumentEditorOpening.Open(document, typeof(TestGraphWindow));
                var canvas = window.rootVisualElement.Q<UnityEditor.Experimental.GraphView.GraphView>();
                Assert.NotNull(canvas);
                var selected = canvas.graphElements.OfType<UnityEditor.Experimental.GraphView.Node>().Cast<UnityEditor.Experimental.GraphView.GraphElement>().ToArray();
                Assert.AreEqual(2, selected.Length);
                var token = canvas.serializeGraphElements(selected);
                Assert.IsTrue(canvas.canPasteSerializedData(token));
                canvas.unserializeAndPaste("Paste", token);
                Assert.AreEqual(4, document.Nodes.Count);
                Assert.AreEqual(2, document.Edges.Count);
            }
            finally
            {
                if (window != null) window.Close();
                UnityEngine.Object.DestroyImmediate(document);
            }
        }

        [Test]
        public void GroupWindowKeyboardCopiesSelectedEntryAndPastesAfterSelection()
        {
            var document = ScriptableObject.CreateInstance<TestGroup>();
            var clipboardBefore = EditorGUIUtility.systemCopyBuffer;
            EditorWindow window = null;
            try
            {
                document.AddEntry(new TestEntry { Text = "first" });
                document.AddEntry(new TestEntry { Text = "second" });
                window = DocumentEditorOpening.Open(document, typeof(TestGroupWindow));
                typeof(GroupEditorBase).GetMethod("EnsureList", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(window, null);
                var list = (UnityEditorInternal.ReorderableList)typeof(GroupEditorBase).GetField("_list", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(window);
                list.index = 0;
                window.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.C, modifiers = EventModifiers.Control });
                window.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.V, modifiers = EventModifiers.Control });
                Assert.AreEqual(3, document.Entries.Count);
                Assert.AreEqual("first", ((TestEntry)document.Entries[1]).Text);
                Assert.AreNotEqual(document.Entries[0].Id, document.Entries[1].Id);
                Assert.AreEqual("second", ((TestEntry)document.Entries[2]).Text);
            }
            finally
            {
                EditorGUIUtility.systemCopyBuffer = clipboardBefore;
                if (window != null) window.Close();
                UnityEngine.Object.DestroyImmediate(document);
            }
        }

        [Test]
        public void GraphWindowKeyboardCopiesSelectedNodes()
        {
            var document = ScriptableObject.CreateInstance<TestGraph>();
            var clipboardBefore = EditorGUIUtility.systemCopyBuffer;
            EditorWindow window = null;
            try
            {
                document.AddNode(new TestNode());
                window = DocumentEditorOpening.Open(document, typeof(TestGraphWindow));
                var canvas = window.rootVisualElement.Q<UnityEditor.Experimental.GraphView.GraphView>();
                var node = canvas.graphElements.OfType<UnityEditor.Experimental.GraphView.Node>().First();
                canvas.AddToSelection(node);
                canvas.Focus();
                window.SendEvent(new Event { type = EventType.ValidateCommand, commandName = "Copy" });
                window.SendEvent(new Event { type = EventType.ExecuteCommand, commandName = "Copy" });
                window.SendEvent(new Event { type = EventType.ValidateCommand, commandName = "Paste" });
                window.SendEvent(new Event { type = EventType.ExecuteCommand, commandName = "Paste" });
                Assert.AreEqual(2, document.Nodes.Count);
                Assert.AreNotEqual(document.Nodes[0].Id, document.Nodes[1].Id);
            }
            finally
            {
                EditorGUIUtility.systemCopyBuffer = clipboardBefore;
                if (window != null) window.Close();
                UnityEngine.Object.DestroyImmediate(document);
            }
        }

        [Test]
        public void EntryClipboardCopiesValuesAndRejectsIncompatibleFamilies()
        {
            var group = ScriptableObject.CreateInstance<TestGroup>();
            try
            {
                var first = new TestEntry { Text = "original" };
                var second = new TestEntry { Text = "next" };
                group.AddEntry(first);
                group.AddEntry(second);
                var clipboard = typeof(GraphEditorBase).Assembly.GetType("Lumerith.GroupGraph.Editor.DocumentClipboard");
                var token = (string)clipboard.GetMethod("CopyEntry").Invoke(null, new object[] { first });
                first.Text = "changed";
                var canPaste = clipboard.GetMethod("CanPasteEntry");
                Assert.IsFalse((bool)canPaste.Invoke(null, new object[] { token, typeof(OtherNodeBase) }));
                Func<Type, bool> deny = type => false;
                Assert.IsFalse((bool)clipboard.GetMethod("CanPasteEntryWithPolicy").Invoke(null, new object[] { token, typeof(TestEntryBase), deny }));
                Assert.IsNull(clipboard.GetMethod("PasteEntryWithPolicy").Invoke(null, new object[] { token, group, typeof(TestEntryBase), 1, deny }));
                Assert.AreEqual(2, group.Entries.Count);
                var newId = (string)clipboard.GetMethod("PasteEntry").Invoke(null, new object[] { token, group, typeof(TestEntryBase), 1 });
                Assert.AreNotEqual(first.Id, newId);
                Assert.AreEqual("original", ((TestEntry)group.Entries[1]).Text);
                Assert.AreEqual(second.Id, group.Entries[2].Id);
                ((TestEntry)group.Entries[1]).Text = "copy";
                Assert.AreEqual("changed", first.Text);
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                Assert.AreEqual(2, group.Entries.Count);
            }
            finally { UnityEngine.Object.DestroyImmediate(group); }
        }

        [Test]
        public void GraphAndGroupPersistIndependently()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            var group = ScriptableObject.CreateInstance<TestGroup>();
            var first = new TestNode();
            var second = new TestNode();
            first.Position = new Vector2(10, 20);
            graph.AddNode(first);
            graph.AddNode(second);
            graph.AddEdge(new GraphEdge(first.Id, "next", second.Id));
            group.AddEntry(new TestEntry());
            AssetDatabase.CreateAsset(graph, _graphPath);
            AssetDatabase.CreateAsset(group, _groupPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(_graphPath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(_groupPath, ImportAssetOptions.ForceUpdate);
            var loadedGraph = AssetDatabase.LoadAssetAtPath<TestGraph>(_graphPath);
            var loadedGroup = AssetDatabase.LoadAssetAtPath<TestGroup>(_groupPath);
            Assert.AreEqual(first.Id, loadedGraph.Nodes[0].Id);
            Assert.AreEqual(new Vector2(10, 20), loadedGraph.Nodes[0].Position);
            Assert.AreEqual(second.Id, loadedGraph.Edges[0].TargetId);
            Assert.AreEqual("example", ((TestEntry)loadedGroup.Entries[0]).Text);
        }

        [Test]
        public void MovedFromRestoresPreviouslySerializedNodeType()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            graph.AddNode(new RenamedNode { Value = 77 });
            AssetDatabase.CreateAsset(graph, _graphPath);
            AssetDatabase.SaveAssets();
            var yaml = File.ReadAllText(_graphPath);
            StringAssert.Contains("class: RenamedNode", yaml);
            File.WriteAllText(_graphPath, yaml.Replace("class: RenamedNode", "class: LegacyMovedNode"));
            AssetDatabase.ImportAsset(_graphPath, ImportAssetOptions.ForceUpdate);
            var loaded = AssetDatabase.LoadAssetAtPath<TestGraph>(_graphPath);
            Assert.IsFalse(SerializationUtility.HasManagedReferencesWithMissingTypes(loaded));
            Assert.IsInstanceOf<RenamedNode>(loaded.Nodes[0]);
            Assert.AreEqual(77, ((RenamedNode)loaded.Nodes[0]).Value);
        }

        [Test]
        public void MissingNestedTypesBlockGraphAndGroupEditingWithoutLosingData()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            var group = ScriptableObject.CreateInstance<TestGroup>();
            graph.AddNode(new TestNode { Payload = new TestPayload { Value = 123 } });
            group.AddEntry(new TestEntry { Payload = new TestPayload { Value = 456 } });
            AssetDatabase.CreateAsset(graph, _graphPath);
            AssetDatabase.CreateAsset(group, _groupPath);
            AssetDatabase.SaveAssets();
            var graphYaml = File.ReadAllText(_graphPath);
            var groupYaml = File.ReadAllText(_groupPath);
            StringAssert.Contains("class: TestPayload", graphYaml);
            StringAssert.Contains("class: TestPayload", groupYaml);
            File.WriteAllText(_graphPath, graphYaml.Replace("class: TestPayload", "class: UnknownPayload"));
            File.WriteAllText(_groupPath, groupYaml.Replace("class: TestPayload", "class: UnknownPayload"));
            AssetDatabase.ImportAsset(_graphPath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(_groupPath, ImportAssetOptions.ForceUpdate);
            var loadedGraph = AssetDatabase.LoadAssetAtPath<TestGraph>(_graphPath);
            var loadedGroup = AssetDatabase.LoadAssetAtPath<TestGroup>(_groupPath);
            Assert.NotNull(loadedGraph.Nodes[0]);
            Assert.NotNull(loadedGroup.Entries[0]);
            Assert.IsTrue(SerializationUtility.HasManagedReferencesWithMissingTypes(loadedGraph));
            Assert.IsTrue(SerializationUtility.HasManagedReferencesWithMissingTypes(loadedGroup));
            var clipboard = typeof(GraphEditorBase).Assembly.GetType("Lumerith.GroupGraph.Editor.DocumentClipboard");
            Assert.IsNull(clipboard.GetMethod("CopyGraph").Invoke(null, new object[] { loadedGraph, new[] { loadedGraph.Nodes[0].Id } }));
            var entryToken = (string)clipboard.GetMethod("CopyEntry").Invoke(null, new object[] { new TestEntry() });
            Assert.IsNull(clipboard.GetMethod("PasteEntry").Invoke(null, new object[] { entryToken, loadedGroup, typeof(TestEntryBase), 1 }));
            var graphWindow = DocumentEditorOpening.Open(loadedGraph, typeof(TestGraphWindow));
            var groupWindow = DocumentEditorOpening.Open(loadedGroup, typeof(TestGroupWindow));
            try
            {
                var guard = typeof(GraphEditorBase).GetMethod("HasMissingNodes", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                Assert.IsTrue((bool)guard.Invoke(graphWindow, null));
                Assert.IsFalse(EditorUtility.IsDirty(loadedGraph));
                Assert.IsFalse(EditorUtility.IsDirty(loadedGroup));
                StringAssert.Contains("Value: 123", File.ReadAllText(_graphPath));
                StringAssert.Contains("Value: 456", File.ReadAllText(_groupPath));
            }
            finally { graphWindow.Close(); groupWindow.Close(); }
            File.WriteAllText(_graphPath, File.ReadAllText(_graphPath).Replace("class: UnknownPayload", "class: TestPayload"));
            File.WriteAllText(_groupPath, File.ReadAllText(_groupPath).Replace("class: UnknownPayload", "class: TestPayload"));
            AssetDatabase.ImportAsset(_graphPath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(_groupPath, ImportAssetOptions.ForceUpdate);
            loadedGraph = AssetDatabase.LoadAssetAtPath<TestGraph>(_graphPath);
            loadedGroup = AssetDatabase.LoadAssetAtPath<TestGroup>(_groupPath);
            Assert.IsFalse(SerializationUtility.HasManagedReferencesWithMissingTypes(loadedGraph));
            Assert.IsFalse(SerializationUtility.HasManagedReferencesWithMissingTypes(loadedGroup));
            Assert.AreEqual(123, ((TestNode)loadedGraph.Nodes[0]).Payload.Value);
            Assert.AreEqual(456, ((TestEntry)loadedGroup.Entries[0]).Payload.Value);
        }

        [Test]
        public void UndoRestoresEntriesAndNodeRemovalRemovesEdges()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            var group = ScriptableObject.CreateInstance<TestGroup>();
            try
            {
                var a = new TestNode();
                var b = new TestNode();
                graph.AddNode(a);
                graph.AddNode(b);
                graph.AddEdge(new GraphEdge(a.Id, "next", b.Id));
                graph.RemoveNode(a.Id);
                Assert.IsEmpty(graph.Edges);
                Undo.RecordObject(group, "Add entry");
                group.AddEntry(new TestEntry());
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                Assert.IsEmpty(group.Entries);
                Undo.PerformRedo();
                Assert.AreEqual(1, group.Entries.Count);
            }
            finally { UnityEngine.Object.DestroyImmediate(graph); UnityEngine.Object.DestroyImmediate(group); }
        }

        [Test]
        public void DocumentsOpenInSeparateWindowsAndReopenTheSameWindow()
        {
            var first = ScriptableObject.CreateInstance<TestGraph>();
            var second = ScriptableObject.CreateInstance<TestGraph>();
            var group = ScriptableObject.CreateInstance<TestGroup>();
            EditorWindow firstWindow = null;
            EditorWindow secondWindow = null;
            EditorWindow groupWindow = null;
            try
            {
                firstWindow = DocumentEditorOpening.Open(first, typeof(TestGraphWindow));
                secondWindow = DocumentEditorOpening.Open(second, typeof(TestGraphWindow));
                groupWindow = DocumentEditorOpening.Open(group, typeof(TestGroupWindow));
                Assert.AreNotSame(firstWindow, secondWindow);
                Assert.AreSame(firstWindow, DocumentEditorOpening.Open(first, typeof(TestGraphWindow)));
                Assert.AreSame(group, ((TestGroupWindow)groupWindow).Document);
                Assert.Throws<ArgumentException>(() => DocumentEditorOpening.Open(group, typeof(TestGraphWindow)));
            }
            finally
            {
                if (firstWindow != null) firstWindow.Close();
                if (secondWindow != null) secondWindow.Close();
                if (groupWindow != null) groupWindow.Close();
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
                UnityEngine.Object.DestroyImmediate(group);
            }
        }

        [Test]
        public void InspectorStateIsPerItemAndWindowAndIsClosedOnRemovalAndSwitch()
        {
            var graph = ScriptableObject.CreateInstance<TestGraph>();
            var group = ScriptableObject.CreateInstance<TestGroup>();
            var otherGroup = ScriptableObject.CreateInstance<TestGroup>();
            TestGraphWindow firstWindow = null;
            TestGraphWindow secondWindow = null;
            TestGroupWindow groupWindow = null;
            TestGroupWindow secondGroupWindow = null;
            StatefulNodeInspector.Closed = 0;
            StatefulEntryInspector.Closed = 0;
            try
            {
                var first = new StatefulNode();
                var second = new StatefulNode();
                graph.AddNode(first);
                graph.AddNode(second);
                firstWindow = ScriptableObject.CreateInstance<TestGraphWindow>();
                secondWindow = ScriptableObject.CreateInstance<TestGraphWindow>();
                firstWindow.OpenDocument(graph);
                secondWindow.OpenDocument(graph);
                var getNode = typeof(GraphEditorBase).GetMethod("GetNodeInspector", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var a = (StatefulNodeInspector)getNode.Invoke(firstWindow, new object[] { first });
                var again = getNode.Invoke(firstWindow, new object[] { first });
                var b = (StatefulNodeInspector)getNode.Invoke(firstWindow, new object[] { second });
                var otherWindow = (StatefulNodeInspector)getNode.Invoke(secondWindow, new object[] { first });
                Assert.AreSame(a, again);
                Assert.AreNotSame(a, b);
                Assert.AreNotSame(a, otherWindow);
                a.State = 42;
                Assert.AreEqual(0, b.State);
                Assert.AreEqual(0, otherWindow.State);
                graph.AddNode(new TestNode());
                EditorUtility.SetDirty(graph);
                var update = typeof(GraphEditorBase).GetMethod("OnEditorUpdate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                update.Invoke(firstWindow, null);
                update.Invoke(secondWindow, null);
                var firstCanvas = firstWindow.rootVisualElement.Q<UnityEditor.Experimental.GraphView.GraphView>();
                var secondCanvas = secondWindow.rootVisualElement.Q<UnityEditor.Experimental.GraphView.GraphView>();
                Assert.AreEqual(3, firstCanvas.graphElements.OfType<UnityEditor.Experimental.GraphView.Node>().Count());
                Assert.AreEqual(3, secondCanvas.graphElements.OfType<UnityEditor.Experimental.GraphView.Node>().Count());
                graph.RemoveNode(first.Id);
                var rebuild = typeof(GraphEditorBase).GetMethod("Rebuild", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                rebuild.Invoke(firstWindow, null);
                rebuild.Invoke(secondWindow, null);
                Assert.AreEqual(2, StatefulNodeInspector.Closed);
                firstWindow.OpenDocument(null);
                Assert.AreEqual(3, StatefulNodeInspector.Closed);
                firstWindow.OpenDocument(graph);
                getNode.Invoke(firstWindow, new object[] { second });
                UnityEngine.Object.DestroyImmediate(firstWindow);
                firstWindow = null;
                Assert.AreEqual(4, StatefulNodeInspector.Closed);

                var entryA = new StatefulEntry();
                var entryB = new StatefulEntry();
                group.AddEntry(entryA);
                group.AddEntry(entryB);
                groupWindow = ScriptableObject.CreateInstance<TestGroupWindow>();
                groupWindow.OpenDocument(group);
                secondGroupWindow = ScriptableObject.CreateInstance<TestGroupWindow>();
                secondGroupWindow.OpenDocument(group);
                var getEntry = typeof(GroupEditorBase).GetMethod("GetEntryInspector", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var inspectorA = (StatefulEntryInspector)getEntry.Invoke(groupWindow, new object[] { entryA });
                var inspectorB = (StatefulEntryInspector)getEntry.Invoke(groupWindow, new object[] { entryB });
                var otherEntryWindow = (StatefulEntryInspector)getEntry.Invoke(secondGroupWindow, new object[] { entryA });
                Assert.AreNotSame(inspectorA, inspectorB);
                Assert.AreNotSame(inspectorA, otherEntryWindow);
                inspectorA.State = 10;
                Assert.AreEqual(0, inspectorB.State);
                group.RemoveEntryAt(0);
                typeof(GroupEditorBase).GetMethod("RetainEntryInspectors", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(groupWindow, null);
                typeof(GroupEditorBase).GetMethod("RetainEntryInspectors", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(secondGroupWindow, null);
                Assert.AreEqual(2, StatefulEntryInspector.Closed);
                groupWindow.OpenDocument(otherGroup);
                Assert.AreEqual(3, StatefulEntryInspector.Closed);
            }
            finally
            {
                if (firstWindow != null) UnityEngine.Object.DestroyImmediate(firstWindow);
                if (secondWindow != null) UnityEngine.Object.DestroyImmediate(secondWindow);
                if (groupWindow != null) UnityEngine.Object.DestroyImmediate(groupWindow);
                if (secondGroupWindow != null) UnityEngine.Object.DestroyImmediate(secondGroupWindow);
                UnityEngine.Object.DestroyImmediate(graph);
                UnityEngine.Object.DestroyImmediate(group);
                UnityEngine.Object.DestroyImmediate(otherGroup);
            }
        }
    }
}
