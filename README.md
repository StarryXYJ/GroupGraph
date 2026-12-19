# Lumerith Group Graph

Unity 2022.3 editor foundation for independent node graphs and ordered entry lists. It contains authoring data and editor extension points only; execution and business semantics belong to consumers. This is an unreleased development snapshot; APIs and serialized format are experimental.

## License

MIT, copyright 2026 Lumerith. See [LICENSE](LICENSE). The license applies to this package, not to separate products or the containing development workspace.

Create a graph by deriving a ScriptableObject from `GraphDocument` and serializable node types from a business-specific `NodeData` base. Derive an `EditorWindow` from `GraphEditorBase`, override `NodeBaseType` and `DocumentType`, and annotate the window with `[DocumentEditor(typeof(YourDocument))]`. Double-clicking a matching asset opens its own tab, or focuses its existing tab. New tabs attempt to dock with another graph or group of the same kind first, then with the other kind; Unity controls the final docking placement. Override `InputSlots` and `OutputSlots` to define ports, and optionally use the editor's `CanConnect` for additional graph-wide rules.

Apply `[HideFromGroupGraphMenu]` to a concrete Node or Entry type to hide it from discovery and creation menus. The attribute is not inherited; each concrete type opts in separately. It does not delete or invalidate existing documents, change runtime behavior, or suppress other systems' scans of existing data. Group windows can also override `CanCreateEntry` to apply document-specific creation rules to the picker, clipboard and window-started sessions.

Override `GraphEditorBase.CanCreateNode` to filter node types in both pickers, clipboard paste, and sessions started through the window. Override `CanCopyNode` to control which existing nodes can be copied. For rules shared with standalone editing, implement a document edit policy as described below. The window hooks remain available for documents without a registered policy. Override `GraphDocument.CanRemoveNode` to protect specific nodes in the canvas, edit sessions, and document API. Each hook allows the operation by default.

For presentation, a graph window may override `GetNodeColor(NodeData)`, `GetSlotColor(NodeData, Slot, bool isInput)` and `GetEdgeColor(NodeData, Slot, NodeData, Slot)`. Each returns `Color?`; return `null` to use the normal GraphView appearance. Node color applies to its title; slot colors also supply the default colors of connected edges, while an edge color explicitly overrides both ends. A selected edge retains GraphView's selection color. These colors do not change connection rules or document data. If external or runtime state changes, call the protected `RefreshGraphStyles()` from the window to update existing views without rebuilding the graph or changing its selection. `SetNodeIndicator` remains available: its color takes precedence over the node color while the indicator is shown, and clearing it restores the node color. Group windows can override `DrawEntryDecoration` for entry-row decoration.

### Slot design

Nodes expose input and output `Slot` definitions at runtime. A definition has a stable ID, display name, exclusive capacity and an optional connection predicate; subclasses can override `Slot.CanConnect`. A node family can override `AllOutputSlotsExclusive` to require at most one connection per output port, including ports supplied by derived nodes. Use `node.IsSlotExclusive(slot, isInput)` to obtain the effective capacity. Fixed definitions can be static and shared, while dynamic definitions can be derived from node parameters. Both slot rules and the optional graph editor policy must accept a connection. The graph stores only node IDs and both slot IDs, never slot definitions or delegates. An exclusive slot replaces its existing connection when a new connection succeeds. Missing dynamic slots, existing over-capacity connections and self-connections are reported without removing saved edges. Old edges without an input ID resolve to the default `in` input; the old `OutputPorts` override remains supported. Slot IDs must stay stable across reorder and rename. Search offers each compatible node and slot pair separately.

```csharp
[Serializable]
public sealed class ExampleNode : NodeData
{
    public bool AcceptInput = true;
    private static readonly Slot[] Inputs = {
        new Slot("input", "Input", exclusive: true,
            canConnect: (owner, other, otherSlot) => ((ExampleNode)owner).AcceptInput)
    };
    private static readonly Slot[] Outputs = { new Slot("next", "Next") };
    public override IEnumerable<Slot> InputSlots => Inputs;
    public override IEnumerable<Slot> OutputSlots => Outputs;
}
```

For shared static definitions the predicate receives the owning node as an argument; it must not capture a particular node instance. Both endpoints' predicates run on connection. Predicates used for search must be safe to call with default-constructed nodes that are not yet in a document.

### Editor integration API

`GraphEditSession` and `GroupEditSession` are Editor-only, transport-independent APIs for integrations and batch editing. Implement `GraphDocumentEditPolicy` or `GroupDocumentEditPolicy` in an Editor assembly to share a document type's editing rules between its window and standalone sessions. For a concrete document type, one non-abstract policy with a parameterless constructor can be discovered through `DocumentEditPolicies.FindGraph` or `FindGroup`. Policies receive the current document (the draft in a session). The policy is authoritative when present. Otherwise `window.BeginEdit()` uses the existing window hooks, and standalone sessions can still receive explicit callbacks. `TypeDiscovery` returns eligible concrete types, and a session's `AvailableTypes` reflects its own creation policy. Session `Nodes`/`Entries`, graph `Edges`/`Issues`, `Fields` and `GetField` expose the draft, and `PreviewJson()` provides a Unity serialized preview. These are C# APIs, not an MCP server or a stable cross-project wire format.

For example, a business graph can enforce a unique Start node in its window and in draft sessions:

```csharp
public sealed class MyGraphEditPolicy : GraphDocumentEditPolicy
{
    public override Type DocumentType => typeof(MyGraph);
    public override Type NodeBaseType => typeof(MyNode);
    public override bool CanCreateNode(GraphDocument document, Type nodeType) =>
        nodeType != typeof(MyStartNode) || !document.Nodes.OfType<MyStartNode>().Any();
}
```

The policy is discovered automatically. The integration can start a standalone session from the registered policy without opening an editor window.

```csharp
using (var edit = DocumentEditPolicies.FindGraph(typeof(MyGraph)).BeginEdit(graph))
{
    var a = edit.AddNode(typeof(MyStartNode), new Vector2(20, 20));
    var b = edit.AddNode(typeof(MyActionNode), new Vector2(250, 20));
    edit.SetField(b, "Duration", 2f);
    edit.Connect(a, "next", b, "in");
    // Inspect edit.Nodes, edit.Edges, edit.Issues or edit.PreviewJson() here.
    edit.Commit("Create action graph");
}
```

Each session edits a temporary clone. Disposing without committing discards it. Commit checks that the original has not changed since the session began, checks identity, missing managed references and exclusive-port capacity, then applies the draft as one Undo operation; a stale session must be reopened. Connections use the same Slot and document edit policy (or legacy window policy) as the graph editor and replace exclusive connections. Changing a dynamic Slot may leave a saved edge unresolved; `Issues` reports it without deleting data. Existing over-capacity edges and self-connections must be repaired before committing. The low-level `GraphDocument.AddEdge` can still load or construct raw graph data; use `GraphValidation.Validate` to diagnose it. Group sessions can insert, rename, move and remove entries. Currently field access supports top-level visible bool, int, float, string, Vector2/3/4, Color, int-backed enum and compatible Unity object reference fields; other field types appear in metadata as unsupported. Object references on persistent assets must point to persistent objects. Consumers should inspect `EditableFieldInfo.IsWritable` and `ValueType` rather than guessing. Custom drawers and business-specific field validation are not automatically invoked; integrations must supply additional validation where required. `PreviewJson()` is a full draft snapshot, not a semantic change list.

`GroupDocument.AddEntry` and `InsertEntry` require a nonempty, unique Entry ID within the group. `MoveEntry(from, to)` uses zero-based indices and the final destination index within the existing list. Invalid indices throw before changing the list, and moving to the same index is a no-op.

Slot and document connection predicates can run multiple times and should be side-effect free. A registered policy receives the current draft and its nodes in an edit session. In the window, connected-node search can evaluate candidates before they have been added to the document. Legacy window hooks that read the window's `Document` retain their original behavior.

An optional [MCP for Unity integration](Integrations~/com.lumerith.groupgraph.mcp/README.md) exposes these editor sessions as a Coplay MCP custom tool. It is installed separately and does not add MCP dependencies to the core package.

Import the **Independent Editors** sample through Package Manager for two unrelated concrete document types and windows. Create their assets using `Assets > Create > Lumerith > Group Graph Sample`, then double-click either asset. Right-click the graph canvas and choose `Create Node`, or press Space. The graph and the list do not reference each other. Reopening an asset focuses its existing window; different assets have independent windows.

For an independent linear list, derive from `GroupDocument`, define a business-specific `EntryData` family, and derive a window from `GroupEditorBase` with `EntryBaseType` and `DocumentType`. Annotate that window with `[DocumentEditor(typeof(YourGroupDocument))]`. `DocumentEditorOpening.Open` is also available for explicit opening. Drawers can be customized by overriding `DrawNode` or `DrawEntry`.

The group editor shows a draggable entry list on the left and the selected entry's fields on the right; drag the divider to resize the panes. The list's `+` button appends; Space opens the same searchable picker and inserts after the selected entry (or appends if none is selected). Right-click an entry to insert before or after it, rename, copy, paste or delete. Each entry has an editable name shown above its fields. Existing entries without a saved name display a default without changing the asset. The graph editor's inspector divider is also resizable. Use `[EntryMenu("Display name", "Category/Subcategory")]` to optionally name and categorize entry types. The default entry inspector displays visible serialized fields directly with Unity's standard field attributes and drawers. For entry-specific controls, derive from `EntryInspector`, add `[EntryInspector(typeof(YourEntry))]`, and override `OnInspectorGUI`; its optional `OnDoubleClick` can open a custom editor window. A group window can instead override `OnEntryOpened` for a group-wide fallback.

Use Ctrl+C / Ctrl+V (Command on macOS) in the graph to duplicate selected nodes and their internal edges. In the group window, copy the selected entry and paste after the current selection. Compatible windows can share clipboard contents in the same Unity Editor session; copies get new IDs and support Undo. The system clipboard contains only a session token, so copies do not survive an assembly reload or work across Editor instances. Graph edges are remapped automatically. For custom fields, implement `ICopyReferenceRemapper` and use `CopyReferenceMap` to rewrite only declared node or entry IDs; references outside the copied selection have no mapping and remain the consumer's responsibility. A remapping exception cancels paste before modifying the destination document.

The default node inspector draws visible serialized fields directly with Unity `PropertyField`, supporting standard field attributes such as `[Header]` and property drawers. For one node type, derive from `NodeInspector` and add `[NodeInspector(typeof(YourNode))]`; override `OnInspectorGUI` to draw custom controls using the supplied `SerializedProperty`. Override `OnDoubleClick` to open a custom window or asset and return true when handled. Alternatively, a graph window can override `OnNodeOpened` for graph-wide double-click behavior; it is called when no node inspector handles the event. Inspector types are Editor-only, matched exactly and discovered by `TypeCache`.

Custom inspectors are instantiated per window and per node/entry identity. The instance remains available while that identity and type remain in the current document; `OnClose` runs when the item is removed or changes type, the document changes, the window closes, or the Editor reloads. Do not assume an inspector instance survives removal followed by Undo. Cleanup callbacks should release only resources owned by that inspector; exceptions are logged and do not prevent other inspectors from closing.

The Editor discovers concrete serializable types with public parameterless constructors via Unity `TypeCache`, filtered by the supplied family. Right-click and Space use the same searchable node picker. Dragging a port to empty canvas opens a picker filtered by connection rules; selecting a node and port creates and connects the node in one Undo operation. Filtering evaluates default-constructed node instances; connection rules should therefore handle nodes that have not yet been added to a document. Nodes appear at the root by default; an optional `[NodeMenu("Display name", "Category/Subcategory")]` attribute supplies a name and categories. Node outputs and connections are authoring data: no group node, entry runner, graph execution policy, profiler integration, or dialog behavior is built in. Editor classes are isolated from runtime data.

`GraphValidation.Validate` reports missing or duplicate node identities, invalid input or output ports and invalid edges without rewriting the document. The graph window displays these diagnostics; business-specific connection policies remain the consumer's responsibility.

### Type changes and missing data

`[SerializeReference]` stores C# assembly, namespace and type identities. Before changing them, back up affected assets and test migration on copies. Unity's `[MovedFrom]` attribute can describe a former name, namespace and assembly; the EditMode suite verifies one same-assembly class rename on Unity 2022.3. This does not establish support for every assembly move, field/schema change or older Unity version. Preserve existing serialized field names or provide an appropriate field migration as well.

The graph and group editors detect Unity-reported missing managed-reference types, including nested references. They show the missing type identities and disable edits or paste to avoid accidentally replacing unresolved data. Restore the missing types or use a separately tested migration, then reopen the asset. The editors do not automatically rewrite serialized files or repair missing types. External scripts can still mutate assets, so this guard is not a general backup or a guarantee against data loss.

Other limitations: GraphView is an experimental Unity Editor API. Viewport persistence, built-in creation of arbitrary document assets, stable custom type IDs and dynamic port migration are not yet implemented. Consumers create their own concrete assets via normal Unity authoring APIs.
