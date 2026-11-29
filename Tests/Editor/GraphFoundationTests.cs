using System;
using System.Linq;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Scripting.APIUpdating;
using Lumerith.GroupGraph.Editor;

namespace Lumerith.GroupGraph.Tests
{
    [Serializable] public abstract class TestNodeBase : NodeData { }
    [Serializable] public sealed class TestPayload { public int Value = 314; }
    [Serializable] public sealed class TestNode : TestNodeBase { public int Value = 7; public UnityEngine.Object Reference; [SerializeReference] public TestPayload Payload; }
    [Serializable, MovedFrom(true, "Lumerith.GroupGraph.Tests", "Lumerith.GroupGraph.Tests", "LegacyMovedNode")]
    public sealed class RenamedNode : TestNodeBase { public int Value = 42; }
    [Serializable] public sealed class InvalidPortsNode : TestNodeBase { public override System.Collections.Generic.IEnumerable<string> OutputPorts => new[] { "", "next", "next" }; }
    [Serializable] public sealed class DynamicPortNode : TestNodeBase
    {
        public bool Extra;
        public override System.Collections.Generic.IEnumerable<string> OutputPorts => Extra ? new[] { "next", "extra" } : new[] { "next" };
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
    [Serializable] public sealed class TestEntry : TestEntryBase { public string Text = "example"; [SerializeReference] public TestPayload Payload; }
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
    }
    public sealed class TestGroupWindow : GroupEditorBase
    {
        protected override Type EntryBaseType => typeof(TestEntryBase);
        protected override Type DocumentType => typeof(TestGroup);
    }

    public sealed class GraphFoundationTests
    {
        private string _graphPath;
        private string _groupPath;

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
        public void DiscoveryFiltersBusinessFamilies()
        {
            CollectionAssert.Contains(TypeDiscovery.ConcreteTypes(typeof(TestNodeBase)), typeof(TestNode));
            CollectionAssert.DoesNotContain(TypeDiscovery.ConcreteTypes(typeof(TestNodeBase)), typeof(OtherNode));
            CollectionAssert.Contains(TypeDiscovery.ConcreteTypes(typeof(TestEntryBase)), typeof(TestEntry));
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
                var pastedIds = (System.Collections.Generic.IReadOnlyList<string>)paste.Invoke(null, new object[] { token, target, typeof(TestNodeBase), null });
                Assert.AreEqual(2, target.Nodes.Count);
                Assert.AreEqual(1, target.Edges.Count);
                Assert.AreNotEqual(first.Id, pastedIds[0]);
                Assert.AreNotEqual(second.Id, pastedIds[1]);
                Assert.AreEqual(12, ((TestNode)target.Nodes[0]).Value);
                Assert.AreSame(asset, ((TestNode)target.Nodes[0]).Reference);
                Assert.AreEqual(pastedIds[0], target.Edges[0].SourceId);
                Assert.AreEqual(pastedIds[1], target.Edges[0].TargetId);
                var again = (System.Collections.Generic.IReadOnlyList<string>)paste.Invoke(null, new object[] { token, target, typeof(TestNodeBase), null });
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
                var ids = (System.Collections.Generic.IReadOnlyList<string>)pasteGraph.Invoke(null, new object[] { token, target, typeof(TestNodeBase), null });
                Assert.AreEqual(ids[1], ((ReferenceNode)target.Nodes[0]).TargetId);
                Assert.AreEqual("external", ((ReferenceNode)target.Nodes[1]).TargetId);
                Assert.AreEqual(second.Id, first.TargetId);
                first.Fail = true;
                token = (string)copyGraph.Invoke(null, new object[] { source, new[] { first.Id } });
                Assert.Throws<System.Reflection.TargetInvocationException>(() => pasteGraph.Invoke(null, new object[] { token, target, typeof(TestNodeBase), null }));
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
