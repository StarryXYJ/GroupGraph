using UnityEditor;

namespace Lumerith.GroupGraph.Editor
{
    internal static class SerializedFields
    {
        public static void DrawVisible(SerializedProperty property)
        {
            var child = property.Copy();
            var end = child.GetEndProperty();
            if (!child.NextVisible(true)) return;
            do
            {
                if (SerializedProperty.EqualContents(child, end)) break;
                EditorGUILayout.PropertyField(child, true);
            } while (child.NextVisible(false));
        }
    }
}
