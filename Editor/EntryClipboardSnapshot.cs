using UnityEngine;

namespace Lumerith.GroupGraph.Editor
{
    internal sealed class EntryClipboardSnapshot : ScriptableObject
    {
        [SerializeReference] public EntryData Entry;
    }
}
