using System;

namespace Lumerith.GroupGraph
{
    /// <summary>Optionally supplies a node's searchable display name and slash-separated category.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class NodeMenuAttribute : Attribute
    {
        public string Name { get; }
        public string Category { get; }
        public bool Hidden { get; set; }
        public NodeMenuAttribute(string name, string category = "")
        {
            Name = name;
            Category = category;
        }
    }
}
