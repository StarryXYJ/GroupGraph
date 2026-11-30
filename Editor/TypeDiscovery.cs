using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;

namespace Lumerith.GroupGraph.Editor
{
    public static class TypeDiscovery
    {
        private static readonly Dictionary<Type, Type[]> Cache = new Dictionary<Type, Type[]>();

        public static IReadOnlyList<Type> ConcreteTypes(Type baseType)
        {
            if (baseType == null) throw new ArgumentNullException(nameof(baseType));
            if (!Cache.TryGetValue(baseType, out var types))
            {
                types = TypeCache.GetTypesDerivedFrom(baseType)
                    .Where(type => !type.IsAbstract && !type.IsGenericType && type.IsSerializable && type.GetConstructor(Type.EmptyTypes) != null)
                    .Where(type => !typeof(NodeData).IsAssignableFrom(type) || IsCreatableNode(type))
                    .OrderBy(type => type.FullName, StringComparer.Ordinal).ToArray();
                Cache.Add(baseType, types);
            }
            return types;
        }

        internal static bool IsCreatableNode(Type type) => type.GetCustomAttribute<NodeMenuAttribute>()?.Hidden != true;
    }
}
