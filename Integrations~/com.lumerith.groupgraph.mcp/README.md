# GroupGraph MCP for Unity integration

Optional Editor-only integration for [MCP for Unity by Coplay](https://github.com/CoplayDev/unity-mcp). The GroupGraph core package remains independent of MCP. This integration has been developed against Unity 2022.3.62f3 and MCP for Unity 10.3.0 (source revision `81542a7e86292b5c4c21b1782c5af23b567f45ce`). Other provider versions require validation.

## Install

Install GroupGraph, MCP for Unity, and this integration as separate Unity packages. For local development, use Package Manager's **Add package from disk** for each `package.json`; this integration's package root is `Integrations~/com.lumerith.groupgraph.mcp` inside the GroupGraph repository. Install MCP for Unity and its server/client as described in its [installation guide](https://github.com/CoplayDev/unity-mcp), then reconnect the MCP client or rescan tools as needed. The integration declares the dependencies but Git/local packages must be installed explicitly in the consuming project's manifest; it does not install or configure an MCP client automatically.

The asset must be a GroupGraph graph or group. A registered `GraphDocumentEditPolicy` or `GroupDocumentEditPolicy` supplies its family and editing rules directly, so MCP can create a draft without opening a window. For existing packages without a policy, MCP uses the matching open editor or exactly one registered `[DocumentEditor]` window. Multiple matching windows are rejected in that fallback. Always specify the project-relative asset path and select the correct Unity instance in the MCP client.

## Tool and workflow

The provider discovers one custom tool named `groupgraph`. Depending on the MCP for Unity server settings, it may be exposed directly or through its `execute_custom_tool` entry point. Client tool lists can require a reconnect after installation or recompilation.

For project-scoped tools, select the Unity instance with `set_active_instance`, inspect `mcpforunity://custom-tools`, and pass the tool name and arguments to `execute_custom_tool`:

```json
{"tool_name":"groupgraph","parameters":{"action":"begin","asset_path":"Assets/ExampleGroup.asset"}}
```

In an isolated Unity 6000.6.8f1 test with MCP for Unity 10.3.0 over HTTP, Unity discovered and enabled `groupgraph` and `storystage`, but the default server configuration exposed neither the direct tools nor `execute_custom_tool` to the external client. A direct call returned `Unknown tool`. Starting the server with `--project-scoped-tools` exposed the dispatcher and allowed graph editing. In the MCP for Unity window, the Tools section also has a **Project-Scoped Tools** setting; restart the server after changing its launch settings, then reconnect the client. The Unity Editor and client must connect to that same server. The direct-tool discovery failure's cause is not established, and other server configurations and versions may behave differently.

During these HTTP tests, a client disconnect produced an `anyio.ClosedResourceError` in the server's MCP Python SDK SSE writer after session termination. Completed operations remained successful; the underlying cause and behavior in other versions have not been verified.

1. `begin` with `asset_path` returns `session_id` and opens an isolated draft.
2. `types` lists allowed `type_id` values; `inspect` returns node/slot/edge data or ordered group entries. `fields` with `item_id` lists field names, value types, supported writes, values, and enum names.
3. `add_node`, `insert_entry`, `set_field`, `rename`, `move`, `remove`, `connect` and `disconnect` edit the draft. Use their returned IDs, or batch edits with `apply_operations`. For single-step `set_field`, pass the JSON-encoded string `value_json`, e.g. `2.5`, `true`, `"hello"`, `[1,2,3]`, or `null`. In a batch, use native JSON `value` or `value_json`. Object references accept an asset path string, null, or an exact identity object such as `{"guid":"<asset GUID>","local_file_id":"123456789"}`. The local file ID is a decimal string to preserve 64-bit precision. `fields` returns a value schema for writable fields, paths for main assets and exact identities (including the informational asset path) for subassets. Enums use a named value.
4. `preview` returns a change log and current draft including validation issues. Inspect the result before applying changes.
5. `commit` applies the draft as one Undo operation; `cancel` discards it. Commit checks for changes to the original asset since `begin`. It marks the asset dirty; save it in Unity when appropriate.

For example, using a client that directly exposes `groupgraph`:

```json
{"action":"begin","asset_path":"Assets/ExampleGroup.asset"}
{"action":"types","session_id":"<id from begin>"}
{"action":"insert_entry","session_id":"<id>","type_id":"<id from types>","index":0}
{"action":"fields","session_id":"<id>","item_id":"<id from insert_entry>"}
{"action":"set_field","session_id":"<id>","item_id":"<entry id>","field":"Seconds","value_json":"2.5"}
{"action":"preview","session_id":"<id>"}
{"action":"commit","session_id":"<id>"}
```

## Batch operations

```json
{
  "action": "apply_operations",
  "session_id": "<group session>",
  "operations": [
    {"action":"insert_entry","type_id":"<id from types>","index":0,"alias":"wait"},
    {"action":"set_field","item_id":"@wait","field":"Seconds","value":2.5},
    {"action":"rename","item_id":"@wait","name":"Pause"}
  ]
}
```

Operations are executed in order. An optional unique alias on `add_node` or `insert_entry` can be referenced as `@alias` in later `item_id`, `source_id`, or `target_id` arguments. Aliases exist within that batch only. The response returns `completed_count`, per-step `results` and an `aliases` map from names to actual IDs. A failure also returns the zero-based `failed_index` and error message, retains prior successful draft operations, and skips subsequent steps. All steps use the outer session. Preview, commit, cancel and other lifecycle or query actions are separate requests. Use `inspect` or `preview` after a failure before deciding how to continue.

## Extending the integration

Business Editor assemblies reference `Lumerith.GroupGraph.Mcp.Editor`. Mark a concrete extension with `[GroupGraphMcpAutoRegister]` to register it automatically on domain load; it must have a parameterless constructor. Registration failures are reported in the Unity Console without disabling other extensions. Three independent extension interfaces are available:

- `IGroupGraphMcpDocumentExtension`: one owner per exact Graph or Group document type. Implement `Validate`, `Preview` (additional response data under `extension`) and `Commit`. Validation and preview must not change persistent assets. The commit handler owns business transaction effects and calls `context.Commit()` or the appropriate session's commit API. The original document is checked before commit.
- `IGroupGraphMcpFieldAdapter`: match a visible field using `CanHandle`, return its JSON schema and metadata, implement `Read`, `Validate` and `Write` through the field context. `fields` reports `writable`, `value`, `value_schema` and `metadata`. Multiple matching adapters are rejected; an adapter can handle a specific field or custom type. Validate before changing the draft.
- `IGroupGraphMcpOperation`: declare a namespaced `Name`, `Description`, JSON object parameter schema, applicable document predicate and `Execute`. Return the operation result and declare `ItemIdArguments` for top-level arguments that accept batch aliases. Validate input before editing; operations must only stage edits and must not commit, dispose sessions or create persistent assets. The dispatcher records successful calls automatically.

Explicit registration remains available for existing integrations or extensions that need construction arguments. For example:

```csharp
[UnityEditor.InitializeOnLoad]
internal static class MyMcpRegistration
{
    static MyMcpRegistration()
    {
        GroupGraphTool.RegisterDocumentExtension(new MyDocumentExtension());
        GroupGraphTool.RegisterFieldAdapter(new MyFieldAdapter());
        GroupGraphTool.RegisterOperation(new MyBusinessOperation());
    }
}
```

`GroupGraphMcpSessionContext` exposes the current Graph or Group draft session, original document and asset path. Treat the original document as read-only during draft operations. Use `context.Field(itemId, fieldName)` for a visible field and its supported draft APIs. Extension instances are shared across sessions, so any transaction state must be scoped to the session. Re-registering the same implementation is idempotent; different document owners or operation implementations with the same name are rejected. The older `RegisterGraphExtension`, `UseGraphSession` and `UseGroupSession` APIs remain available.

Discover applicable commands with `{"action":"extensions","session_id":"<id>"}`. Invoke a discovered command with `{"action":"invoke","session_id":"<id>","operation":"my_package.operation","arguments":{"item_id":"<id>"}}`. The same `invoke` operation can appear in a batch (without a nested session ID); declared item-ID arguments accept aliases. See the StoryStage integration for a complete example of a document transaction, field adapter and business operation.

Sessions expire after 15 minutes of inactivity, are limited to 16, and are discarded when Unity reloads scripts or quits. A failed operation does not commit any changes, but the draft retains earlier successful operations; cancel it or revise it. A stale commit fails and must be restarted. Preview records explicit operations and connections removed by graph edits, not a complete field-by-field diff of derived business effects.

The underlying editing API supports visible bool, int, float, string, Vector2/3/4, Color, int-backed enum and compatible Unity object reference fields, including fields in nested serialized classes and structs. `fields` lists nested paths such as `Settings.Speed`; pass that path to `set_field`. A field adapter sees this same full path in `context.Field.Name`; a matching adapter takes precedence and hides its children from the MCP field list and path access. Arrays, lists and nested managed references are not traversed automatically and require an explicitly registered adapter with supported draft APIs. Scene object references cannot be saved to a persistent asset. Custom drawers are not automatically called; business validation is supplied through adapters and document extensions. Connection predicates should be side-effect free. Register a stateless document edit policy if a rule needs to inspect previously staged changes in the current draft. No network server or client is included in this package.
