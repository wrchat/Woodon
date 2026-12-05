using System;
using System.Diagnostics;

namespace Karmo.EditorKit
{
    // Puts a serialized field into a named, collapsible inspector group. Only a grouped inspector derived from
    // Karmo.EditorKit.Inspector.GroupedInspector reads it; any other inspector ignores it, and builds drop it
    // (Conditional), so tagging a field never changes runtime behaviour or serialization.
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false)]
    public sealed class InspectorGroupAttribute : Attribute
    {
        public readonly string Name;
        public readonly bool OpenByDefault;

        public InspectorGroupAttribute(string name, bool openByDefault = true)
        {
            Name = name;
            OpenByDefault = openByDefault;
        }
    }
}
