using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Tidz.Editors
{
    [CanEditMultipleObjects]
    [CustomEditor(typeof(MonoBehaviour), true, isFallback = true)]
    public class TidzInspectorEditor : UnityEditor.Editor
    {
        InspectorDrawer _drawer;

        bool UsesTidz => target != null && InspectorTypeInfo.Get(target.GetType()).UsesTidz;

        protected virtual void OnEnable() { }

        protected virtual void OnDisable() { }

        public override VisualElement CreateInspectorGUI()
        {
            if (UsesTidz) return null;
            var root = new VisualElement();
            InspectorElement.FillDefaultInspector(root, serializedObject, this);
            return root;
        }

        public override void OnInspectorGUI()
        {
            if (!UsesTidz)
            {
                base.OnInspectorGUI();
                return;
            }

            _drawer ??= new InspectorDrawer();
            _drawer.Draw(serializedObject, targets);
        }
    }

    [CanEditMultipleObjects]
    [CustomEditor(typeof(ScriptableObject), true, isFallback = true)]
    public class TidzScriptableObjectEditor : TidzInspectorEditor { }
}
