using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Lumerith.GroupGraph.Editor;

namespace Lumerith.GroupGraph.Tests
{
    [Serializable] public abstract class TestNodeBase : NodeData { }
    [Serializable] public sealed class TestNode : TestNodeBase { public int Value = 7; }
    [Serializable] public sealed class CustomInspectorNode : TestNodeBase { [Header("Settings")] public int Amount = 2; }
    [NodeInspector(typeof(CustomInspectorNode))]
    public sealed class CustomInspectorNodeEditor : NodeInspector { }
    [Serializable, NodeMenu("Labeled Node", "Tools/Testing")] public sealed class CategorizedTestNode : TestNodeBase { }
    [Serializable] public abstract class OtherNodeBase : NodeData { }
    [Serializable] public sealed class OtherNode : OtherNodeBase { }
    [Serializable] public abstract class TestEntryBase : EntryData { }
    [Serializable] public sealed class TestEntry : TestEntryBase { public string Text = "example"; }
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
        public void NodeSearchUsesOptionalCategoriesAndSelectsTheConcreteType()
        {
            var providerType = typeof(GraphEditorBase).Assembly.GetType("Lumerith.GroupGraph.Editor.NodeSearchProvider");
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
    }
}
