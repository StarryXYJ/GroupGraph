using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace Lumerith.GroupGraph.Editor
{
    // Policies must be stateless. The supplied document is the current editing state.
    public abstract class GraphDocumentEditPolicy
    {
        public abstract Type DocumentType { get; }
        public abstract Type NodeBaseType { get; }
        public virtual bool CanCreateNode(GraphDocument document, Type nodeType) => true;
        public virtual bool CanConnect(GraphDocument document, NodeData source, string output, NodeData target) => source.Id != target.Id;
        public GraphEditSession BeginEdit(GraphDocument document)
        {
            if (document == null || document.GetType() != DocumentType)
                throw new ArgumentException("Document type does not match the edit policy.", nameof(document));
            return new GraphEditSession(document, this);
        }
    }

    public abstract class GroupDocumentEditPolicy
    {
        public abstract Type DocumentType { get; }
        public abstract Type EntryBaseType { get; }
        public virtual bool CanCreateEntry(GroupDocument document, Type entryType) => true;
        public GroupEditSession BeginEdit(GroupDocument document)
        {
            if (document == null || document.GetType() != DocumentType)
                throw new ArgumentException("Document type does not match the edit policy.", nameof(document));
            return new GroupEditSession(document, this);
        }
    }

    public static class DocumentEditPolicies
    {
        private static readonly Lazy<Dictionary<Type, GraphDocumentEditPolicy[]>> GraphPolicies =
            new Lazy<Dictionary<Type, GraphDocumentEditPolicy[]>>(() => Discover<GraphDocumentEditPolicy>(policy => policy.DocumentType));
        private static readonly Lazy<Dictionary<Type, GroupDocumentEditPolicy[]>> GroupPolicies =
            new Lazy<Dictionary<Type, GroupDocumentEditPolicy[]>>(() => Discover<GroupDocumentEditPolicy>(policy => policy.DocumentType));

        public static GraphDocumentEditPolicy FindGraph(Type documentType) => Find(GraphPolicies.Value, documentType);
        public static GroupDocumentEditPolicy FindGroup(Type documentType) => Find(GroupPolicies.Value, documentType);

        private static Dictionary<Type, T[]> Discover<T>(Func<T, Type> documentType) where T : class => TypeCache.GetTypesDerivedFrom<T>()
            .Where(type => !type.IsAbstract && !type.ContainsGenericParameters)
            .Select(type => (T)Activator.CreateInstance(type, true))
            .GroupBy(documentType).ToDictionary(group => group.Key, group => group.ToArray());

        private static T Find<T>(Dictionary<Type, T[]> policies, Type documentType) where T : class
        {
            if (!policies.TryGetValue(documentType, out var matches)) return null;
            if (matches.Length > 1) throw new InvalidOperationException("Multiple document edit policies match " + documentType.FullName);
            return matches[0];
        }
    }
}
