using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Lumerith.GroupGraph.Editor
{
    internal static class ManagedReferenceSafety
    {
        public static bool HasMissing(UnityEngine.Object document) => document != null && SerializationUtility.HasManagedReferencesWithMissingTypes(document);

        public static string Describe(UnityEngine.Object document)
        {
            var types = SerializationUtility.GetManagedReferencesWithMissingTypes(document)
                .Select(type => $"{type.namespaceName}.{type.className} ({type.assemblyName})")
                .Distinct();
            return "Missing managed reference types: " + string.Join(", ", types) + ". Editing is disabled to preserve serialized data. Restore the types or use a tested type migration.";
        }
    }
}
