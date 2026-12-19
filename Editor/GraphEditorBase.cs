using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace Lumerith.GroupGraph.Editor
{
    // Business windows supply a document, node family and optional editing policies.
    public abstract class GraphEditorBase : EditorWindow
    {
        [SerializeField] private GraphDocument _document;
        private GraphCanvas _canvas;
        private TypeSearchProvider _nodeSearch;
        private string _selectedId;
        private InspectorStore<NodeInspector> _nodeInspectors;
        private int _observedDirtyCount = -1;
        private GraphDocument _validatedDocument;
        private int _validatedDirtyCount, _validatedNodeCount, _validatedEdgeCount;
        private IReadOnlyList<GraphIssue> _validationIssues;
        private bool _hasInvalidNodes;
        private string _indicatorNodeId;
        private string _indicatorText;
        private Color _indicatorColor;
        protected abstract Type NodeBaseType { get; }
        protected virtual Type DocumentType => typeof(GraphDocument);
        protected virtual bool CanCreateNode(Type nodeType) => true;
        protected virtual bool CanCopyNode(NodeData node) => true;
        protected virtual bool CanConnect(NodeData source, string port, NodeData target) => source.Id != target.Id;
        protected virtual void OnNodeOpened(NodeData node) { }
        // Called only after a node is actually added, never while searching connection candidates.
        protected virtual void OnNodeAdded(NodeData node) { }
        // Return null to retain GraphView's default appearance.
        protected virtual Color? GetNodeColor(NodeData node) => null;
        protected virtual Color? GetSlotColor(NodeData node, Slot slot, bool isInput) => null;
        protected virtual Color? GetEdgeColor(NodeData source, Slot output, NodeData target, Slot input) => null;
        protected virtual void DrawNode(SerializedProperty node)
        {
            var data = node.managedReferenceValue as NodeData;
            var inspector = data == null ? null : GetNodeInspector(data);
            if (inspector == null) NodeInspector.DrawDefaultFields(node);
            else inspector.OnInspectorGUI(node);
        }

        public GraphDocument Document => _document;
        public string SelectedNodeId => _selectedId;
        public bool SelectNode(string id)
        {
            if (_document == null || string.IsNullOrEmpty(id) || !_document.Nodes.Any(node => node != null && node.Id == id)) return false;
            _selectedId = id;
            _canvas?.SelectNode(id);
            Repaint();
            return true;
        }
        protected void RefreshDocumentView() => Rebuild();
        // Re-evaluate presentation without rebuilding the graph or changing its selection.
        protected void RefreshGraphStyles() => _canvas?.RefreshStyles();
        protected void SetNodeIndicator(string nodeId, string text, Color color)
        {
            _indicatorNodeId = nodeId;
            _indicatorText = text;
            _indicatorColor = color;
            _canvas?.RefreshIndicators();
        }
        private GraphDocumentEditPolicy EditPolicy => _document == null ? null : DocumentEditPolicies.FindGraph(_document.GetType());
        private Type EffectiveNodeBaseType => EditPolicy?.NodeBaseType ?? NodeBaseType;
        private bool CanCreateNodeForDocument(Type type) => EditPolicy?.CanCreateNode(_document, type) ?? CanCreateNode(type);
        private bool CanConnectForDocument(NodeData source, string output, NodeData target) =>
            EditPolicy?.CanConnect(_document, source, output, target) ?? CanConnect(source, output, target);
        public GraphEditSession BeginEdit() => EditPolicy?.BeginEdit(_document) ?? new GraphEditSession(_document, NodeBaseType, CanConnect, CanCreateNode);

        private IEnumerable<Type> CreatableNodeTypes() => TypeDiscovery.ConcreteTypes(EffectiveNodeBaseType)
            .Where(type => typeof(NodeData).IsAssignableFrom(type) && CanCreateNodeForDocument(type));
        public void OpenDocument(GraphDocument document)
        {
            if (document != null && !DocumentType.IsInstanceOfType(document)) throw new ArgumentException("Unexpected graph document type.", nameof(document));
            if (_document != document) { _nodeSearch?.CloseWindow(); _nodeInspectors?.Clear(); }
            _document = document;
            _selectedId = null;
            titleContent = new GUIContent(document != null ? document.name : "Graph");
            Rebuild();
        }
        protected virtual void OnEnable()
        {
            Undo.undoRedoPerformed += Rebuild;
            EditorApplication.update += OnEditorUpdate;
            EditorApplication.projectChanged += InvalidateValidation;
            BuildUI();
        }
        protected virtual void OnDisable()
        {
            Undo.undoRedoPerformed -= Rebuild;
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.projectChanged -= InvalidateValidation;
            InvalidateValidation();
            _nodeInspectors?.Clear();
            _nodeInspectors = null;
            if (_nodeSearch != null) { _nodeSearch.CloseWindow(); DestroyImmediate(_nodeSearch); }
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
                    foreach (var issue in ValidationIssues()) EditorGUILayout.HelpBox(issue.Message, MessageType.Warning);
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

        private void InvalidateValidation()
        {
            _validationIssues = null;
            _validatedDocument = null;
        }

        private IReadOnlyList<GraphIssue> ValidationIssues()
        {
            int dirtyCount = EditorUtility.GetDirtyCount(_document);
            if (_validationIssues == null || _validatedDocument != _document || _validatedDirtyCount != dirtyCount ||
                _validatedNodeCount != _document.Nodes.Count || _validatedEdgeCount != _document.Edges.Count)
            {
                _validationIssues = GraphValidation.Validate(_document);
                _validatedDocument = _document;
                _validatedDirtyCount = dirtyCount;
                _validatedNodeCount = _document.Nodes.Count;
                _validatedEdgeCount = _document.Edges.Count;
                _hasInvalidNodes = _validationIssues.Any(issue => issue.Code == "node.missing" || issue.Code == "node.id.empty" || issue.Code == "node.id.duplicate");
            }
            return _validationIssues;
        }

        private bool HasMissingNodes()
        {
            if (ManagedReferenceSafety.HasMissing(_document)) return true;
            ValidationIssues();
            return _hasInvalidNodes;
        }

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
                InvalidateValidation();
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
            InvalidateValidation();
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
            InvalidateValidation();
            ObserveDocument();
        }

        private sealed class GraphCanvas : GraphView
        {
            private readonly GraphEditorBase _owner;
            private readonly IEdgeConnectorListener _edgeConnector;
            private GraphDocument _graph;
            private readonly Dictionary<string, NodeView> _nodeViews = new Dictionary<string, NodeView>(StringComparer.Ordinal);
            private bool _loading;
            public GraphCanvas(GraphEditorBase owner)
            {
                _owner = owner;
                _edgeConnector = new EdgeListener(this);
                Insert(0, new GridBackground());
                SetupZoom(ContentZoomer.DefaultMinScale, ContentZoomer.DefaultMaxScale);
                this.AddManipulator(new ContentDragger());
                this.AddManipulator(new SelectionDragger());
                this.AddManipulator(new RectangleSelector());
                graphViewChanged = Changed;
                nodeCreationRequest = request => ShowNodeMenu(request.screenMousePosition);
                serializeGraphElements = elements => _graph == null || _owner.HasMissingNodes()
                    ? null : DocumentClipboard.CopyGraph(_graph, elements.OfType<NodeView>()
                        .Where(node => _owner.CanCopyNode(node.Data)).Select(node => node.Data.Id));
                canPasteSerializedData = data => _graph != null && !_owner.HasMissingNodes() &&
                    DocumentClipboard.CanPasteGraph(data, _owner.EffectiveNodeBaseType, _owner.CanCreateNodeForDocument);
                unserializeAndPaste = (operation, data) =>
                {
                    if (_graph == null || _owner.HasMissingNodes()) return;
                    var pasted = DocumentClipboard.PasteGraph(data, _graph, _owner.EffectiveNodeBaseType, _owner.CanConnectForDocument, _owner.CanCreateNodeForDocument);
                    if (pasted.Count == 0) return;
                    _owner.Rebuild();
                    ClearSelection();
                    var ids = new HashSet<string>(pasted);
                    foreach (var node in graphElements.OfType<NodeView>()) if (ids.Contains(node.Data.Id)) AddToSelection(node);
                    _owner._selectedId = pasted[pasted.Count - 1];
                    _owner.Repaint();
                };
            }

            public void SelectNode(string id)
            {
                if (!_nodeViews.TryGetValue(id, out var node)) return;
                ClearSelection();
                AddToSelection(node);
            }

            public void Populate(GraphDocument graph)
            {
                var selectedNodes = _graph == graph ? new HashSet<string>(selection.OfType<NodeView>().Select(node => node.Data.Id)) : new HashSet<string>();
                _loading = true;
                try
                {
                    DeleteElements(graphElements.ToList());
                    _nodeViews.Clear();
                    _graph = graph;
                    if (_graph != null)
                    {
                        foreach (var data in _graph.Nodes)
                        {
                            if (data == null || string.IsNullOrWhiteSpace(data.Id) || _nodeViews.ContainsKey(data.Id)) continue;
                            var view = new NodeView(data, _owner, _edgeConnector);
                            _nodeViews.Add(data.Id, view);
                            AddElement(view);
                            if (selectedNodes.Contains(data.Id)) AddToSelection(view);
                        }
                        foreach (var edge in _graph.Edges) AddEdgeView(edge, _nodeViews);
                    }
                }
                finally { _loading = false; }
            }

            public void RefreshIndicators()
            {
                foreach (var node in _nodeViews.Values) node.RefreshIndicator();
            }

            public void RefreshStyles()
            {
                foreach (var node in _nodeViews.Values) node.RefreshStyle();
                foreach (var edge in edges.OfType<StyledEdge>()) RefreshEdgeStyle(edge);
            }

            private void RefreshEdgeStyle(StyledEdge edge)
            {
                if (!(edge.output?.node is NodeView from) || !(edge.input?.node is NodeView to)) return;
                var output = SlotConnections.Find(from.Data, false, edge.output.userData as string);
                var input = SlotConnections.Find(to.Data, true, edge.input.userData as string);
                edge.SetColor(output == null || input == null ? null : _owner.GetEdgeColor(from.Data, output, to.Data, input));
            }

            public void RefreshNode(string id)
            {
                if (_graph == null || string.IsNullOrEmpty(id)) return;
                _owner.InvalidateValidation();
                var data = _graph.Nodes.FirstOrDefault(node => node != null && node.Id == id);
                if (data == null || !_nodeViews.TryGetValue(id, out var view)) { Populate(_graph); return; }
                var inputs = NodeView.GetSlots(data, true);
                var outputs = NodeView.GetSlots(data, false);
                if (view.Inputs.Keys.SequenceEqual(inputs.Select(slot => slot.Id)) && view.Outputs.Keys.SequenceEqual(outputs.Select(slot => slot.Id)) &&
                    view.Inputs.Values.Select(port => port.portName).SequenceEqual(inputs.Select(slot => slot.Name)) && view.Outputs.Values.Select(port => port.portName).SequenceEqual(outputs.Select(slot => slot.Name)))
                {
                    view.SetData(data);
                    RefreshStyles();
                    return;
                }

                var selected = selection.Contains(view);
                _loading = true;
                try
                {
                    var incident = edges.ToList().Where(edge => edge.input?.node == view || edge.output?.node == view).Cast<GraphElement>().ToList();
                    DeleteElements(incident);
                    DeleteElements(new GraphElement[] { view });
                    var replacement = new NodeView(data, _owner, _edgeConnector);
                    AddElement(replacement);
                    if (selected) AddToSelection(replacement);
                    _nodeViews[id] = replacement;
                    foreach (var edge in _graph.Edges)
                        if (edge != null && (edge.SourceId == id || edge.TargetId == id)) AddEdgeView(edge, _nodeViews);
                }
                finally { _loading = false; }
            }

            private void AddEdgeView(GraphEdge edge, Dictionary<string, NodeView> nodes)
            {
                if (edge == null || string.IsNullOrWhiteSpace(edge.SourceId) || string.IsNullOrWhiteSpace(edge.TargetId) || string.IsNullOrWhiteSpace(edge.Port) || !nodes.TryGetValue(edge.SourceId, out var from) || !nodes.TryGetValue(edge.TargetId, out var to) || !from.Outputs.TryGetValue(edge.Port, out var output) || !to.Inputs.TryGetValue(edge.TargetPort, out var input)) return;
                var view = output.ConnectTo<StyledEdge>(input);
                AddElement(view);
                RefreshEdgeStyle(view);
            }

            public override List<Port> GetCompatiblePorts(Port startPort, NodeAdapter nodeAdapter)
            {
                return ports.ToList().Where(port =>
                {
                    if (port.direction == startPort.direction || port.node == startPort.node) return false;
                    var output = startPort.direction == Direction.Output ? startPort : port;
                    var input = startPort.direction == Direction.Input ? startPort : port;
                    return output.node is NodeView from && input.node is NodeView to &&
                           CanConnect(from.Data, (string)output.userData, to.Data, (string)input.userData);
                }).ToList();
            }

            private bool CanConnect(NodeData from, string output, NodeData to, string input) =>
                GraphEditing.CanConnect(from, output, to, input, _owner.CanConnectForDocument);

            private void Connect(NodeData from, string output, NodeData to, string input)
            {
                GraphEditing.Connect(_graph, from, output, to, input, _owner.CanConnectForDocument);
            }

            private sealed class EdgeListener : IEdgeConnectorListener
            {
                private readonly GraphCanvas _canvas;
                public EdgeListener(GraphCanvas canvas) { _canvas = canvas; }
                public void OnDropOutsidePort(Edge edge, Vector2 position)
                {
                    var port = edge.output ?? edge.input;
                    if (port != null) _canvas.ShowConnectedNodeMenu(port, position + _canvas._owner.position.position);
                }
                public void OnDrop(GraphView graphView, Edge edge)
                {
                    if (edge.input == null || edge.output == null) return;
                    var change = new GraphViewChange { edgesToCreate = new List<Edge> { edge } };
                    if (graphView.graphViewChanged != null) change = graphView.graphViewChanged(change);
                    if (change.edgesToCreate == null) return;
                    foreach (var accepted in change.edgesToCreate)
                    {
                        graphView.AddElement(accepted);
                        accepted.input.Connect(accepted);
                        accepted.output.Connect(accepted);
                    }
                    if (change.edgesToCreate.Count != 0) _canvas._owner.Rebuild();
                }
            }

            private sealed class GraphPort : Port
            {
                public Color DefaultColor { get; }
                public bool HasCustomColor { get; set; }
                public GraphPort(Direction direction, IEdgeConnectorListener listener)
                    : base(Orientation.Horizontal, direction, Capacity.Multi, typeof(bool))
                {
                    DefaultColor = portColor;
                    m_EdgeConnector = new EdgeConnector<Edge>(listener);
                    this.AddManipulator(m_EdgeConnector);
                }

                public void ApplyColor(Color color)
                {
                    portColor = color;
                    var connector = this.Q("connector");
                    if (connector == null) return;
                    connector.style.borderLeftColor = color;
                    connector.style.borderRightColor = color;
                    connector.style.borderTopColor = color;
                    connector.style.borderBottomColor = color;
                }
            }

            private sealed class StyledEdge : Edge
            {
                private Color? _color;
                public StyledEdge() { }
                public void SetColor(Color? color) { _color = color; UpdateEdgeControl(); }
                public override bool UpdateEdgeControl()
                {
                    bool updated = base.UpdateEdgeControl();
                    if (updated) ApplyColor();
                    return updated;
                }
                public override void OnUnselected() { base.OnUnselected(); ApplyColor(); }
                protected override void OnCustomStyleResolved(ICustomStyle styles) { base.OnCustomStyleResolved(styles); ApplyColor(); }
                private void ApplyColor()
                {
                    if (selected || !_color.HasValue) return;
                    edgeControl.inputColor = _color.Value;
                    edgeControl.outputColor = _color.Value;
                }
            }

            private sealed class ConnectionCandidate
            {
                public NodeData Node;
                public string Port;
                public string Name;
            }

            private List<ConnectionCandidate> ConnectedCandidates(NodeData origin, string originPort, Direction direction)
            {
                var candidates = new List<ConnectionCandidate>();
                foreach (var type in _owner.CreatableNodeTypes())
                {
                    try
                    {
                        var node = (NodeData)Activator.CreateInstance(type);
                        node.Title = type.Name;
                        foreach (var slot in NodeView.GetSlots(node, direction == Direction.Output))
                        {
                            var valid = direction == Direction.Output
                                ? CanConnect(origin, originPort, node, slot.Id)
                                : CanConnect(node, slot.Id, origin, originPort);
                            if (valid) candidates.Add(new ConnectionCandidate { Node = node, Port = slot.Id, Name = slot.Name });
                        }
                    }
                    catch (Exception exception) { Debug.LogWarning($"Could not evaluate node type {type.FullName}: {exception.Message}"); }
                }
                return candidates;
            }

            private void ShowConnectedNodeMenu(Port port, Vector2 screenPosition)
            {
                if (_graph == null || _owner.HasMissingNodes() || !(port.node is NodeView view)) return;
                var originId = view.Data.Id;
                var direction = port.direction;
                var candidates = ConnectedCandidates(view.Data, (string)port.userData, direction);
                var document = _graph;
                var position = contentViewContainer.WorldToLocal(screenPosition - _owner.position.position);
                if (_owner._nodeSearch == null)
                {
                    _owner._nodeSearch = ScriptableObject.CreateInstance<TypeSearchProvider>();
                    _owner._nodeSearch.hideFlags = HideFlags.HideAndDontSave;
                }
                _owner._nodeSearch.ConfigureConnected(candidates.Select(item => (item.Node.GetType(), item.Name, (object)item)), selected =>
                {
                    if (_graph != document || _graph == null || _owner.HasMissingNodes()) return;
                    var origin = _graph.Nodes.FirstOrDefault(node => node != null && node.Id == originId);
                    if (origin == null || !(selected is ConnectionCandidate candidate) || !_owner.CanCreateNodeForDocument(candidate.Node.GetType())) return;
                    var from = direction == Direction.Output ? origin : candidate.Node;
                    var to = direction == Direction.Output ? candidate.Node : origin;
                    var output = direction == Direction.Output ? (string)port.userData : candidate.Port;
                    var input = direction == Direction.Output ? candidate.Port : (string)port.userData;
                    if (!CanConnect(from, output, to, input)) return;
                    candidate.Node.Position = position;
                    _owner.Mutate("Create Connected Node", () =>
                    {
                        _graph.AddNode(candidate.Node);
                        _owner.OnNodeAdded(candidate.Node);
                        Connect(from, output, to, input);
                    });
                    _owner.Rebuild();
                });
                _owner._nodeSearch.OpenWindow(new SearchWindowContext(screenPosition));
            }

            private void AddNode(Type nodeType, Vector2 position)
            {
                if (!_owner.CanCreateNodeForDocument(nodeType)) return;
                var node = (NodeData)Activator.CreateInstance(nodeType);
                node.Title = nodeType.Name;
                node.Position = position;
                _owner.Mutate("Add Node", () => { _graph.AddNode(node); _owner.OnNodeAdded(node); });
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
                    _owner.CreatableNodeTypes(),
                    nodeType => { if (_graph == document && _graph != null && !_owner.HasMissingNodes()) AddNode(nodeType, position); });
                _owner._nodeSearch.OpenWindow(new SearchWindowContext(screenPosition));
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
                        var input = (string)edge.input.userData;
                        if (!CanConnect(from.Data, port, to.Data, input) || _graph.Edges.Any(e => e != null && e.SourceId == from.Data.Id && e.Port == port && e.TargetId == to.Data.Id && e.TargetPort == input))
                        { change.edgesToCreate.Remove(edge); continue; }
                        _owner.Mutate("Connect Nodes", () => Connect(from.Data, port, to.Data, input));
                    }
                }
                if (change.elementsToRemove != null)
                {
                    change.elementsToRemove.RemoveAll(element => element is NodeView node && !_graph.CanRemoveNode(node.Data));
                    var elements = change.elementsToRemove.ToArray();
                    if (elements.Length != 0)
                    {
                        _owner.Mutate("Delete Graph Elements", () =>
                        {
                            foreach (var edge in elements.OfType<Edge>())
                                _graph.RemoveEdge(((NodeView)edge.output.node).Data.Id, (string)edge.output.userData, ((NodeView)edge.input.node).Data.Id, (string)edge.input.userData);
                            foreach (var node in elements.OfType<NodeView>())
                            {
                                _graph.RemoveNode(node.Data.Id);
                                _nodeViews.Remove(node.Data.Id);
                            }
                        });
                        if (_owner._nodeInspectors != null)
                            _owner._nodeInspectors.Retain(_graph.Nodes.Where(node => node != null).Select(node => new KeyValuePair<string, Type>(node.Id, node.GetType())));
                    }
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
                private readonly GraphEditorBase _owner;

                public NodeData Data { get; private set; }
                public Dictionary<string, Port> Inputs { get; } = new Dictionary<string, Port>();
                public Dictionary<string, Port> Outputs { get; } = new Dictionary<string, Port>();
                public NodeView(NodeData data, GraphEditorBase owner, IEdgeConnectorListener edgeConnector)
                {
                    _owner = owner;
                    SetData(data);
                    SetPosition(new Rect(data.Position, new Vector2(200, 150)));
                    foreach (var slot in GetSlots(data, true))
                    {
                        var input = new GraphPort(Direction.Input, edgeConnector);
                        input.portName = slot.Name;
                        input.userData = slot.Id;
                        Inputs.Add(slot.Id, input);
                        inputContainer.Add(input);
                    }
                    foreach (var slot in GetSlots(data, false))
                    {
                        var output = new GraphPort(Direction.Output, edgeConnector);
                        output.portName = slot.Name;
                        output.userData = slot.Id;
                        Outputs.Add(slot.Id, output);
                        outputContainer.Add(output);
                    }
                    RefreshStyle();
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

                public void SetData(NodeData data)
                {
                    Data = data;
                    RefreshIndicator();
                    capabilities = _owner.Document.CanRemoveNode(data) ? capabilities | Capabilities.Deletable : capabilities & ~Capabilities.Deletable;
                    capabilities = _owner.CanCopyNode(data) ? capabilities | Capabilities.Copiable : capabilities & ~Capabilities.Copiable;
                }

                public void RefreshIndicator()
                {
                    bool active = !string.IsNullOrEmpty(_owner._indicatorText) && Data.Id == _owner._indicatorNodeId;
                    title = active ? $"{Data.Title}  [{_owner._indicatorText}]" : Data.Title;
                    var color = active ? _owner._indicatorColor : _owner.GetNodeColor(Data);
                    titleContainer.style.backgroundColor = color.HasValue
                        ? new StyleColor(color.Value) : new StyleColor(StyleKeyword.Null);
                }

                public void RefreshStyle()
                {
                    RefreshIndicator();
                    RefreshPorts(Inputs, true);
                    RefreshPorts(Outputs, false);
                }

                private void RefreshPorts(Dictionary<string, Port> ports, bool isInput)
                {
                    foreach (var pair in ports)
                    {
                        var port = (GraphPort)pair.Value;
                        var slot = SlotConnections.Find(Data, isInput, pair.Key);
                        var color = slot == null ? null : _owner.GetSlotColor(Data, slot, isInput);
                        if (color.HasValue) { port.ApplyColor(color.Value); port.HasCustomColor = true; }
                        else if (port.HasCustomColor) { port.ApplyColor(port.DefaultColor); port.HasCustomColor = false; }
                    }
                }

                public static List<Slot> GetSlots(NodeData data, bool input)
                {
                    var result = new List<Slot>();
                    var ids = new HashSet<string>();
                    try
                    {
                        foreach (var slot in (input ? data.InputSlots : data.OutputSlots) ?? Array.Empty<Slot>())
                            if (slot != null && !string.IsNullOrWhiteSpace(slot.Id) && ids.Add(slot.Id)) result.Add(slot);
                    }
                    catch (Exception) { /* GraphValidation reports the error without losing data. */ }
                    return result;
                }
            }
        }
    }
}
