using System;
using System.Diagnostics;

namespace Karmo.EditorKit
{
    // Draws the field greyed out in a grouped inspector. PlayModeOnly keeps it editable while editing and locks it
    // while the game runs, for values that the running game owns.
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false)]
    public sealed class InspectorReadOnlyAttribute : Attribute
    {
        public readonly bool PlayModeOnly;

        public InspectorReadOnlyAttribute(bool playModeOnly = false)
        {
            PlayModeOnly = playModeOnly;
        }
    }
}
