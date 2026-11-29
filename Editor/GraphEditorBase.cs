using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace Lumerith.GroupGraph.Editor
{
    // Business windows supply a document, node family and optional connection policy.
    public abstract class GraphEditorBase : EditorWindow
    {
        [SerializeField] private GraphDocument _document;
        private GraphCanvas _canvas;
        private TypeSearchProvider _nodeSearch;
        private string _selectedId;
        private InspectorStore<NodeInspector> _nodeInspectors;
        private int _observedDirtyCount = -1;
        protected abstract Type NodeBaseType { get; }
        protected virtual Type DocumentType => typeof(GraphDocument);
        protected virtual bool CanConnect(NodeData source, string port, NodeData target) => source.Id != target.Id;
        protected virtual void OnNodeOpened(NodeData node) { }
        protected virtual void DrawNode(SerializedProperty node)
        {
            var data = node.managedReferenceValue as NodeData;
            var inspector = data == null ? null : GetNodeInspector(data);
            if (inspector == null) NodeInspector.DrawDefaultFields(node);
            else inspector.OnInspectorGUI(node);
        }

        public GraphDocument Document => _document;
        public void OpenDocument(GraphDocument document)
        {
            if (document != null && !DocumentType.IsInstanceOfType(document)) throw new ArgumentException("Unexpected graph document type.", nameof(document));
            if (_document != document) _nodeInspectors?.Clear();
            _document = document;
            _selectedId = null;
            titleContent = new GUIContent(document != null ? document.name : "Graph");
            Rebuild();
        }
        protected virtual void OnEnable() { Undo.undoRedoPerformed += Rebuild; EditorApplication.update += OnEditorUpdate; BuildUI(); }
        protected virtual void OnDisable()
        {
            Undo.undoRedoPerformed -= Rebuild;
            EditorApplication.update -= OnEditorUpdate;
            _nodeInspectors?.Clear();
            _nodeInspectors = null;
            if (_nodeSearch != null) DestroyImmediate(_nodeSearch);
            _nodeSearch = null;
        }

        private void BuildUI()
        {
            rootVisualElement.Clear();
            var toolbar = new IMGUIContainer(() =>
            {
                if (_document == null) EditorGUILayout.HelpBox("Open a graph asset in the Project window.", MessageType.Info);
                if (_document != null)
                {
                    if (ManagedReferenceSafety.HasMissing(_document)) EditorGUILayout.HelpBox(ManagedReferenceSafety.Describe(_document), MessageType.Error);
                    foreach (var issue in GraphValidation.Validate(_document)) EditorGUILayout.HelpBox(issue.Message, MessageType.Warning);
                }
            });
            rootVisualElement.Add(toolbar);
            var split = new TwoPaneSplitView(1, 270, TwoPaneSplitViewOrientation.Horizontal) { style = { flexGrow = 1 } };
            _canvas = new GraphCanvas(this) { style = { flexGrow = 1, minWidth = 160 } };
            split.Add(_canvas);
            var inspector = new IMGUIContainer(DrawInspector) { style = { minWidth = 160 } };
            split.Add(inspector);
            rootVisualElement.Add(split);
            Rebuild();
        }

        private bool HasMissingNodes() => ManagedReferenceSafety.HasMissing(_document) || GraphValidation.Validate(_document).Any(issue => issue.Code == "node.missing" || issue.Code == "node.id.empty" || issue.Code == "node.id.duplicate");

        private void DrawInspector()
        {
            EditorGUILayout.LabelField("Node", EditorStyles.boldLabel);
            if (_document == null || HasMissingNodes() || string.IsNullOrEmpty(_selectedId)) return;
            int index = -1;
            for (int i = 0; i < _document.Nodes.Count; i++) if (_document.Nodes[i].Id == _selectedId) { index = i; break; }
            if (index < 0) return;
            var serialized = new SerializedObject(_document);
            serialized.Update();
            DrawNode(serialized.FindProperty("_nodes").GetArrayElementAtIndex(index));
            if (serialized.ApplyModifiedProperties())
            {
                _canvas.RefreshNode(_selectedId);
                ObserveDocument();
                Repaint();
            }
        }

        private NodeInspector GetNodeInspector(NodeData data)
        {
            if (_nodeInspectors == null) _nodeInspectors = new InspectorStore<NodeInspector>(NodeInspectorRegistry.Find, inspector => inspector.OnClose());
            return _nodeInspectors.Get(data.Id, data.GetType());
        }

        private void Rebuild()
        {
            if (_nodeInspectors != null)
                _nodeInspectors.Retain(_document == null ? Enumerable.Empty<KeyValuePair<string, Type>>() : _document.Nodes.Where(node => node != null).Select(node => new KeyValuePair<string, Type>(node.Id, node.GetType())));
            if (_canvas != null) _canvas.Populate(_document);
            ObserveDocument();
            Repaint();
        }

        private void ObserveDocument() => _observedDirtyCount = _document == null ? -1 : EditorUtility.GetDirtyCount(_document);

        private void OnEditorUpdate()
        {
            if (_document != null && EditorUtility.GetDirtyCount(_document) != _observedDirtyCount) Rebuild();
        }
        private void Mutate(string label, Action action)
        {
            Undo.RecordObject(_document, label);
            action();
            EditorUtility.SetDirty(_document);
            ObserveDocument();
        }

        private sealed class GraphCanvas : GraphView
        {
            private readonly GraphEditorBase _owner;
            private GraphDocument _graph;
            private bool _loading;
            public GraphCanvas(GraphEditorBase owner)
            {
                _owner = owner;
                Insert(0, new GridBackground());
                SetupZoom(ContentZoomer.DefaultMinScale, ContentZoomer.DefaultMaxScale);
                this.AddManipulator(new ContentDragger());
                this.AddManipulator(new SelectionDragger());
                this.AddManipulator(new RectangleSelector());
                graphViewChanged = Changed;
                nodeCreationRequest = request => ShowNodeMenu(request.screenMousePosition);
                serializeGraphElements = elements => _graph == null || _owner.HasMissingNodes()
                    ? null : DocumentClipboard.CopyGraph(_graph, elements.OfType<NodeView>().Select(node => node.Data.Id));
                canPasteSerializedData = data => _graph != null && !_owner.HasMissingNodes() && DocumentClipboard.CanPasteGraph(data, _owner.NodeBaseType);
                unserializeAndPaste = (operation, data) =>
                {
                    if (_graph == null || _owner.HasMissingNodes()) return;
                    var pasted = DocumentClipboard.PasteGraph(data, _graph, _owner.NodeBaseType, _owner.CanConnect);
                    if (pasted.Count == 0) return;
                    _owner.Rebuild();
                    ClearSelection();
                    var ids = new HashSet<string>(pasted);
                    foreach (var node in graphElements.OfType<NodeView>()) if (ids.Contains(node.Data.Id)) AddToSelection(node);
                    _owner._selectedId = pasted[pasted.Count - 1];
                    _owner.Repaint();
                };
            }

            public void Populate(GraphDocument graph)
            {
                var selectedNodes = _graph == graph ? new HashSet<string>(selection.OfType<NodeView>().Select(node => node.Data.Id)) : new HashSet<string>();
                _loading = true;
                try
                {
                    DeleteElements(graphElements.ToList());
                    _graph = graph;
                    if (_graph != null)
                    {
                        var nodes = new Dictionary<string, NodeView>();
                        foreach (var data in _graph.Nodes)
                        {
                            if (data == null || string.IsNullOrWhiteSpace(data.Id) || nodes.ContainsKey(data.Id)) continue;
                            var view = new NodeView(data, _owner);
                            nodes.Add(data.Id, view);
                            AddElement(view);
                            if (selectedNodes.Contains(data.Id)) AddToSelection(view);
                        }
                        foreach (var edge in _graph.Edges) AddEdgeView(edge, nodes);
                    }
                }
                finally { _loading = false; }
            }

            public void RefreshNode(string id)
            {
                if (_graph == null || string.IsNullOrEmpty(id)) return;
                var data = _graph.Nodes.FirstOrDefault(node => node != null && node.Id == id);
                var view = graphElements.OfType<NodeView>().FirstOrDefault(node => node.Data.Id == id);
                if (data == null || view == null) { Populate(_graph); return; }
                var keys = NodeView.GetOutputKeys(data);
                if (view.Outputs.Keys.SequenceEqual(keys))
                {
                    view.SetData(data);
                    return;
                }

                var selected = selection.Contains(view);
                _loading = true;
                try
                {
                    var incident = edges.ToList().Where(edge => edge.input?.node == view || edge.output?.node == view).Cast<GraphElement>().ToList();
                    DeleteElements(incident);
                    DeleteElements(new GraphElement[] { view });
                    var replacement = new NodeView(data, _owner);
                    AddElement(replacement);
                    if (selected) AddToSelection(replacement);
                    var nodes = graphElements.OfType<NodeView>().GroupBy(node => node.Data.Id).ToDictionary(group => group.Key, group => group.First());
                    foreach (var edge in _graph.Edges)
                        if (edge != null && (edge.SourceId == id || edge.TargetId == id)) AddEdgeView(edge, nodes);
                }
                finally { _loading = false; }
            }

            private void AddEdgeView(GraphEdge edge, Dictionary<string, NodeView> nodes)
            {
                if (edge == null || string.IsNullOrWhiteSpace(edge.SourceId) || string.IsNullOrWhiteSpace(edge.TargetId) || string.IsNullOrWhiteSpace(edge.Port) || !nodes.TryGetValue(edge.SourceId, out var from) || !nodes.TryGetValue(edge.TargetId, out var to) || !from.Outputs.TryGetValue(edge.Port, out var output)) return;
                AddElement(output.ConnectTo(to.Input));
            }

            public override List<Port> GetCompatiblePorts(Port startPort, NodeAdapter nodeAdapter)
            {
                return ports.ToList().Where(port => port.direction != startPort.direction && port.node != startPort.node).ToList();
            }

            private void AddNode(Type nodeType, Vector2 position)
            {
                var node = (NodeData)Activator.CreateInstance(nodeType);
                node.Title = nodeType.Name;
                node.Position = position;
                _owner.Mutate("Add Node", () => _graph.AddNode(node));
                _owner.Rebuild();
            }

            private void ShowNodeMenu(Vector2 screenPosition)
            {
                if (_graph == null || _owner.HasMissingNodes()) return;
                var position = contentViewContainer.WorldToLocal(screenPosition - _owner.position.position);
                var document = _graph;
                if (_owner._nodeSearch == null)
                {
                    _owner._nodeSearch = ScriptableObject.CreateInstance<TypeSearchProvider>();
                    _owner._nodeSearch.hideFlags = HideFlags.HideAndDontSave;
                }
                _owner._nodeSearch.Configure(
                    TypeDiscovery.ConcreteTypes(_owner.NodeBaseType).Where(type => typeof(NodeData).IsAssignableFrom(type)),
                    nodeType => { if (_graph == document && _graph != null && !_owner.HasMissingNodes()) AddNode(nodeType, position); });
                SearchWindow.Open(new SearchWindowContext(screenPosition), _owner._nodeSearch);
            }

            private GraphViewChange Changed(GraphViewChange change)
            {
                if (_loading || _graph == null) return change;
                if (_owner.HasMissingNodes()) { change.edgesToCreate?.Clear(); change.elementsToRemove?.Clear(); return change; }
                if (change.edgesToCreate != null)
                {
                    foreach (var edge in change.edgesToCreate.ToArray())
                    {
                        var from = (NodeView)edge.output.node;
                        var to = (NodeView)edge.input.node;
                        var port = (string)edge.output.userData;
                        if (!_owner.CanConnect(from.Data, port, to.Data) || _graph.Edges.Any(e => e != null && e.SourceId == from.Data.Id && e.Port == port && e.TargetId == to.Data.Id))
                        { change.edgesToCreate.Remove(edge); continue; }
                        _owner.Mutate("Connect Nodes", () => _graph.AddEdge(new GraphEdge(from.Data.Id, port, to.Data.Id)));
                    }
                }
                if (change.elementsToRemove != null)
                {
                    var elements = change.elementsToRemove.ToArray();
                    _owner.Mutate("Delete Graph Elements", () =>
                    {
                        foreach (var edge in elements.OfType<Edge>())
                            _graph.RemoveEdge(((NodeView)edge.output.node).Data.Id, (string)edge.output.userData, ((NodeView)edge.input.node).Data.Id);
                        foreach (var node in elements.OfType<NodeView>()) _graph.RemoveNode(node.Data.Id);
                    });
                    if (_owner._nodeInspectors != null)
                        _owner._nodeInspectors.Retain(_graph.Nodes.Where(node => node != null).Select(node => new KeyValuePair<string, Type>(node.Id, node.GetType())));
                }
                if (change.movedElements != null)
                {
                    var moved = change.movedElements.OfType<NodeView>().ToArray();
                    if (moved.Length != 0) _owner.Mutate("Move Nodes", () => { foreach (var node in moved) node.Data.Position = node.GetPosition().position; });
                }
                return change;
            }

            private sealed class NodeView : Node
            {
                public NodeData Data { get; private set; }
                public Port Input { get; }
                public Dictionary<string, Port> Outputs { get; } = new Dictionary<string, Port>();
                public NodeView(NodeData data, GraphEditorBase owner)
                {
                    SetData(data);
                    SetPosition(new Rect(data.Position, new Vector2(200, 150)));
                    Input = InstantiatePort(Orientation.Horizontal, Direction.Input, Port.Capacity.Multi, typeof(bool));
                    Input.portName = "In";
                    inputContainer.Add(Input);
                    foreach (var key in GetOutputKeys(data))
                    {
                        var output = InstantiatePort(Orientation.Horizontal, Direction.Output, Port.Capacity.Multi, typeof(bool));
                        output.portName = key;
                        output.userData = key;
                        Outputs.Add(key, output);
                        outputContainer.Add(output);
                    }
                    RefreshExpandedState();
                    RefreshPorts();
                    RegisterCallback<MouseDownEvent>(evt =>
                    {
                        owner._selectedId = Data.Id;
                        owner.Repaint();
                        if (evt.button == 0 && evt.clickCount == 2)
                        {
                            var inspector = owner.GetNodeInspector(Data);
                            if (inspector == null || !inspector.OnDoubleClick(Data, owner._document, owner)) owner.OnNodeOpened(Data);
                        }
                    });
                }

                public void SetData(NodeData data) { Data = data; title = data.Title; }

                public static List<string> GetOutputKeys(NodeData data)
                {
                    var result = new List<string>();
                    try
                    {
                        foreach (var key in data.OutputPorts ?? Array.Empty<string>())
                            if (!string.IsNullOrWhiteSpace(key) && !result.Contains(key)) result.Add(key);
                    }
                    catch (Exception) { /* GraphValidation reports the error without losing data. */ }
                    return result;
                }
            }
        }
    }
}
