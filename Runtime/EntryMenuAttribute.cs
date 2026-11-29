using System;

namespace Lumerith.GroupGraph
{
    /// <summary>Optional display name and slash-separated category for the entry picker.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class EntryMenuAttribute : Attribute
    {
        public string Name { get; }
        public string Category { get; }
        public EntryMenuAttribute(string name, string category = "") { Name = name; Category = category; }
    }
}
