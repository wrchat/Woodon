using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Karmo.EditorKit.Inspector
{
    // How one serialized field is shown: which group, whether it is locked. No drawing here, so it can be tested alone.
    public sealed class InspectorFieldInfo
    {
        public string propertyName;
        public string group;
        public bool openByDefault = true;
        public bool readOnly;
        public bool readOnlyInPlayModeOnly;
    }

    public sealed class InspectorGroupBlock
    {
        public string name;
        public bool openByDefault;
        public readonly List<InspectorFieldInfo> fields = new List<InspectorFieldInfo>();
    }

    public static class InspectorGroupModel
    {
        // Reads the attributes of one field, looking through base classes. A field without attributes has no group.
        public static InspectorFieldInfo Describe(Type type, string propertyName)
        {
            var info = new InspectorFieldInfo { propertyName = propertyName };
            FieldInfo field = null;
            for (Type t = type; t != null && field == null; t = t.BaseType)
                field = t.GetField(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (field == null) return info;
            var group = field.GetCustomAttribute<InspectorGroupAttribute>();
            if (group != null) { info.group = group.Name; info.openByDefault = group.OpenByDefault; }
            var readOnly = field.GetCustomAttribute<InspectorReadOnlyAttribute>();
            if (readOnly != null) { info.readOnly = true; info.readOnlyInPlayModeOnly = readOnly.PlayModeOnly; }
            return info;
        }

        // Ungrouped fields keep their order and come first; groups follow in the order they first appear.
        public static List<InspectorFieldInfo> Ungrouped(IEnumerable<InspectorFieldInfo> fields) => fields.Where(f => string.IsNullOrEmpty(f.group)).ToList();

        public static List<InspectorGroupBlock> Groups(IEnumerable<InspectorFieldInfo> fields)
        {
            var blocks = new List<InspectorGroupBlock>();
            foreach (var field in fields.Where(f => !string.IsNullOrEmpty(f.group)))
            {
                var block = blocks.FirstOrDefault(b => b.name == field.group);
                if (block == null) blocks.Add(block = new InspectorGroupBlock { name = field.group, openByDefault = field.openByDefault });
                block.fields.Add(field);
            }
            return blocks;
        }
    }
}
