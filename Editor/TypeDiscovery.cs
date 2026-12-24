using System;
using System.Collections.Generic;
using System.Linq;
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
                types = new[] { baseType }.Concat(TypeCache.GetTypesDerivedFrom(baseType))
                    .Where(type => !type.IsAbstract && !type.IsGenericType && type.IsSerializable && type.GetConstructor(Type.EmptyTypes) != null &&
                        !Attribute.IsDefined(type, typeof(HideFromGroupGraphMenuAttribute), false))
                    .Distinct().OrderBy(type => type.FullName, StringComparer.Ordinal).ToArray();
                Cache.Add(baseType, types);
            }
            return types;
        }
    }
}
