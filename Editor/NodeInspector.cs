using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Lumerith.GroupGraph.Editor
{
    /// <summary>Registers a node-specific inspector. Node type matching is exact.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class NodeInspectorAttribute : Attribute
    {
        public Type NodeType { get; }
        public NodeInspectorAttribute(Type nodeType) { NodeType = nodeType; }
    }

    /// <summary>Override for custom node parameters or a node-specific double-click action.</summary>
    public abstract class NodeInspector
    {
        public virtual void OnInspectorGUI(SerializedProperty node) => DrawDefaultFields(node);

        // Return true if this inspector handled the double-click.
        public virtual bool OnDoubleClick(NodeData node, GraphDocument document, EditorWindow window) => false;

        public static void DrawDefaultFields(SerializedProperty node)
        {
            var child = node.Copy();
            var end = child.GetEndProperty();
            if (!child.NextVisible(true)) return;
            do
            {
                if (SerializedProperty.EqualContents(child, end)) break;
                EditorGUILayout.PropertyField(child, true);
            } while (child.NextVisible(false));
        }
    }

    internal static class NodeInspectorRegistry
    {
        private static Dictionary<Type, NodeInspector> _inspectors;

        public static NodeInspector Find(Type nodeType)
        {
            if (_inspectors == null) Build();
            return _inspectors.TryGetValue(nodeType, out var inspector) ? inspector : null;
        }

        private static void Build()
        {
            _inspectors = new Dictionary<Type, NodeInspector>();
            var duplicates = new HashSet<Type>();
            foreach (var type in TypeCache.GetTypesWithAttribute<NodeInspectorAttribute>())
            {
                if (type.IsAbstract || type.ContainsGenericParameters || !typeof(NodeInspector).IsAssignableFrom(type) || type.GetConstructor(Type.EmptyTypes) == null) continue;
                var metadata = (NodeInspectorAttribute)Attribute.GetCustomAttribute(type, typeof(NodeInspectorAttribute));
                if (metadata.NodeType == null || !typeof(NodeData).IsAssignableFrom(metadata.NodeType)) continue;
                if (_inspectors.ContainsKey(metadata.NodeType) || duplicates.Contains(metadata.NodeType))
                {
                    _inspectors.Remove(metadata.NodeType);
                    if (duplicates.Add(metadata.NodeType)) Debug.LogError($"Multiple node inspectors registered for {metadata.NodeType.FullName}.");
                    continue;
                }
                _inspectors.Add(metadata.NodeType, (NodeInspector)Activator.CreateInstance(type));
            }
        }
    }
}
