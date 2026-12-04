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
            // Unity's public docking API takes window types. Prefer the same
            // document family, then the other family when it is the first tab.
            var openWindows = Resources.FindObjectsOfTypeAll<EditorWindow>()
                .Where(candidate => candidate is GraphEditorBase graph && graph.Document != null ||
                                    candidate is GroupEditorBase group && group.Document != null)
                .OrderBy(candidate => candidate == EditorWindow.focusedWindow ? 0 : 1)
                .ToArray();
            var dockTypes = openWindows
                .OrderBy(candidate => (document is GraphDocument) == (candidate is GraphEditorBase) ? 0 : 1)
                .Select(candidate => candidate.GetType()).Distinct().ToArray();
            EditorWindow window = null;
            try
            {
                if (dockTypes.Length == 0)
                {
                    window = (EditorWindow)ScriptableObject.CreateInstance(editorType);
                    window.Show();
                }
                else
                {
                    var createWindow = typeof(EditorWindow).GetMethods()
                        .Single(method => method.Name == nameof(EditorWindow.CreateWindow) &&
                            method.IsGenericMethodDefinition && method.GetParameters().Length == 1 &&
                            method.GetParameters()[0].ParameterType == typeof(Type[]));
                    window = (EditorWindow)createWindow.MakeGenericMethod(editorType).Invoke(null, new object[] { dockTypes });
                }
                if (window is GraphEditorBase graph) graph.OpenDocument((GraphDocument)document);
                else ((GroupEditorBase)window).OpenDocument((GroupDocument)document);
                window.Focus();
                return window;
            }
            catch
            {
                if (window != null) window.Close();
                throw;
            }
        }
    }
}
