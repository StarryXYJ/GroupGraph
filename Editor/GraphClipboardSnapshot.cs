using System.Collections.Generic;
using UnityEngine;

namespace Lumerith.GroupGraph.Editor
{
    internal sealed class GraphClipboardSnapshot : ScriptableObject
    {
        [SerializeReference] public List<NodeData> Nodes = new List<NodeData>();
        [SerializeField] public List<GraphEdge> Edges = new List<GraphEdge>();
    }
}
