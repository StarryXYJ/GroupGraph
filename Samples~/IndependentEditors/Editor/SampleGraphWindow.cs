using System;
using Lumerith.GroupGraph.Editor;
using UnityEditor;

namespace Lumerith.GroupGraph.Samples.Editor
{
    [DocumentEditor(typeof(SampleGraphDocument))]
    public sealed class SampleGraphWindow : GraphEditorBase
    {
        protected override Type NodeBaseType => typeof(SampleNodeBase);
        protected override Type DocumentType => typeof(SampleGraphDocument);
    }
}
