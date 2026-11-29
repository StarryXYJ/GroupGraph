using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Lumerith.GroupGraph.Editor
{
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class EntryInspectorAttribute : Attribute
    {
        public Type EntryType { get; }
        public EntryInspectorAttribute(Type entryType) { EntryType = entryType; }
    }

    /// <summary>Customize one entry type's inspector and optional double-click action.</summary>
    public abstract class EntryInspector
    {
        public virtual void OnInspectorGUI(SerializedProperty entry) => DrawDefaultFields(entry);
        public virtual bool OnDoubleClick(EntryData entry, GroupDocument document, EditorWindow window) => false;
        /// <summary>Called when this window no longer owns the inspector instance.</summary>
        public virtual void OnClose() { }
        public static void DrawDefaultFields(SerializedProperty entry) => SerializedFields.DrawVisible(entry);
    }

    internal static class EntryInspectorRegistry
    {
        private static Dictionary<Type, Type> _inspectors;

        public static EntryInspector Find(Type entryType)
        {
            if (_inspectors == null) Build();
            return _inspectors.TryGetValue(entryType, out var inspector) ? (EntryInspector)Activator.CreateInstance(inspector) : null;
        }

        private static void Build()
        {
            _inspectors = new Dictionary<Type, Type>();
            var duplicates = new HashSet<Type>();
            foreach (var type in TypeCache.GetTypesWithAttribute<EntryInspectorAttribute>())
            {
                if (type.IsAbstract || type.ContainsGenericParameters || !typeof(EntryInspector).IsAssignableFrom(type) || type.GetConstructor(Type.EmptyTypes) == null) continue;
                var metadata = (EntryInspectorAttribute)Attribute.GetCustomAttribute(type, typeof(EntryInspectorAttribute));
                if (metadata.EntryType == null || !typeof(EntryData).IsAssignableFrom(metadata.EntryType)) continue;
                if (_inspectors.ContainsKey(metadata.EntryType) || duplicates.Contains(metadata.EntryType))
                {
                    _inspectors.Remove(metadata.EntryType);
                    if (duplicates.Add(metadata.EntryType)) Debug.LogError($"Multiple entry inspectors registered for {metadata.EntryType.FullName}.");
                    continue;
                }
                _inspectors.Add(metadata.EntryType, type);
            }
        }
    }
}
