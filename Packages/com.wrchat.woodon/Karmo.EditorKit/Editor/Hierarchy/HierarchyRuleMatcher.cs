using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Karmo.EditorKit.Hierarchy
{
    // Decides which rule, if any, an object falls under. Pure lookup, no writes.
    internal static class HierarchyRuleMatcher
    {
        private static readonly Dictionary<string, Regex> Patterns = new Dictionary<string, Regex>();

        // Index into spec.rules of the first rule that matches, -1 when none does.
        public static int FirstMatch(GameObject target, IList<LayoutRule> rules)
        {
            for (int i = 0; i < rules.Count; i++)
                if (Matches(target, rules[i])) return i;
            return -1;
        }

        public static bool Matches(GameObject target, LayoutRule rule)
        {
            if (rule.kind == LayoutRuleKind.NamePattern)
            {
                if (!Patterns.TryGetValue(rule.match, out Regex pattern)) Patterns[rule.match] = pattern = new Regex(rule.match);
                return pattern.IsMatch(target.name);
            }
            var type = TypeNameResolver.Resolve(rule.match);
            return type != null && typeof(Component).IsAssignableFrom(type) && target.GetComponent(type) != null;
        }
    }
}
