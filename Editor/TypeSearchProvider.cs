using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;

namespace Lumerith.GroupGraph.Editor
{
    internal sealed class TypeSearchProvider : ScriptableObject, ISearchWindowProvider
    {
        private static TypeSearchProvider _activeProvider;
        private static SearchWindow _activeWindow;

        [InitializeOnLoadMethod]
        private static void RegisterWindowCleanup()
        {
            AssemblyReloadEvents.beforeAssemblyReload += CloseActiveWindow;
            EditorApplication.quitting += CloseActiveWindow;
        }

        public void OpenWindow(SearchWindowContext context)
        {
            if (!SearchWindow.Open(context, this)) return;
            _activeProvider = this;
            _activeWindow = Resources.FindObjectsOfTypeAll<SearchWindow>().SingleOrDefault();
        }

        public void CloseWindow()
        {
            if (ReferenceEquals(_activeProvider, this)) CloseActiveWindow();
        }

        private static void CloseActiveWindow()
        {
            var window = _activeWindow;
            _activeProvider = null;
            _activeWindow = null;
            if (window != null) window.Close();
        }

        private Type[] _types = Array.Empty<Type>();
        private Action<Type> _select;
        private bool _entries;
        private (Type Type, string SlotName, object Value)[] _connected;
        private Action<object> _selectConnected;

        public void Configure(IEnumerable<Type> types, Action<Type> select)
        {
            _types = types.ToArray();
            _select = select;
            _entries = false;
            _connected = null;
        }

        public void ConfigureEntries(IEnumerable<Type> types, Action<Type> select)
        {
            _types = types.ToArray();
            _select = select;
            _entries = true;
            _connected = null;
        }

        public void ConfigureConnected(IEnumerable<(Type Type, string SlotName, object Value)> items, Action<object> select)
        { _connected = items.ToArray(); _selectConnected = select; _entries = false; }

        public List<SearchTreeEntry> CreateSearchTree(SearchWindowContext context)
        {
            var result = new List<SearchTreeEntry> { new SearchTreeGroupEntry(new GUIContent(_entries ? "Add Entry" : "Create Node"), 0) };
            var root = new Category();
            var items = _connected ?? _types.Select(type => (type, (string)null, (object)type)).ToArray();
            foreach (var item in items)
            {
                var type = item.Item1;
                var metadata = (NodeMenuAttribute)Attribute.GetCustomAttribute(type, typeof(NodeMenuAttribute));
                var entryMetadata = (EntryMenuAttribute)Attribute.GetCustomAttribute(type, typeof(EntryMenuAttribute));
                var itemCategory = _entries ? entryMetadata?.Category : metadata?.Category;
                var itemName = _entries ? entryMetadata?.Name : metadata?.Name;
                var category = root;
                foreach (var part in (itemCategory ?? "").Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var name = part.Trim();
                    if (name.Length == 0) continue;
                    if (!category.Children.TryGetValue(name, out var child)) category.Children.Add(name, child = new Category());
                    category = child;
                }
                var displayName = string.IsNullOrWhiteSpace(itemName) ? ObjectNames.NicifyVariableName(type.Name) : itemName;
                if (item.Item2 != null) displayName += " · " + item.Item2;
                category.Items.Add((type, displayName, item.Item3));
            }
            AppendEntries(result, root, 1);
            return result;
        }

        public bool OnSelectEntry(SearchTreeEntry entry, SearchWindowContext context)
        {
            if (_connected != null) { if (entry.userData == null) return false; _selectConnected?.Invoke(entry.userData); return true; }
            if (!(entry.userData is Type type)) return false;
            _select?.Invoke(type);
            return true;
        }

        private static void AppendEntries(List<SearchTreeEntry> result, Category category, int level)
        {
            foreach (var item in category.Items.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Type.FullName, StringComparer.Ordinal))
                result.Add(new SearchTreeEntry(new GUIContent(item.Name, item.Type.FullName)) { level = level, userData = item.Value });
            foreach (var child in category.Children.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(new SearchTreeGroupEntry(new GUIContent(child.Key), level));
                AppendEntries(result, child.Value, level + 1);
            }
        }

        private sealed class Category
        {
            public readonly Dictionary<string, Category> Children = new Dictionary<string, Category>(StringComparer.Ordinal);
            public readonly List<(Type Type, string Name, object Value)> Items = new List<(Type, string, object)>();
        }
    }
}
