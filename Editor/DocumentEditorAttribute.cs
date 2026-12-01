using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

namespace Lumerith.GroupGraph.Editor
{
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class DocumentEditorAttribute : Attribute
    {
        public Type DocumentType { get; }
        public DocumentEditorAttribute(Type documentType) { DocumentType = documentType; }
    }

    public static class DocumentEditorOpening
    {
        [OnOpenAsset]
#if UNITY_6000_3_OR_NEWER
        private static bool OnOpenAsset(EntityId instanceId, int line)
        {
            var document = EditorUtility.EntityIdToObject(instanceId);
#else
        private static bool OnOpenAsset(int instanceId, int line)
        {
            var document = EditorUtility.InstanceIDToObject(instanceId);
#endif
            if (!(document is GraphDocument) && !(document is GroupDocument)) return false;
            var windowTypes = TypeCache.GetTypesWithAttribute<DocumentEditorAttribute>()
                .Where(type => !type.IsAbstract && typeof(EditorWindow).IsAssignableFrom(type))
                .Where(type => ((DocumentEditorAttribute)Attribute.GetCustomAttribute(type, typeof(DocumentEditorAttribute))).DocumentType == document.GetType())
                .Where(type => document is GraphDocument ? typeof(GraphEditorBase).IsAssignableFrom(type) : typeof(GroupEditorBase).IsAssignableFrom(type))
                .ToArray();
            if (windowTypes.Length == 0) return false;
            if (windowTypes.Length != 1)
            {
                Debug.LogError($"Multiple document editors registered for {document.GetType().FullName}.");
                return true;
            }
            Open(document, windowTypes[0]);
            return true;
        }

        public static EditorWindow Open(UnityEngine.Object document, Type editorType)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (editorType == null) throw new ArgumentNullException(nameof(editorType));
            if (document is GraphDocument && !typeof(GraphEditorBase).IsAssignableFrom(editorType) ||
                document is GroupDocument && !typeof(GroupEditorBase).IsAssignableFrom(editorType) ||
                !(document is GraphDocument) && !(document is GroupDocument))
                throw new ArgumentException("Editor and document types do not match.");

            foreach (var existing in Resources.FindObjectsOfTypeAll(editorType).OfType<EditorWindow>())
            {
                if (existing is GraphEditorBase graph && graph.Document == document ||
                    existing is GroupEditorBase group && group.Document == document)
                { existing.Show(); existing.Focus(); return existing; }
            }
            var window = (EditorWindow)ScriptableObject.CreateInstance(editorType);
            try
            {
                if (window is GraphEditorBase graph) graph.OpenDocument((GraphDocument)document);
                else ((GroupEditorBase)window).OpenDocument((GroupDocument)document);
                window.Show();
                window.Focus();
                return window;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(window);
                throw;
            }
        }
    }
}
