# GroupGraph MCP for Unity integration

Optional Editor-only integration for [MCP for Unity by Coplay](https://github.com/CoplayDev/unity-mcp). The GroupGraph core package remains independent of MCP. This integration has been developed against Unity 2022.3.62f3 and MCP for Unity 10.3.0 (source revision `81542a7e86292b5c4c21b1782c5af23b567f45ce`). Other provider versions require validation.

## Install

Install GroupGraph, MCP for Unity, and this integration as separate Unity packages. For local development, use Package Manager's **Add package from disk** for each `package.json`; this integration's package root is `Integrations~/com.lumerith.groupgraph.mcp` inside the GroupGraph repository. Install MCP for Unity and its server/client as described in its [installation guide](https://github.com/CoplayDev/unity-mcp), then reconnect the MCP client or rescan tools as needed. The integration declares the dependencies but Git/local packages must be installed explicitly in the consuming project's manifest; it does not install or configure an MCP client automatically.

The asset must be a GroupGraph graph or group with exactly one registered `[DocumentEditor]` window, or already be open in one matching editor window. When necessary the integration opens that window to obtain its actual node/entry family and graph connection policy. Multiple windows for the same asset are rejected rather than choosing one silently. Always specify the project-relative asset path and select the correct Unity instance in the MCP client.

## Tool and workflow

The provider discovers one custom tool named `groupgraph`. Depending on the MCP for Unity server settings, it may be exposed directly or through its `execute_custom_tool` entry point. Client tool lists can require a reconnect after installation or recompilation.

1. `begin` with `asset_path` returns `session_id` and opens an isolated draft.
2. `types` lists allowed `type_id` values; `inspect` returns node/slot/edge data or ordered group entries. `fields` with `item_id` lists field names, value types, supported writes, values, and enum names.
3. `add_node`, `insert_entry`, `set_field`, `rename`, `move`, `remove`, `connect` and `disconnect` edit the draft. Each request handles one operation. Create items before setting their fields; use IDs returned by the tool. `set_field` receives a JSON value encoded as a string in `value_json`: e.g. `2.5`, `true`, `"hello"`, `[1,2,3]`, or `null`. An object reference is a JSON string containing a persistent project asset path. Enums use a named value.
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

Optional integrations may register a graph-document-specific preview and commit extension. When present, `preview` includes its data under `extension`, and `commit` runs the extension's transaction instead of the generic graph commit. This is used by StoryStage to preview and create node Groups only at commit time. If an extension rejects a commit, the editing session remains available to inspect, revise or cancel.

Sessions expire after 15 minutes of inactivity, are limited to 16, and are discarded when Unity reloads scripts or quits. A failed operation does not commit any changes, but the draft retains earlier successful operations; cancel it or revise it. A stale commit fails and must be restarted. Preview records explicit operations and connections removed by graph edits, not a complete field-by-field diff of derived business effects.

The underlying editing API currently supports top-level visible bool, int, float, string, Vector2/3/4, Color, int-backed enum and compatible Unity object reference fields; arrays and nested custom types are reported as not writable. Scene object references cannot be saved to a persistent asset. Custom drawers and business field validation are not automatically called. Connection predicates should be side-effect free; a window policy that separately reads its live `Document` cannot see other staged changes. No network server or client is included in this package.
