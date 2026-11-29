using System;
using Lumerith.GroupGraph;
using UnityEngine;

namespace Lumerith.GroupGraph.Samples
{
    [Serializable] public abstract class SampleNodeBase : NodeData { }
    [Serializable] public sealed class SampleNode : SampleNodeBase { [Header("Sample parameters")] public string Note; }
    [Serializable] public abstract class SampleEntryBase : EntryData { }
    [Serializable] public sealed class SampleEntry : SampleEntryBase { public string Note; }
}
