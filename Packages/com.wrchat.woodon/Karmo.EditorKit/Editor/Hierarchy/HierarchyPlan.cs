using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Karmo.EditorKit.Hierarchy
{
    public sealed class PlannedMove
    {
        public string objectName;
        public string fromPath;
        public string folderKey;
        public string folderPath;
        public int ruleIndex;
        public string ruleText;
        // The object to move. Plans are applied right after they are built, so this stays valid.
        internal UnityEngine.Transform source;
    }

    // What an Apply would do, as plain data. Building a plan never writes to the hierarchy.
    public sealed class HierarchyPlan
    {
        public string label;
        public string containerPath;
        public int childCountBefore;
        public readonly List<string> foldersToCreate = new List<string>();
        public readonly List<string> keptFolders = new List<string>();
        public readonly List<string> missingKeptFolders = new List<string>();
        public readonly List<PlannedMove> moves = new List<PlannedMove>();
        public readonly List<string> unmatched = new List<string>();
        public readonly List<string> blocked = new List<string>();
        public readonly List<string> reorderedFolders = new List<string>();
        public readonly List<string> errors = new List<string>();
        // One line per rule of the spec, so move lines only need to name the rule number.
        public readonly List<string> ruleLines = new List<string>();
        // Names of every folder object the layout owns, used to ignore them when comparing references.
        public readonly List<string> folderNames = new List<string>();

        public bool HasChanges => foldersToCreate.Count > 0 || moves.Count > 0 || reorderedFolders.Count > 0;
        public bool CanApply => errors.Count == 0 && blocked.Count == 0;

        public IEnumerable<IGrouping<string, PlannedMove>> MovesByFolder() => moves.GroupBy(m => m.folderPath);

        public string Render()
        {
            var text = new StringBuilder();
            text.AppendLine("== " + label + (string.IsNullOrEmpty(containerPath) ? "" : "  [container: " + containerPath + "]"));
            text.AppendLine("children before: " + childCountBefore + " | moves: " + moves.Count + " | folders to create: " + foldersToCreate.Count + " | folders to reorder: " + reorderedFolders.Count + " | unmatched: " + unmatched.Count + " | blocked: " + blocked.Count);
            text.AppendLine(HasChanges ? "result: changes planned (nothing was written)" : "result: no change (layout already matches)");
            if (errors.Count > 0) { text.AppendLine("errors:"); foreach (var e in errors) text.AppendLine("  ! " + e); }
            if (foldersToCreate.Count > 0) { text.AppendLine("folders to create:"); foreach (var f in foldersToCreate) text.AppendLine("  + " + f); }
            if (keptFolders.Count > 0) { text.AppendLine("kept folders (content untouched):"); foreach (var f in keptFolders) text.AppendLine("  = " + f); }
            if (missingKeptFolders.Count > 0) { text.AppendLine("kept folders absent here (skipped):"); foreach (var f in missingKeptFolders) text.AppendLine("  ~ " + f); }
            if (reorderedFolders.Count > 0) { text.AppendLine("sibling order changes in:"); foreach (var f in reorderedFolders) text.AppendLine("  ^ " + (f.Length == 0 ? "(container)" : f)); }
            if (ruleLines.Count > 0) { text.AppendLine("rules (first match wins):"); foreach (var line in ruleLines) text.AppendLine("  " + line); }
            text.AppendLine("moves per folder (object#rule):");
            foreach (var group in MovesByFolder().OrderBy(g => g.Key, System.StringComparer.Ordinal))
            {
                text.AppendLine("  " + group.Key + " : " + group.Count());
                text.AppendLine("      " + string.Join(", ", group.OrderBy(m => m.ruleIndex).ThenBy(m => m.objectName, NaturalOrder.Instance).Select(m => m.objectName + "#" + m.ruleIndex)));
            }
            text.AppendLine("matching no rule (stay where they are): " + unmatched.Count);
            foreach (var name in unmatched) text.AppendLine("  ? " + name);
            if (blocked.Count > 0) { text.AppendLine("blocked (cannot be moved here):"); foreach (var b in blocked) text.AppendLine("  x " + b); }
            return text.ToString();
        }
    }
}
