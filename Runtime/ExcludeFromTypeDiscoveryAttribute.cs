using System;

namespace Lumerith.GroupGraph
{
    /// <summary>Hides this concrete type from GroupGraph's discovered node and entry creation lists.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class ExcludeFromTypeDiscoveryAttribute : Attribute { }
}
