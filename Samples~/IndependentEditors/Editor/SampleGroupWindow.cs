using System;
using Lumerith.GroupGraph.Editor;
using UnityEditor;

namespace Lumerith.GroupGraph.Samples.Editor
{
    [DocumentEditor(typeof(SampleGroupDocument))]
    public sealed class SampleGroupWindow : GroupEditorBase
    {
        protected override Type EntryBaseType => typeof(SampleEntryBase);
        protected override Type DocumentType => typeof(SampleGroupDocument);
    }
}
