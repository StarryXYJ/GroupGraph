# Lumerith Group Graph

Unity 2022.3 editor foundation for independent node graphs and ordered entry lists. It contains authoring data and editor extension points only; execution and business semantics belong to consumers. This is an unreleased development snapshot; APIs and serialized format are experimental.

## License

MIT, copyright 2026 Lumerith. See [LICENSE](LICENSE). The license applies to this package, not to separate products or the containing development workspace.

Create a graph by deriving a ScriptableObject from `GraphDocument` and serializable node types from a business-specific `NodeData` base. Derive an `EditorWindow` from `GraphEditorBase`, override `NodeBaseType` and `DocumentType`, and annotate the window with `[DocumentEditor(typeof(YourDocument))]`. Double-clicking a matching asset opens its own window. Provide extra output port keys by overriding `NodeData.OutputPorts`; customize connection policy with `CanConnect`.

Import the **Independent Editors** sample through Package Manager for two unrelated concrete document types and windows. Create their assets using `Assets > Create > Lumerith > Group Graph Sample`, then double-click either asset. Right-click the graph canvas and choose `Create Node`, or press Space. The graph and the list do not reference each other. Reopening an asset focuses its existing window; different assets have independent windows.

For an independent linear list, derive from `GroupDocument`, define a business-specific `EntryData` family, and derive a window from `GroupEditorBase` with `EntryBaseType` and `DocumentType`. Annotate that window with `[DocumentEditor(typeof(YourGroupDocument))]`. `DocumentEditorOpening.Open` is also available for explicit opening. Drawers can be customized by overriding `DrawNode` or `DrawEntry`.

The default node inspector draws visible serialized fields directly with Unity `PropertyField`, supporting standard field attributes such as `[Header]` and property drawers. For one node type, derive from `NodeInspector` and add `[NodeInspector(typeof(YourNode))]`; override `OnInspectorGUI` to draw custom controls using the supplied `SerializedProperty`. Override `OnDoubleClick` to open a custom window or asset and return true when handled. Alternatively, a graph window can override `OnNodeOpened` for graph-wide double-click behavior; it is called when no node inspector handles the event. Inspector types are Editor-only, matched exactly and discovered by `TypeCache`.

The Editor discovers concrete serializable types with public parameterless constructors via Unity `TypeCache`, filtered by the supplied family. Right-click and Space use the same searchable node picker. Nodes appear at the root by default; an optional `[NodeMenu("Display name", "Category/Subcategory")]` attribute supplies a name and categories. Node outputs and connections are editor data: no group node, entry runner, graph execution policy, profiler integration, or dialog behavior is built in. Editor classes are isolated from runtime data.

Limitations: `[SerializeReference]` uses C# assembly/type identities, so renaming or removing types needs an explicit migration plan. Editing is disabled when managed types are missing; preservation and recovery across all Unity versions have not been validated. GraphView is an experimental Unity Editor API. Viewport persistence, copying nodes, built-in creation of arbitrary document assets, stable custom type IDs, dynamic port migration and per-entry custom editor registration are not yet implemented. Consumers create their own concrete assets via normal Unity authoring APIs.
