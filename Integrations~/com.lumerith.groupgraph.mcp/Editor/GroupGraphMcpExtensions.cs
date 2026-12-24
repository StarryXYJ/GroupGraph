using System;
using System.Linq;
using Lumerith.GroupGraph.Editor;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Lumerith.GroupGraph.Mcp.Editor
{
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class GroupGraphMcpAutoRegisterAttribute : Attribute { }

    /// <summary>Access to one staged document. Extensions must edit through its session.</summary>
    public sealed class GroupGraphMcpSessionContext
    {
        public string AssetPath { get; }
        public ScriptableObject Document { get; }
        public GraphEditSession Graph { get; }
        public GroupEditSession Group { get; }

        internal GroupGraphMcpSessionContext(string path, ScriptableObject document, GraphEditSession graph, GroupEditSession group)
        {
            AssetPath = path;
            Document = document;
            Graph = graph;
            Group = group;
        }

        public void ValidateCommit()
        {
            if (Graph != null) Graph.ValidateCommit();
            else Group.ValidateCommit();
        }

        public void Commit(string undoName = "MCP edit GroupGraph document")
        {
            if (Graph != null) Graph.Commit(undoName);
            else Group.Commit(undoName);
        }

        public GroupGraphMcpFieldContext Field(string itemId, string fieldName)
        {
            var fields = Graph != null ? Graph.Fields(itemId) : Group.Fields(itemId);
            var field = fields.SingleOrDefault(candidate => candidate.Name == fieldName)
                ?? throw new ArgumentException("Field is absent: " + fieldName);
            return new GroupGraphMcpFieldContext(this, itemId, field);
        }
    }

    public sealed class GroupGraphMcpFieldContext
    {
        public GroupGraphMcpSessionContext Session { get; }
        public string ItemId { get; }
        public EditableFieldInfo Field { get; }

        internal GroupGraphMcpFieldContext(GroupGraphMcpSessionContext session, string itemId, EditableFieldInfo field)
        {
            Session = session;
            ItemId = itemId;
            Field = field;
        }
        public object GetValue() => Session.Graph != null
            ? Session.Graph.GetField(ItemId, Field.Name) : Session.Group.GetField(ItemId, Field.Name);

        public void SetValue(object value)
        {
            if (Session.Graph != null) Session.Graph.SetField(ItemId, Field.Name, value);
            else Session.Group.SetField(ItemId, Field.Name, value);
        }
        public string GetNestedString(string child) => Session.Graph != null
            ? Session.Graph.GetNestedStringField(ItemId, Field.Name, child)
            : Session.Group.GetNestedStringField(ItemId, Field.Name, child);

        public void SetNestedString(string child, string value)
        {
            if (Session.Graph != null) Session.Graph.SetNestedStringField(ItemId, Field.Name, child, value);
            else Session.Group.SetNestedStringField(ItemId, Field.Name, child, value);
        }
    }

    /// <summary>One transaction owner per exact Graph or Group document type.</summary>
    public interface IGroupGraphMcpDocumentExtension
    {
        Type DocumentType { get; }
        void Validate(GroupGraphMcpSessionContext context);
        object Preview(GroupGraphMcpSessionContext context);
        void Commit(GroupGraphMcpSessionContext context);
    }

    /// <summary>Explicit JSON representation for a supported visible field. Write edits the draft only.</summary>
    public interface IGroupGraphMcpFieldAdapter
    {
        bool CanHandle(GroupGraphMcpFieldContext context);
        JObject ValueSchema(GroupGraphMcpFieldContext context);
        object Describe(GroupGraphMcpFieldContext context);
        JToken Read(GroupGraphMcpFieldContext context);
        void Validate(GroupGraphMcpFieldContext context, JToken value);
        void Write(GroupGraphMcpFieldContext context, JToken value);
    }

    /// <summary>A namespaced operation on a draft. Validate arguments before making changes.</summary>
    public interface IGroupGraphMcpOperation
    {
        string Name { get; }
        string Description { get; }
        JObject Parameters { get; }
        // Only these top-level argument names participate in batch item-alias resolution.
        string[] ItemIdArguments { get; }
        bool CanHandle(GroupGraphMcpSessionContext context);
        object Execute(GroupGraphMcpSessionContext context, JObject arguments);
    }
}
