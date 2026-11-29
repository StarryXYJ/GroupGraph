using System;
using UnityEditor;
using UnityEngine;

namespace Lumerith.GroupGraph.Editor
{
    // A business window supplies its own document and entry family. No graph dependency.
    public abstract class GroupEditorBase : EditorWindow
    {
        [SerializeField] private GroupDocument _document;
        private Vector2 _scroll;
        private int _selected = -1;
        protected abstract Type EntryBaseType { get; }
        protected virtual Type DocumentType => typeof(GroupDocument);

        public GroupDocument Document => _document;
        public void OpenDocument(GroupDocument document)
        {
            if (document != null && !DocumentType.IsInstanceOfType(document)) throw new ArgumentException("Unexpected group document type.", nameof(document));
            _document = document;
            _selected = -1;
            titleContent = new GUIContent(document != null ? document.name : "Group");
            Repaint();
        }

        protected virtual void OnGUI()
        {
            if (_document == null) { EditorGUILayout.HelpBox("Open a group asset in the Project window.", MessageType.Info); return; }
            bool missing = false;
            foreach (var entry in _document.Entries) if (entry == null) missing = true;
            if (missing) EditorGUILayout.HelpBox("A managed entry type is missing. Editing is disabled to preserve its data.", MessageType.Error);
            using (new EditorGUI.DisabledScope(missing))
            {
                if (GUILayout.Button("Add Entry")) ShowAddMenu();
                _scroll = EditorGUILayout.BeginScrollView(_scroll);
                for (int i = 0; i < _document.Entries.Count; i++)
                {
                    int index = i;
                    EditorGUILayout.BeginHorizontal();
                    if (GUILayout.Toggle(_selected == i, _document.Entries[i].GetType().Name, "Button")) _selected = i;
                    using (new EditorGUI.DisabledScope(i == 0)) if (GUILayout.Button("↑", GUILayout.Width(28))) { Mutate("Move Entry", () => _document.MoveEntry(index, index - 1)); _selected = index - 1; GUIUtility.ExitGUI(); }
                    using (new EditorGUI.DisabledScope(i == _document.Entries.Count - 1)) if (GUILayout.Button("↓", GUILayout.Width(28))) { Mutate("Move Entry", () => _document.MoveEntry(index, index + 1)); _selected = index + 1; GUIUtility.ExitGUI(); }
                    if (GUILayout.Button("−", GUILayout.Width(28))) { Mutate("Remove Entry", () => _document.RemoveEntryAt(index)); _selected = -1; GUIUtility.ExitGUI(); }
                    EditorGUILayout.EndHorizontal();
                }
                EditorGUILayout.EndScrollView();
                if (_selected >= 0 && _selected < _document.Entries.Count)
                {
                    var serialized = new SerializedObject(_document);
                    serialized.Update();
                    var property = serialized.FindProperty("_entries").GetArrayElementAtIndex(_selected);
                    EditorGUILayout.Space();
                    DrawEntry(property);
                    serialized.ApplyModifiedProperties();
                }
            }
        }

        protected virtual void DrawEntry(SerializedProperty entry) => EditorGUILayout.PropertyField(entry, true);

        private void ShowAddMenu()
        {
            var menu = new GenericMenu();
            foreach (var type in TypeDiscovery.ConcreteTypes(EntryBaseType))
            {
                var entryType = type;
                if (!typeof(EntryData).IsAssignableFrom(entryType)) continue;
                menu.AddItem(new GUIContent(entryType.FullName.Replace('.', '/')), false, () =>
                {
                    Mutate("Add Entry", () => _document.AddEntry((EntryData)Activator.CreateInstance(entryType)));
                    _selected = _document.Entries.Count - 1;
                });
            }
            menu.ShowAsContext();
        }

        private void Mutate(string label, Action action)
        {
            Undo.RecordObject(_document, label);
            action();
            EditorUtility.SetDirty(_document);
            Repaint();
        }
    }
}
