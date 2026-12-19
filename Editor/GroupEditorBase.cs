using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEditorInternal;
using UnityEngine;

namespace Lumerith.GroupGraph.Editor
{
    // A business window supplies its own document and entry family. No graph dependency.
    public abstract class GroupEditorBase : EditorWindow
    {
        [SerializeField] private GroupDocument _document;
        [SerializeField] private float _listPaneWidth = 300f;
        private SerializedObject _serialized;
        private ReorderableList _list;
        private TypeSearchProvider _entrySearch;
        private Vector2 _listScroll;
        private Vector2 _inspectorScroll;
        private InspectorStore<EntryInspector> _entryInspectors;
        private bool _focusListOnNextGUI;
        private bool _focusEntryName;
        protected abstract Type EntryBaseType { get; }
        protected virtual Type DocumentType => typeof(GroupDocument);
        protected virtual bool CanCreateEntry(Type entryType) => true;
        protected virtual void OnEntryOpened(EntryData entry) { }
        protected virtual string GetEntrySummary(EntryData entry) => null;
        protected virtual void DrawEntryDecoration(Rect rect, EntryData entry) { }

        public GroupDocument Document => _document;
        public string SelectedEntryId => _list != null && _document != null && _list.index >= 0 && _list.index < _document.Entries.Count ? _document.Entries[_list.index]?.Id : null;
        public bool SelectEntry(string id)
        {
            if (_document == null || string.IsNullOrEmpty(id)) return false;
            int index = -1;
            for (int i = 0; i < _document.Entries.Count; i++)
                if (_document.Entries[i] != null && _document.Entries[i].Id == id) { index = i; break; }
            if (index < 0) return false;
            EnsureList();
            _list.index = index;
            _inspectorScroll = Vector2.zero;
            _listScroll.y = Mathf.Max(0, index * _list.elementHeight - 60);
            Repaint();
            return true;
        }
        private GroupDocumentEditPolicy EditPolicy => _document == null ? null : DocumentEditPolicies.FindGroup(_document.GetType());
        private Type EffectiveEntryBaseType => EditPolicy?.EntryBaseType ?? EntryBaseType;
        private bool CanCreateEntryForDocument(Type type) => EditPolicy?.CanCreateEntry(_document, type) ?? CanCreateEntry(type);
        public GroupEditSession BeginEdit() => EditPolicy?.BeginEdit(_document) ?? new GroupEditSession(_document, EntryBaseType, CanCreateEntry);
        public void OpenDocument(GroupDocument document)
        {
            if (document != null && !DocumentType.IsInstanceOfType(document)) throw new ArgumentException("Unexpected group document type.", nameof(document));
            if (_document != document) { _entrySearch?.CloseWindow(); _entryInspectors?.Clear(); }
            _document = document;
            _serialized = null;
            _list = null;
            titleContent = new GUIContent(document != null ? document.name : "Group");
            Repaint();
        }

        protected virtual void OnEnable() { Undo.undoRedoPerformed += OnUndoRedo; }
        protected virtual void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedo;
            _entryInspectors?.Clear();
            _entryInspectors = null;
            if (_entrySearch != null) { _entrySearch.CloseWindow(); DestroyImmediate(_entrySearch); }
            _entrySearch = null;
        }

        protected virtual void OnGUI()
        {
            if (_document == null) { EditorGUILayout.HelpBox("Open a group asset in the Project window.", MessageType.Info); return; }
            EnsureList();
            RetainEntryInspectors();
            _serialized.Update();
            if (_focusListOnNextGUI && Event.current.type == EventType.Layout)
            {
                GUI.FocusControl(null);
                GUIUtility.keyboardControl = 0;
                EditorGUIUtility.editingTextField = false;
                _focusListOnNextGUI = false;
            }
            bool missingTypes = ManagedReferenceSafety.HasMissing(_document);
            bool missing = missingTypes || _document.Entries.Any(entry => entry == null);
            if (missingTypes) EditorGUILayout.HelpBox(ManagedReferenceSafety.Describe(_document), MessageType.Error);
            else if (missing) EditorGUILayout.HelpBox("A managed entry is missing. Editing is disabled to preserve its data.", MessageType.Error);
            HandleClipboard(missing);
            HandleShortcut(missing);
            using (new EditorGUI.DisabledScope(missing))
            {
                EditorGUILayout.BeginHorizontal();
                _listPaneWidth = Mathf.Clamp(_listPaneWidth, 160f, Mathf.Max(160f, position.width - 180f));
                EditorGUILayout.BeginVertical(GUILayout.Width(_listPaneWidth));
                EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
                if (GUILayout.Button(new GUIContent("Add", "Add after the selected entry (Space)"), EditorStyles.toolbarButton))
                {
                    var id = _list.index >= 0 && _list.index < _document.Entries.Count ? _document.Entries[_list.index].Id : null;
                    ShowSearch(GUIUtility.GUIToScreenPoint(Event.current.mousePosition), id);
                }
                using (new EditorGUI.DisabledScope(_list.index < 0 || _list.index >= _document.Entries.Count))
                {
                    if (GUILayout.Button(new GUIContent("↑", "Move up"), EditorStyles.toolbarButton, GUILayout.Width(28))) MoveSelected(-1);
                    if (GUILayout.Button(new GUIContent("↓", "Move down"), EditorStyles.toolbarButton, GUILayout.Width(28))) MoveSelected(1);
                }
                EditorGUILayout.EndHorizontal();
                _listScroll = EditorGUILayout.BeginScrollView(_listScroll);
                _list.DoLayoutList();
                EditorGUILayout.EndScrollView();
                EditorGUILayout.EndVertical();

                DrawSplitter();
                EditorGUILayout.BeginVertical();
                EditorGUILayout.LabelField("Entry", EditorStyles.boldLabel);
                _inspectorScroll = EditorGUILayout.BeginScrollView(_inspectorScroll);
                if (_list.index >= 0 && _list.index < _document.Entries.Count)
                {
                    var entry = _serialized.FindProperty("_entries").GetArrayElementAtIndex(_list.index);
                    var name = entry.FindPropertyRelative("_name");
                    var current = _document.Entries[_list.index];
                    GUI.SetNextControlName("GroupGraph.EntryName");
                    EditorGUI.BeginChangeCheck();
                    var edited = EditorGUILayout.TextField("Name", string.IsNullOrWhiteSpace(name.stringValue) ? DefaultEntryName(current.GetType()) : name.stringValue);
                    if (EditorGUI.EndChangeCheck()) name.stringValue = edited;
                    if (_focusEntryName && Event.current.type == EventType.Repaint)
                    {
                        EditorGUI.FocusTextInControl("GroupGraph.EntryName");
                        _focusEntryName = false;
                    }
                    DrawEntry(entry);
                }
                else EditorGUILayout.HelpBox("Select an entry to edit its parameters.", MessageType.Info);
                EditorGUILayout.EndScrollView();
                EditorGUILayout.EndVertical();
                EditorGUILayout.EndHorizontal();
                _serialized.ApplyModifiedProperties();
            }
        }

        protected virtual void DrawEntry(SerializedProperty entry)
        {
            var data = entry.managedReferenceValue as EntryData;
            var inspector = data == null ? null : GetEntryInspector(data);
            if (inspector == null) EntryInspector.DrawDefaultFields(entry);
            else inspector.OnInspectorGUI(entry);
        }

        private void EnsureList()
        {
            if (_serialized != null && _serialized.targetObject == _document && _list != null) return;
            _serialized = new SerializedObject(_document);
            _list = new ReorderableList(_serialized, _serialized.FindProperty("_entries"), true, true, true, true);
            _list.drawHeaderCallback = rect => EditorGUI.LabelField(rect, "Entries");
            _list.drawElementCallback = (rect, index, active, focused) =>
            {
                if (index < 0 || index >= _document.Entries.Count) return;
                var entry = _document.Entries[index];
                if (entry == null) { EditorGUI.LabelField(rect, "Missing entry type"); return; }
                var nameProperty = _serialized.FindProperty("_entries").GetArrayElementAtIndex(index).FindPropertyRelative("_name");
                var displayName = string.IsNullOrWhiteSpace(nameProperty.stringValue) ? DefaultEntryName(entry.GetType()) : nameProperty.stringValue;
                var summary = GetEntrySummary(entry);
                var label = string.IsNullOrWhiteSpace(summary) ? displayName : displayName + "  ·  " + summary;
                var addRect = new Rect(rect.xMax - 22, rect.y, 22, EditorGUIUtility.singleLineHeight);
                var labelRect = new Rect(rect.x, rect.y, Mathf.Max(0, rect.width - 24), rect.height);
                EditorGUI.LabelField(labelRect, new GUIContent(label, label));
                DrawEntryDecoration(labelRect, entry);
                if (GUI.Button(addRect, new GUIContent("+", "Insert after"), EditorStyles.miniButton))
                {
                    _list.index = index;
                    ShowSearch(GUIUtility.GUIToScreenPoint(new Vector2(addRect.x, addRect.yMax)), entry.Id);
                }
                var evt = Event.current;
                if (evt.type == EventType.ContextClick && rect.Contains(evt.mousePosition))
                {
                    _list.index = index;
                    var id = entry.Id;
                    var screenPosition = GUIUtility.GUIToScreenPoint(evt.mousePosition);
                    ShowEntryContextMenu(id, screenPosition);
                    evt.Use();
                    Repaint();
                    return;
                }
                if (evt.type == EventType.MouseDown && evt.button == 0 && evt.clickCount == 2 && rect.Contains(evt.mousePosition))
                {
                    _list.index = index;
                    var inspector = GetEntryInspector(entry);
                    if (inspector == null || !inspector.OnDoubleClick(entry, _document, this)) OnEntryOpened(entry);
                    Repaint();
                    evt.Use();
                }
            };
            _list.onRemoveCallback = list =>
            {
                if (list.index < 0 || list.index >= _document.Entries.Count) return;
                Undo.RecordObject(_document, "Remove Entry");
                _document.RemoveEntryAt(list.index);
                RetainEntryInspectors();
                EditorUtility.SetDirty(_document);
                _serialized.Update();
                list.index = Mathf.Min(list.index, _document.Entries.Count - 1);
            };
            _list.onAddCallback = list => ShowSearch(GUIUtility.GUIToScreenPoint(Event.current.mousePosition), null);
            _list.onSelectCallback = list => { _focusListOnNextGUI = true; Repaint(); };
            _list.onReorderCallbackWithDetails = (list, oldIndex, newIndex) => Repaint();
        }

        private void DrawSplitter()
        {
            var rect = GUILayoutUtility.GetRect(6f, 0f, GUILayout.Width(6f), GUILayout.ExpandHeight(true));
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.ResizeHorizontal);
            var control = GUIUtility.GetControlID(0x4753504C, FocusType.Passive);
            var evt = Event.current;
            if (evt.type == EventType.Repaint) EditorGUI.DrawRect(rect, new Color(0f, 0f, 0f, 0.18f));
            if (evt.type == EventType.MouseDown && evt.button == 0 && rect.Contains(evt.mousePosition))
            {
                GUIUtility.hotControl = control;
                evt.Use();
            }
            else if (evt.type == EventType.MouseDrag && GUIUtility.hotControl == control)
            {
                _listPaneWidth = Mathf.Clamp(_listPaneWidth + evt.delta.x, 160f, Mathf.Max(160f, position.width - 180f));
                Repaint();
                evt.Use();
            }
            else if (evt.type == EventType.MouseUp && GUIUtility.hotControl == control)
            {
                GUIUtility.hotControl = 0;
                evt.Use();
            }
        }

        private void MoveSelected(int delta)
        {
            int from = _list.index;
            int to = from + delta;
            if (from < 0 || to < 0 || to >= _document.Entries.Count) return;
            Undo.RecordObject(_document, "Move Entry");
            _document.MoveEntry(from, to);
            EditorUtility.SetDirty(_document);
            _serialized.Update();
            _list.index = to;
            Repaint();
        }

        private void HandleShortcut(bool missing)
        {
            var evt = Event.current;
            if (missing || evt.type != EventType.KeyDown || evt.keyCode != KeyCode.Space || evt.modifiers != EventModifiers.None || EditorGUIUtility.editingTextField || GUIUtility.hotControl != 0) return;
            var selectedId = _list.index >= 0 && _list.index < _document.Entries.Count ? _document.Entries[_list.index].Id : null;
            var screenPosition = GUIUtility.GUIToScreenPoint(new Vector2(position.width * 0.5f, position.height * 0.5f));
            evt.Use();
            ShowSearch(screenPosition, selectedId);
        }

        private static string DefaultEntryName(Type type)
        {
            var metadata = (EntryMenuAttribute)Attribute.GetCustomAttribute(type, typeof(EntryMenuAttribute));
            return string.IsNullOrWhiteSpace(metadata?.Name) ? ObjectNames.NicifyVariableName(type.Name) : metadata.Name;
        }

        private int IndexOfEntry(string id)
        {
            for (int i = 0; i < _document.Entries.Count; i++) if (_document.Entries[i] != null && _document.Entries[i].Id == id) return i;
            return -1;
        }

        private void ShowEntryContextMenu(string id, Vector2 screenPosition)
        {
            var document = _document;
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Insert Before"), false, () => { if (_document == document && IndexOfEntry(id) >= 0) ShowSearch(screenPosition, id, false); });
            menu.AddItem(new GUIContent("Insert After"), false, () => { if (_document == document && IndexOfEntry(id) >= 0) ShowSearch(screenPosition, id); });
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Rename"), false, () => { if (_document == document && IndexOfEntry(id) >= 0) { _list.index = IndexOfEntry(id); _focusEntryName = true; Repaint(); } });
            menu.AddItem(new GUIContent("Copy"), false, () =>
            {
                if (_document != document || ManagedReferenceSafety.HasMissing(document)) return;
                var index = IndexOfEntry(id);
                if (index < 0) return;
                var token = DocumentClipboard.CopyEntry(document.Entries[index]);
                if (token != null) EditorGUIUtility.systemCopyBuffer = token;
            });
            if (DocumentClipboard.CanPasteEntryWithPolicy(EditorGUIUtility.systemCopyBuffer, EffectiveEntryBaseType, CanCreateEntryForDocument))
                menu.AddItem(new GUIContent("Paste After"), false, () =>
                {
                    if (_document != document || ManagedReferenceSafety.HasMissing(document)) return;
                    var index = IndexOfEntry(id);
                    if (index < 0) return;
                    if (DocumentClipboard.PasteEntryWithPolicy(EditorGUIUtility.systemCopyBuffer, document, EffectiveEntryBaseType, index + 1, CanCreateEntryForDocument) != null)
                    { _serialized.Update(); _list.index = index + 1; _focusListOnNextGUI = true; Repaint(); }
                });
            else menu.AddDisabledItem(new GUIContent("Paste After"));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Delete"), false, () =>
            {
                if (_document != document || ManagedReferenceSafety.HasMissing(document)) return;
                var index = IndexOfEntry(id);
                if (index < 0) return;
                Undo.RecordObject(document, "Remove Entry");
                document.RemoveEntryAt(index);
                EditorUtility.SetDirty(document);
                RetainEntryInspectors();
                _serialized.Update();
                _list.index = Mathf.Min(index, document.Entries.Count - 1);
                _focusListOnNextGUI = true;
                Repaint();
            });
            menu.ShowAsContext();
        }

        private void HandleClipboard(bool missing)
        {
            var evt = Event.current;
            if (missing || EditorGUIUtility.editingTextField || GUIUtility.hotControl != 0) return;
            bool keyboard = evt.type == EventType.KeyDown && (evt.control || evt.command) && !evt.alt && !evt.shift;
            bool validate = evt.type == EventType.ValidateCommand;
            bool execute = evt.type == EventType.ExecuteCommand;
            bool copy = (keyboard && evt.keyCode == KeyCode.C) || ((validate || execute) && evt.commandName == "Copy");
            bool paste = (keyboard && evt.keyCode == KeyCode.V) || ((validate || execute) && evt.commandName == "Paste");
            if (copy && _list.index >= 0 && _list.index < _document.Entries.Count)
            {
                if (!validate)
                {
                    var token = DocumentClipboard.CopyEntry(_document.Entries[_list.index]);
                    if (token != null) EditorGUIUtility.systemCopyBuffer = token;
                }
                evt.Use();
            }
            else if (paste && DocumentClipboard.CanPasteEntryWithPolicy(EditorGUIUtility.systemCopyBuffer, EffectiveEntryBaseType, CanCreateEntryForDocument))
            {
                if (!validate)
                {
                    int index = _list.index >= 0 && _list.index < _document.Entries.Count ? _list.index + 1 : _document.Entries.Count;
                    if (DocumentClipboard.PasteEntryWithPolicy(EditorGUIUtility.systemCopyBuffer, _document, EffectiveEntryBaseType, index, CanCreateEntryForDocument) != null)
                    {
                        _serialized.Update();
                        _list.index = index;
                        Repaint();
                    }
                }
                evt.Use();
            }
        }

        // A null anchor means append. A missing anchor is rejected rather than silently inserting elsewhere.
        private void ShowSearch(Vector2 screenPosition, string anchorId, bool after = true)
        {
            var document = _document;
            if (_entrySearch == null)
            {
                _entrySearch = CreateInstance<TypeSearchProvider>();
                _entrySearch.hideFlags = HideFlags.HideAndDontSave;
            }
            _entrySearch.ConfigureEntries(TypeDiscovery.ConcreteTypes(EffectiveEntryBaseType).Where(type => typeof(EntryData).IsAssignableFrom(type) && CanCreateEntryForDocument(type)), type =>
            {
                if (_document != document || document == null || !CanCreateEntryForDocument(type) || ManagedReferenceSafety.HasMissing(document) || document.Entries.Any(entry => entry == null)) return;
                int index = document.Entries.Count;
                if (anchorId != null)
                {
                    int anchor = -1;
                    for (int i = 0; i < document.Entries.Count; i++) if (document.Entries[i].Id == anchorId) { anchor = i; break; }
                    if (anchor < 0) { Debug.LogWarning("The selected entry no longer exists; insertion was cancelled."); return; }
                    index = anchor + (after ? 1 : 0);
                }
                var entry = (EntryData)Activator.CreateInstance(type);
                entry.Name = DefaultEntryName(type);
                Undo.RecordObject(document, "Add Entry");
                document.InsertEntry(index, entry);
                EditorUtility.SetDirty(document);
                EnsureList();
                _serialized.Update();
                _list.index = index;
                _focusListOnNextGUI = true;
                Repaint();
            });
            _entrySearch.OpenWindow(new SearchWindowContext(screenPosition));
        }

        private void OnUndoRedo()
        {
            RetainEntryInspectors();
            if (_serialized != null && _serialized.targetObject != null) _serialized.Update();
            if (_list != null && _document != null) _list.index = Mathf.Min(_list.index, _document.Entries.Count - 1);
            Repaint();
        }

        private EntryInspector GetEntryInspector(EntryData data)
        {
            if (_entryInspectors == null) _entryInspectors = new InspectorStore<EntryInspector>(EntryInspectorRegistry.Find, inspector => inspector.OnClose());
            return _entryInspectors.Get(data.Id, data.GetType());
        }

        private void RetainEntryInspectors()
        {
            if (_entryInspectors != null)
                _entryInspectors.Retain(_document == null ? Enumerable.Empty<System.Collections.Generic.KeyValuePair<string, Type>>() : _document.Entries.Where(entry => entry != null).Select(entry => new System.Collections.Generic.KeyValuePair<string, Type>(entry.Id, entry.GetType())));
        }
    }
}
