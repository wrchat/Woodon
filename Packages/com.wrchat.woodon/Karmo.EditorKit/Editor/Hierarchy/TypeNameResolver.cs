using System;
using System.Collections.Generic;
using System.Linq;

namespace Karmo.EditorKit.Hierarchy
{
    // Turns a type name written in a spec into a Type, so the kit never references project types.
    // Accepts a full name ("UnityEngine.AudioSource") or a simple name ("AudioSource"). Null when nothing matches.
    internal static class TypeNameResolver
    {
        private static readonly Dictionary<string, Type> Cache = new Dictionary<string, Type>();

        public static Type Resolve(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (Cache.TryGetValue(name, out Type known) && known != null) return known;
            Type found = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = assembly.GetTypes(); } catch (System.Reflection.ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                foreach (var type in types)
                {
                    if (type.FullName != name && type.Name != name) continue;
                    // A full-name hit always wins over a simple-name hit.
                    if (type.FullName == name) { found = type; break; }
                    if (found == null) found = type;
                }
                if (found != null && found.FullName == name) break;
            }
            Cache[name] = found;
            return found;
        }
    }
}
