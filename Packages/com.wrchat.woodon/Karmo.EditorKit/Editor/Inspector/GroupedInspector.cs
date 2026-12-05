using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Karmo.EditorKit.Inspector
{
    // A common inspector that draws fields tagged [InspectorGroup] inside collapsible groups and locks fields tagged
    // [InspectorReadOnly]. Everything it draws goes through serializedObject, exactly like the default inspector.
    // A host that needs a header first (for example a framework's own header) overrides DrawHostHeader.
    public class GroupedInspector : UnityEditor.Editor
    {
        // Return true to stop drawing (the header already explained why, for example a missing setup).
        protected virtual bool DrawHostHeader() => false;

        public override void OnInspectorGUI()
        {
            if (DrawHostHeader()) return;
            serializedObject.Update();
            var fields = new List<InspectorFieldInfo>();
            var iterator = serializedObject.GetIterator();
            for (bool enter = true; iterator.NextVisible(enter); enter = false)
            {
                if (iterator.propertyPath == "m_Script") continue;
                fields.Add(InspectorGroupModel.Describe(target.GetType(), iterator.name));
            }
            foreach (var field in InspectorGroupModel.Ungrouped(fields)) DrawField(field);
            foreach (var block in InspectorGroupModel.Groups(fields)) DrawGroup(block);
            serializedObject.ApplyModifiedProperties();
        }

        private void DrawGroup(InspectorGroupBlock block)
        {
            string key = "Karmo.EditorKit.Group/" + target.GetType().FullName + "/" + block.name;
            bool open = SessionState.GetBool(key, block.openByDefault);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            bool now = EditorGUILayout.Foldout(open, block.name + "  (" + block.fields.Count + ")", true);
            if (now != open) SessionState.SetBool(key, now);
            if (now)
            {
                EditorGUI.indentLevel++;
                foreach (var field in block.fields) DrawField(field);
                EditorGUI.indentLevel--;
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawField(InspectorFieldInfo field)
        {
            var property = serializedObject.FindProperty(field.propertyName);
            if (property == null) return;
            bool locked = field.readOnly && (!field.readOnlyInPlayModeOnly || EditorApplication.isPlaying);
            using (new EditorGUI.DisabledScope(locked)) EditorGUILayout.PropertyField(property, true);
        }
    }
}
