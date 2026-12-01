using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Tidz.Inspector;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tidz.Editors
{
    public sealed class InspectorScope
    {
        public SerializedObject SerializedObject;
        public Object[] Targets;
        public SerializedProperty Property;
        public object Instance;
        public Type Type;

        public string Path => Property != null ? Property.propertyPath : "";

        public SerializedProperty Find(string name) =>
            Property == null ? SerializedObject.FindProperty(name) : Property.FindPropertyRelative(name);

        public IEnumerable<KeyValuePair<Object, object>> AllInstances()
        {
            foreach (var t in Targets)
            {
                if (t == null) continue;
                yield return new KeyValuePair<Object, object>(t, Property == null ? t : InspectorPath.GetValue(t, Property.propertyPath));
            }
        }

        public InspectorScope Child(SerializedProperty property, Type type)
        {
            var instance = InspectorPath.GetValue(Targets[0], property.propertyPath);
            return new InspectorScope
            {
                SerializedObject = SerializedObject,
                Targets = Targets,
                Property = property.Copy(),
                Instance = instance,
                Type = instance != null && type != null && type.IsInstanceOfType(instance) ? instance.GetType() : type,
            };
        }
    }

    public static class InspectorPath
    {
        public static object GetValue(object root, string path)
        {
            object current = root;
            var parts = path.Split('.');
            for (int i = 0; i < parts.Length; i++)
            {
                if (current == null) return null;
                string part = parts[i];
                if (part == "Array" && i + 1 < parts.Length && parts[i + 1].StartsWith("data["))
                {
                    int index = int.Parse(parts[i + 1].Substring(5, parts[i + 1].Length - 6));
                    current = current is IList list && index < list.Count ? list[index] : null;
                    i++;
                    continue;
                }
                var field = FindField(current.GetType(), part);
                if (field == null) return null;
                current = field.GetValue(current);
            }
            return current;
        }

        public static FieldInfo FindField(Type type, string name)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            return null;
        }
    }

    public sealed class InspectorDrawer
    {
        const float DefaultButtonHeight = 22f;
        const float DefaultPreviewHeight = 64f;

        static readonly Dictionary<string, object[]> s_buttonArgs = new Dictionary<string, object[]>();
        static readonly HashSet<string> s_loggedErrors = new HashSet<string>();

        struct MemberState
        {
            public bool Enabled;
            public Color Color;
            public float LabelWidth;
        }

        static class Styles
        {
            static GUIStyle s_groupBox, s_boldFoldout, s_suffix, s_titleSub, s_centeredBold;

            public static GUIStyle GroupBox => s_groupBox ??= new GUIStyle(EditorStyles.helpBox)
            {
                padding = new RectOffset(6, 6, 4, 4),
                margin = new RectOffset(0, 0, 2, 2),
            };

            public static GUIStyle BoldFoldout => s_boldFoldout ??= new GUIStyle(EditorStyles.foldout) { fontStyle = FontStyle.Bold };

            public static GUIStyle Suffix => s_suffix ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight };

            public static GUIStyle TitleSub => s_titleSub ??= new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };

            public static GUIStyle CenteredBold => s_centeredBold ??= new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter };
        }

        public void Draw(SerializedObject serializedObject, Object[] targets)
        {
            serializedObject.UpdateIfRequiredOrScript();

            var script = serializedObject.FindProperty("m_Script");
            if (script != null)
            {
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.PropertyField(script);
            }

            var info = InspectorTypeInfo.Get(targets[0].GetType());
            var scope = new InspectorScope
            {
                SerializedObject = serializedObject,
                Targets = targets,
                Instance = targets[0],
                Type = info.Type,
            };
            DrawChildren(info.Root, scope);

            serializedObject.ApplyModifiedProperties();
        }

        #region Groups

        void DrawChildren(InspectorGroup group, InspectorScope scope)
        {
            foreach (var child in group.Children)
            {
                if (child is InspectorMember member) DrawMember(member, scope);
                else DrawGroup((InspectorGroup)child, scope);
            }
        }

        void DrawGroup(InspectorGroup group, InspectorScope scope)
        {
            if (!AnyVisible(group, scope)) return;

            switch (group.Attribute)
            {
                case FoldoutGroupAttribute foldout:
                {
                    string key = StateKey(scope, "fold/" + group.Path);
                    bool open = SessionState.GetBool(key, foldout.HasDefinedExpanded && foldout.Expanded);
                    EditorGUILayout.BeginVertical(Styles.GroupBox);
                    var rect = EditorGUILayout.GetControlRect();
                    bool next = EditorGUI.Foldout(rect, open, group.Label, true, Styles.BoldFoldout);
                    if (next != open) SessionState.SetBool(key, next);
                    if (next) DrawChildren(group, scope);
                    EditorGUILayout.EndVertical();
                    break;
                }
                case BoxGroupAttribute box:
                {
                    EditorGUILayout.BeginVertical(Styles.GroupBox);
                    if (box.ShowLabel)
                    {
                        EditorGUILayout.LabelField(group.Label, box.CenterLabel ? Styles.CenteredBold : EditorStyles.boldLabel);
                        DrawLine();
                    }
                    DrawChildren(group, scope);
                    EditorGUILayout.EndVertical();
                    break;
                }
                case HorizontalGroupAttribute _:
                    DrawHorizontal(group, scope);
                    break;
                case ButtonGroupAttribute buttons:
                    DrawButtonRow(group, scope, buttons.ButtonHeight);
                    break;
                default:
                    EditorGUILayout.BeginVertical();
                    DrawChildren(group, scope);
                    EditorGUILayout.EndVertical();
                    break;
            }
        }

        void DrawHorizontal(InspectorGroup group, InspectorScope scope)
        {
            var visible = group.Children.Where(c => c is InspectorMember m ? IsDrawn(m, scope) : AnyVisible((InspectorGroup)c, scope)).ToList();
            if (visible.Count == 0) return;

            float available = EditorGUIUtility.currentViewWidth - 40f - EditorGUI.indentLevel * 15f;
            float fixedWidth = 0f;
            int flexible = 0;
            var widths = new float[visible.Count];
            for (int i = 0; i < visible.Count; i++)
            {
                float w = 0f;
                if (visible[i] is InspectorMember m)
                {
                    var h = m.GetAll<HorizontalGroupAttribute>().FirstOrDefault(a => a.GroupID == group.Path);
                    if (h != null) w = h.Width;
                }
                else if (((InspectorGroup)visible[i]).Attribute is HorizontalGroupAttribute hg)
                {
                    w = hg.Width;
                }
                widths[i] = w > 1f ? w : w > 0f ? available * w : 0f;
                if (widths[i] > 0f) fixedWidth += widths[i];
                else flexible++;
            }
            float flexibleWidth = flexible > 0 ? Mathf.Max(40f, (available - fixedWidth) / flexible) : 0f;

            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUILayout.BeginHorizontal();
            for (int i = 0; i < visible.Count; i++)
            {
                float columnWidth = widths[i] > 0f ? widths[i] : flexibleWidth;
                if (widths[i] > 0f) EditorGUILayout.BeginVertical(GUILayout.Width(widths[i]));
                else EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true));
                EditorGUIUtility.labelWidth = Mathf.Min(labelWidth, columnWidth * 0.45f);
                if (visible[i] is InspectorMember m) DrawMember(m, scope);
                else DrawGroup((InspectorGroup)visible[i], scope);
                EditorGUIUtility.labelWidth = labelWidth;
                EditorGUILayout.EndVertical();
            }
            EditorGUILayout.EndHorizontal();
        }

        void DrawButtonRow(InspectorGroup group, InspectorScope scope, float height)
        {
            EditorGUILayout.BeginHorizontal();
            foreach (var child in group.Children)
            {
                if (child is InspectorMember m)
                {
                    if (!IsVisible(m, scope)) continue;
                    if (m.Kind == InspectorMemberKind.Method && m.Has<ButtonAttribute>()) DrawButton(m, scope, height, true);
                    else
                    {
                        EditorGUILayout.BeginVertical();
                        DrawMember(m, scope);
                        EditorGUILayout.EndVertical();
                    }
                }
                else
                {
                    EditorGUILayout.BeginVertical();
                    DrawGroup((InspectorGroup)child, scope);
                    EditorGUILayout.EndVertical();
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        bool AnyVisible(InspectorGroup group, InspectorScope scope)
        {
            foreach (var child in group.Children)
            {
                if (child is InspectorMember m ? IsDrawn(m, scope) : AnyVisible((InspectorGroup)child, scope)) return true;
            }
            return false;
        }

        bool IsDrawn(InspectorMember m, InspectorScope scope)
        {
            if (!IsVisible(m, scope)) return false;
            if (m.Kind == InspectorMemberKind.SerializedField && scope.Find(m.Name) == null) return m.Has<ShowInInspectorAttribute>();
            return true;
        }

        #endregion

        #region Members

        void DrawMember(InspectorMember m, InspectorScope scope)
        {
            if (!IsVisible(m, scope)) return;

            switch (m.Kind)
            {
                case InspectorMemberKind.Method:
                    if (m.Has<OnInspectorGUIAttribute>()) DrawOnInspectorGUI(m, scope);
                    if (m.Has<ButtonAttribute>()) DrawButton(m, scope, 0f, false);
                    break;
                case InspectorMemberKind.SerializedField:
                {
                    var prop = scope.Find(m.Name);
                    if (prop == null)
                    {
                        if (m.Has<ShowInInspectorAttribute>()) DrawReflected(m, scope);
                        return;
                    }
                    var state = BeginMember(m, scope);
                    DrawProperty(m, prop, scope);
                    EndMember(state);
                    break;
                }
                case InspectorMemberKind.ShowInInspector:
                    DrawReflected(m, scope);
                    break;
            }
        }

        MemberState BeginMember(InspectorMember m, InspectorScope scope)
        {
            var title = m.Get<TitleAttribute>();
            if (title != null) DrawTitle(title, scope);

            foreach (var info in m.GetAll<InfoBoxAttribute>())
            {
                if (info.VisibleIf != null && !Condition(info.VisibleIf, false, null, scope)) continue;
                EditorGUILayout.HelpBox(ResolveText(info.Message, scope), ToMessageType(info.InfoMessageType));
            }

            var state = new MemberState
            {
                Enabled = GUI.enabled,
                Color = GUI.color,
                LabelWidth = EditorGUIUtility.labelWidth,
            };

            GUI.enabled = state.Enabled && IsEnabled(m, scope);

            var color = m.Get<GUIColorAttribute>();
            if (color != null) GUI.color = ResolveColor(color, scope, state.Color);

            var labelWidth = m.Get<LabelWidthAttribute>();
            if (labelWidth != null) EditorGUIUtility.labelWidth = labelWidth.Width;

            return state;
        }

        static void EndMember(MemberState state)
        {
            GUI.enabled = state.Enabled;
            GUI.color = state.Color;
            EditorGUIUtility.labelWidth = state.LabelWidth;
        }

        void DrawProperty(InspectorMember m, SerializedProperty prop, InspectorScope scope)
        {
            var label = MakeLabel(m, scope);
            var inlineButtons = m.GetAll<InlineButtonAttribute>()
                .Where(b => string.IsNullOrEmpty(b.ShowIf) || Condition(b.ShowIf, false, null, scope)).ToList();
            var suffix = m.Get<SuffixLabelAttribute>();
            bool row = inlineButtons.Count > 0 || (suffix != null && !suffix.Overlay);

            if (row) EditorGUILayout.BeginHorizontal();

            DrawValue(m, prop, label, scope);

            if (suffix != null) DrawSuffix(suffix, scope);

            foreach (var button in inlineButtons)
            {
                string text = !string.IsNullOrEmpty(button.Label) ? button.Label : ObjectNames.NicifyVariableName(button.Action.TrimStart('@'));
                if (GUILayout.Button(text, EditorStyles.miniButton, GUILayout.ExpandWidth(false), GUILayout.Height(EditorGUIUtility.singleLineHeight)))
                    RunAction(button.Action, scope);
            }

            if (row) EditorGUILayout.EndHorizontal();

            Clamp(m, prop, scope);
            Validate(m, scope);
        }

        void DrawValue(InspectorMember m, SerializedProperty prop, GUIContent label, InspectorScope scope)
        {
            var fieldType = m.ValueType;

            var customDrawer = m.Get<CustomValueDrawerAttribute>();
            if (customDrawer != null)
            {
                DrawDecorators(m);
                DrawCustomValue(customDrawer, m, label, scope);
                return;
            }

            var dropdown = m.Get<ValueDropdownAttribute>();
            if (dropdown != null && !(prop.isArray && prop.propertyType != SerializedPropertyType.String))
            {
                DrawDecorators(m);
                DrawDropdown(dropdown, prop, label, scope, fieldType);
                return;
            }

            if (m.Has<EnumToggleButtonsAttribute>() && prop.propertyType == SerializedPropertyType.Enum && !fieldType.IsDefined(typeof(FlagsAttribute), false))
            {
                DrawDecorators(m);
                DrawEnumToggle(prop, label);
                return;
            }

            if (m.Has<ToggleLeftAttribute>() && prop.propertyType == SerializedPropertyType.Boolean)
            {
                DrawDecorators(m);
                var rect = EditorGUILayout.GetControlRect();
                EditorGUI.BeginProperty(rect, label, prop);
                EditorGUI.showMixedValue = prop.hasMultipleDifferentValues;
                EditorGUI.BeginChangeCheck();
                bool value = EditorGUI.ToggleLeft(rect, label, prop.boolValue);
                if (EditorGUI.EndChangeCheck()) prop.boolValue = value;
                EditorGUI.showMixedValue = false;
                EditorGUI.EndProperty();
                return;
            }

            var minMax = m.Get<MinMaxSliderAttribute>();
            if (minMax != null && (prop.propertyType == SerializedPropertyType.Vector2 || prop.propertyType == SerializedPropertyType.Vector2Int))
            {
                DrawDecorators(m);
                DrawMinMax(minMax, prop, label);
                return;
            }

            if (prop.propertyType == SerializedPropertyType.ObjectReference && typeof(Object).IsAssignableFrom(fieldType))
            {
                var preview = m.Get<PreviewFieldAttribute>();
                if (preview != null)
                {
                    DrawDecorators(m);
                    DrawPreview(preview, prop, label, fieldType, !m.Has<AssetsOnlyAttribute>());
                    return;
                }
                if (m.Has<AssetsOnlyAttribute>())
                {
                    DrawDecorators(m);
                    var rect = EditorGUILayout.GetControlRect();
                    EditorGUI.BeginProperty(rect, label, prop);
                    EditorGUI.showMixedValue = prop.hasMultipleDifferentValues;
                    EditorGUI.BeginChangeCheck();
                    var value = EditorGUI.ObjectField(rect, label, prop.objectReferenceValue, fieldType, false);
                    if (EditorGUI.EndChangeCheck()) prop.objectReferenceValue = value;
                    EditorGUI.showMixedValue = false;
                    EditorGUI.EndProperty();
                    return;
                }
            }

            if (prop.propertyType == SerializedPropertyType.ManagedReference)
            {
                DrawDecorators(m);
                DrawManagedReference(prop, label, m.Has<HideLabelAttribute>(), scope);
                return;
            }

            if (prop.isArray && prop.propertyType != SerializedPropertyType.String)
            {
                if (NeedsCustomList(m))
                {
                    DrawDecorators(m);
                    DrawList(m, prop, label, scope);
                    return;
                }
            }
            else if (prop.propertyType == SerializedPropertyType.Generic && prop.hasVisibleChildren
                     && (InspectorTypeInfo.TypeUsesTidz(fieldType) || m.Has<HideLabelAttribute>() || m.Has<InlinePropertyAttribute>()))
            {
                DrawDecorators(m);
                bool hideLabel = m.Has<HideLabelAttribute>();
                bool inline = hideLabel || m.Has<InlinePropertyAttribute>();
                DrawNested(prop, label, fieldType, inline, inline && !hideLabel, scope);
                return;
            }

            EditorGUILayout.PropertyField(prop, label, true);
        }

        static void DrawDecorators(InspectorMember m)
        {
            if (m.Field == null) return;
            foreach (var a in m.Field.GetCustomAttributes(typeof(PropertyAttribute), true))
            {
                if (a is HeaderAttribute header)
                {
                    EditorGUILayout.Space(6f);
                    EditorGUILayout.LabelField(header.header, EditorStyles.boldLabel);
                }
                else if (a is SpaceAttribute space)
                {
                    EditorGUILayout.Space(space.height);
                }
            }
        }

        GUIContent MakeLabel(InspectorMember m, InspectorScope scope)
        {
            if (m.Has<HideLabelAttribute>()) return GUIContent.none;
            var labelText = m.Get<LabelTextAttribute>();
            string text = labelText != null ? ResolveText(labelText.Text, scope) : ObjectNames.NicifyVariableName(m.Name);
            var tooltip = m.Get<TooltipAttribute>();
            return new GUIContent(text, tooltip?.tooltip);
        }

        void DrawTitle(TitleAttribute title, InspectorScope scope)
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField(ResolveText(title.Title, scope), title.Bold ? EditorStyles.boldLabel : EditorStyles.label);
            if (!string.IsNullOrEmpty(title.Subtitle)) EditorGUILayout.LabelField(ResolveText(title.Subtitle, scope), Styles.TitleSub);
            if (title.HorizontalLine) DrawLine();
            EditorGUILayout.Space(2f);
        }

        static void DrawLine()
        {
            var rect = EditorGUILayout.GetControlRect(false, 1f);
            rect = EditorGUI.IndentedRect(rect);
            EditorGUI.DrawRect(rect, EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.15f) : new Color(0f, 0f, 0f, 0.25f));
        }

        void DrawSuffix(SuffixLabelAttribute suffix, InspectorScope scope)
        {
            var content = new GUIContent(ResolveText(suffix.Label, scope));
            if (suffix.Overlay)
            {
                var last = GUILayoutUtility.GetLastRect();
                var size = Styles.Suffix.CalcSize(content);
                var rect = new Rect(last.xMax - size.x - 4f, last.y, size.x, EditorGUIUtility.singleLineHeight);
                using (new EditorGUI.DisabledScope(true))
                    GUI.Label(rect, content, Styles.Suffix);
            }
            else
            {
                using (new EditorGUI.DisabledScope(true))
                    GUILayout.Label(content, Styles.Suffix, GUILayout.ExpandWidth(false), GUILayout.Height(EditorGUIUtility.singleLineHeight));
            }
        }

        void DrawCustomValue(CustomValueDrawerAttribute attr, InspectorMember m, GUIContent label, InspectorScope scope)
        {
            var method = InspectorExpression.FindMember(scope.Type, attr.Action) as MethodInfo;
            if (method == null)
            {
                LogOnce($"CustomValueDrawer: method '{attr.Action}' not found on {scope.Type?.Name}");
                return;
            }
            object current = scope.Instance != null ? InspectorExpression.ReadMember(m.Member, scope.Instance) : null;
            var parameters = method.GetParameters();
            var args = parameters.Length >= 2 ? new[] { current, label } : parameters.Length == 1 ? new[] { current } : Array.Empty<object>();
            EditorGUI.BeginChangeCheck();
            object next = Call(method, scope.Instance, args);
            if (EditorGUI.EndChangeCheck() && !Equals(next, current)) SetOnAll(m.Member, scope, next, "Change " + label.text);
        }

        void DrawDropdown(ValueDropdownAttribute attr, SerializedProperty prop, GUIContent label, InspectorScope scope, Type fieldType)
        {
            var items = new List<KeyValuePair<string, object>>();
            try
            {
                var raw = InspectorExpression.GetMember(attr.ValuesGetter, scope.Instance, scope.Type);
                if (raw is IEnumerable enumerable)
                {
                    foreach (var item in enumerable)
                    {
                        if (item == null) { items.Add(new KeyValuePair<string, object>("None", null)); continue; }
                        var t = item.GetType();
                        var textMember = t.GetProperty("Text") ?? (MemberInfo)t.GetField("Text");
                        var valueMember = t.GetProperty("Value") ?? (MemberInfo)t.GetField("Value");
                        if (textMember != null && valueMember != null && !(item is string))
                            items.Add(new KeyValuePair<string, object>(InspectorExpression.ReadMember(textMember, item)?.ToString(), InspectorExpression.ReadMember(valueMember, item)));
                        else
                            items.Add(new KeyValuePair<string, object>(item.ToString(), item));
                    }
                }
            }
            catch (Exception e)
            {
                LogOnce($"ValueDropdown '{attr.ValuesGetter}': {e.GetBaseException().Message}");
                EditorGUILayout.PropertyField(prop, label, true);
                return;
            }

            object current = GetPropertyValue(prop, fieldType);
            string currentText = prop.hasMultipleDifferentValues ? "—" : current?.ToString() ?? "None";
            foreach (var item in items)
                if (InspectorExpression.AreEqual(item.Value, current)) { currentText = item.Key; break; }

            var rect = EditorGUILayout.GetControlRect();
            EditorGUI.BeginProperty(rect, label, prop);
            if (label != GUIContent.none) rect = EditorGUI.PrefixLabel(rect, label);
            if (EditorGUI.DropdownButton(rect, new GUIContent(currentText), FocusType.Keyboard))
            {
                var menu = new GenericMenu();
                var so = prop.serializedObject;
                string path = prop.propertyPath;
                foreach (var item in items)
                {
                    var value = item.Value;
                    menu.AddItem(new GUIContent(string.IsNullOrEmpty(item.Key) ? " " : item.Key), InspectorExpression.AreEqual(value, current), () => SetPropertyValue(so, path, value));
                }
                menu.DropDown(rect);
            }
            EditorGUI.EndProperty();
        }

        static void DrawEnumToggle(SerializedProperty prop, GUIContent label)
        {
            var rect = EditorGUILayout.GetControlRect();
            EditorGUI.BeginProperty(rect, label, prop);
            if (label != GUIContent.none) rect = EditorGUI.PrefixLabel(rect, label);
            int indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            EditorGUI.BeginChangeCheck();
            int index = GUI.Toolbar(rect, prop.hasMultipleDifferentValues ? -1 : prop.enumValueIndex, prop.enumDisplayNames, EditorStyles.miniButton);
            if (EditorGUI.EndChangeCheck()) prop.enumValueIndex = index;
            EditorGUI.indentLevel = indent;
            EditorGUI.EndProperty();
        }

        static void DrawMinMax(MinMaxSliderAttribute attr, SerializedProperty prop, GUIContent label)
        {
            bool isInt = prop.propertyType == SerializedPropertyType.Vector2Int;
            Vector2 value = isInt ? (Vector2)prop.vector2IntValue : prop.vector2Value;

            var rect = EditorGUILayout.GetControlRect();
            EditorGUI.BeginProperty(rect, label, prop);
            if (label != GUIContent.none) rect = EditorGUI.PrefixLabel(rect, label);
            int indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            EditorGUI.BeginChangeCheck();
            if (attr.ShowFields)
            {
                const float fieldWidth = 50f;
                var minRect = new Rect(rect.x, rect.y, fieldWidth, rect.height);
                var sliderRect = new Rect(rect.x + fieldWidth + 4f, rect.y, Mathf.Max(0f, rect.width - fieldWidth * 2f - 8f), rect.height);
                var maxRect = new Rect(rect.xMax - fieldWidth, rect.y, fieldWidth, rect.height);
                value.x = EditorGUI.FloatField(minRect, value.x);
                EditorGUI.MinMaxSlider(sliderRect, ref value.x, ref value.y, attr.MinValue, attr.MaxValue);
                value.y = EditorGUI.FloatField(maxRect, value.y);
            }
            else
            {
                EditorGUI.MinMaxSlider(rect, ref value.x, ref value.y, attr.MinValue, attr.MaxValue);
            }
            if (EditorGUI.EndChangeCheck())
            {
                value.x = Mathf.Clamp(value.x, attr.MinValue, value.y);
                value.y = Mathf.Clamp(value.y, value.x, attr.MaxValue);
                if (isInt) prop.vector2IntValue = new Vector2Int(Mathf.RoundToInt(value.x), Mathf.RoundToInt(value.y));
                else prop.vector2Value = value;
            }
            EditorGUI.indentLevel = indent;
            EditorGUI.EndProperty();
        }

        static void DrawPreview(PreviewFieldAttribute attr, SerializedProperty prop, GUIContent label, Type fieldType, bool allowSceneObjects)
        {
            float height = attr.Height > 0f ? attr.Height : DefaultPreviewHeight;
            var full = GUILayoutUtility.GetRect(0f, height, GUILayout.ExpandWidth(true));
            full = EditorGUI.IndentedRect(full);
            EditorGUI.BeginProperty(full, label, prop);

            var area = full;
            if (label != GUIContent.none)
            {
                float lw = EditorGUIUtility.labelWidth - EditorGUI.indentLevel * 15f;
                EditorGUI.LabelField(new Rect(full.x, full.y, lw, EditorGUIUtility.singleLineHeight), label);
                area = new Rect(full.x + lw + 2f, full.y, Mathf.Max(height, full.width - lw - 2f), height);
            }

            float x;
            switch (attr.Alignment)
            {
                case ObjectFieldAlignment.Left: x = area.x; break;
                case ObjectFieldAlignment.Center: x = area.center.x - height * 0.5f; break;
                default: x = area.xMax - height; break;
            }
            var box = new Rect(x, area.y, height, height);

            int indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            EditorGUI.showMixedValue = prop.hasMultipleDifferentValues;
            EditorGUI.BeginChangeCheck();
            Object value;
            bool thumbnailType = typeof(Texture).IsAssignableFrom(fieldType) || typeof(Sprite).IsAssignableFrom(fieldType);
            if (thumbnailType)
            {
                value = EditorGUI.ObjectField(box, GUIContent.none, prop.objectReferenceValue, fieldType, allowSceneObjects);
            }
            else
            {
                GUI.Box(box, GUIContent.none, EditorStyles.helpBox);
                var current = prop.objectReferenceValue;
                if (current != null)
                {
                    var texture = AssetPreview.GetAssetPreview(current) ?? AssetPreview.GetMiniThumbnail(current);
                    if (texture != null) GUI.DrawTexture(new Rect(box.x + 2f, box.y + 2f, box.width - 4f, box.height - 4f - EditorGUIUtility.singleLineHeight), texture, ScaleMode.ScaleToFit);
                }
                var fieldRect = new Rect(box.x, box.yMax - EditorGUIUtility.singleLineHeight, box.width, EditorGUIUtility.singleLineHeight);
                value = EditorGUI.ObjectField(fieldRect, GUIContent.none, current, fieldType, allowSceneObjects);
            }
            if (EditorGUI.EndChangeCheck()) prop.objectReferenceValue = value;
            EditorGUI.showMixedValue = false;
            EditorGUI.indentLevel = indent;
            EditorGUI.EndProperty();
        }

        void DrawNested(SerializedProperty prop, GUIContent label, Type type, bool inline, bool showInlineLabel, InspectorScope scope)
        {
            if (inline)
            {
                if (showInlineLabel) EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
                if (showInlineLabel) EditorGUI.indentLevel++;
                DrawPropertyChildren(prop, type, scope);
                if (showInlineLabel) EditorGUI.indentLevel--;
                return;
            }

            prop.isExpanded = EditorGUILayout.Foldout(prop.isExpanded, label, true);
            if (!prop.isExpanded) return;
            EditorGUI.indentLevel++;
            DrawPropertyChildren(prop, type, scope);
            EditorGUI.indentLevel--;
        }

        void DrawPropertyChildren(SerializedProperty prop, Type type, InspectorScope scope)
        {
            var child = scope.Child(prop, type);
            if (child.Type != null && InspectorTypeInfo.TypeUsesTidz(child.Type))
            {
                DrawChildren(InspectorTypeInfo.Get(child.Type).Root, child);
                return;
            }

            var it = prop.Copy();
            var end = it.GetEndProperty();
            bool enter = true;
            while (it.NextVisible(enter) && !SerializedProperty.EqualContents(it, end))
            {
                EditorGUILayout.PropertyField(it, true);
                enter = false;
            }
        }

        #endregion

        #region Managed references

        void DrawManagedReference(SerializedProperty prop, GUIContent label, bool hideLabel, InspectorScope scope)
        {
            var value = prop.managedReferenceValue;
            var rect = EditorGUILayout.GetControlRect();
            Rect buttonRect = rect;
            if (!hideLabel && label != GUIContent.none)
            {
                float lw = EditorGUIUtility.labelWidth;
                prop.isExpanded = EditorGUI.Foldout(new Rect(rect.x, rect.y, lw, rect.height), prop.isExpanded, label, true);
                buttonRect = new Rect(rect.x + lw + 2f, rect.y, Mathf.Max(20f, rect.width - lw - 2f), rect.height);
            }

            int indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            if (EditorGUI.DropdownButton(buttonRect, new GUIContent(TypeLabel(value)), FocusType.Keyboard))
                ShowTypeMenu(prop, buttonRect, false);
            EditorGUI.indentLevel = indent;

            if (value == null || (!hideLabel && label != GUIContent.none && !prop.isExpanded)) return;
            EditorGUI.indentLevel++;
            DrawPropertyChildren(prop, value.GetType(), scope);
            EditorGUI.indentLevel--;
        }

        static string TypeLabel(object value) => value == null ? "None" : ObjectNames.NicifyVariableName(value.GetType().Name);

        static Type ManagedBaseType(SerializedProperty prop)
        {
            string name = prop.managedReferenceFieldTypename;
            if (string.IsNullOrEmpty(name)) return typeof(object);
            int space = name.IndexOf(' ');
            if (space < 0) return Type.GetType(name);
            return Type.GetType(name.Substring(space + 1) + ", " + name.Substring(0, space));
        }

        static IEnumerable<Type> AssignableTypes(Type baseType)
        {
            if (baseType == null) yield break;
            var list = TypeCache.GetTypesDerivedFrom(baseType).ToList();
            list.Add(baseType);
            foreach (var t in list.Distinct().OrderBy(t => t.Name))
            {
                if (t.IsAbstract || t.IsInterface || t.IsGenericTypeDefinition) continue;
                if (typeof(Object).IsAssignableFrom(t)) continue;
                if (!t.IsSerializable && !t.IsValueType) continue;
                yield return t;
            }
        }

        static object CreateInstance(Type type)
        {
            try { return Activator.CreateInstance(type, true); }
            catch { return System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type); }
        }

        static object Clone(object value)
        {
            if (value == null) return null;
            var copy = CreateInstance(value.GetType());
            EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(value), copy);
            return copy;
        }

        static void ShowTypeMenu(SerializedProperty prop, Rect rect, bool appendToArray)
        {
            var so = prop.serializedObject;
            string path = prop.propertyPath;
            Type baseType;
            object current = null;
            if (appendToArray)
            {
                prop.arraySize++;
                baseType = ManagedBaseType(prop.GetArrayElementAtIndex(prop.arraySize - 1));
                prop.arraySize--;
            }
            else
            {
                baseType = ManagedBaseType(prop);
                current = prop.managedReferenceValue;
            }

            var menu = new GenericMenu();
            if (!appendToArray) menu.AddItem(new GUIContent("None"), current == null, () => AssignManaged(so, path, null, false));
            foreach (var type in AssignableTypes(baseType))
            {
                var t = type;
                menu.AddItem(new GUIContent(ObjectNames.NicifyVariableName(t.Name)), current != null && current.GetType() == t, () => AssignManaged(so, path, t, appendToArray));
            }
            menu.DropDown(rect);
        }

        static void AssignManaged(SerializedObject so, string path, Type type, bool append)
        {
            so.Update();
            var p = so.FindProperty(path);
            if (p == null) return;
            if (append)
            {
                int index = p.arraySize;
                p.arraySize++;
                p.GetArrayElementAtIndex(index).managedReferenceValue = CreateInstance(type);
            }
            else
            {
                p.managedReferenceValue = type == null ? null : CreateInstance(type);
                p.isExpanded = true;
            }
            so.ApplyModifiedProperties();
        }

        #endregion

        #region Lists

        static bool NeedsCustomList(InspectorMember m)
        {
            if (m.Has<ListDrawerSettingsAttribute>()) return true;
            if (m.Field != null && m.Field.IsDefined(typeof(SerializeReference), true)) return true;
            return InspectorTypeInfo.TypeUsesTidz(InspectorTypeInfo.GetElementType(m.ValueType));
        }

        void DrawList(InspectorMember m, SerializedProperty prop, GUIContent label, InspectorScope scope)
        {
            var settings = m.Get<ListDrawerSettingsAttribute>();
            bool managed = m.Field != null && m.Field.IsDefined(typeof(SerializeReference), true);
            var elementType = InspectorTypeInfo.GetElementType(m.ValueType);
            bool alwaysOpen = settings != null && settings.HasDefinedExpanded && settings.Expanded;
            bool readOnly = settings != null && settings.IsReadOnly;
            bool canAdd = !(settings?.HideAddButton ?? false) && !readOnly;
            bool copyLast = settings?.AddCopiesLastElement ?? false;

            EditorGUILayout.BeginVertical(Styles.GroupBox);

            var header = EditorGUILayout.GetControlRect();
            const float buttonWidth = 22f;
            var addRect = new Rect(header.xMax - buttonWidth, header.y, buttonWidth, header.height);
            var typeRect = new Rect(addRect.x - buttonWidth, header.y, buttonWidth, header.height);
            bool showTypeButton = managed && copyLast && canAdd;
            float buttonsWidth = canAdd ? (showTypeButton ? buttonWidth * 2f : buttonWidth) : 0f;
            string count = prop.hasMultipleDifferentValues ? "—" : prop.arraySize + (prop.arraySize == 1 ? " item" : " items");
            var countSize = EditorStyles.miniLabel.CalcSize(new GUIContent(count));
            var countRect = new Rect(header.xMax - buttonsWidth - countSize.x - 4f, header.y, countSize.x, header.height);
            var labelRect = new Rect(header.x, header.y, Mathf.Max(0f, countRect.x - header.x - 4f), header.height);

            string labelText = label == GUIContent.none ? ObjectNames.NicifyVariableName(m.Name) : label.text;
            var headerLabel = new GUIContent(labelText, label.tooltip);
            if (alwaysOpen) EditorGUI.LabelField(labelRect, headerLabel, EditorStyles.boldLabel);
            else prop.isExpanded = EditorGUI.Foldout(labelRect, prop.isExpanded, headerLabel, true, Styles.BoldFoldout);
            GUI.Label(countRect, count, EditorStyles.miniLabel);

            if (canAdd && GUI.enabled)
            {
                if (GUI.Button(addRect, "+", EditorStyles.miniButton))
                {
                    if (managed && !(copyLast && prop.arraySize > 0)) ShowTypeMenu(prop, addRect, true);
                    else AddElement(prop, managed, copyLast);
                    prop.isExpanded = true;
                }
                if (showTypeButton && GUI.Button(typeRect, "▾", EditorStyles.miniButton))
                {
                    ShowTypeMenu(prop, typeRect, true);
                    prop.isExpanded = true;
                }
            }

            if (alwaysOpen || prop.isExpanded)
            {
                int remove = -1, moveFrom = -1, moveTo = -1;
                int size = prop.hasMultipleDifferentValues ? 0 : prop.arraySize;
                for (int i = 0; i < size; i++)
                    DrawListElement(m, settings, prop, i, size, managed, elementType, readOnly, scope, ref remove, ref moveFrom, ref moveTo);

                if (size == 0)
                {
                    using (new EditorGUI.DisabledScope(true))
                        EditorGUILayout.LabelField("Empty", EditorStyles.miniLabel);
                }

                if (remove >= 0)
                {
                    var element = prop.GetArrayElementAtIndex(remove);
                    if (element.propertyType == SerializedPropertyType.ObjectReference) element.objectReferenceValue = null;
                    prop.DeleteArrayElementAtIndex(remove);
                    if (prop.arraySize == size) prop.DeleteArrayElementAtIndex(remove);
                }
                else if (moveFrom >= 0 && moveTo >= 0 && moveTo < size)
                {
                    prop.MoveArrayElement(moveFrom, moveTo);
                }
            }

            EditorGUILayout.EndVertical();
        }

        static void AddElement(SerializedProperty prop, bool managed, bool copyLast)
        {
            int index = prop.arraySize;
            object last = managed && index > 0 ? prop.GetArrayElementAtIndex(index - 1).managedReferenceValue : null;
            prop.arraySize++;
            if (managed)
            {
                prop.GetArrayElementAtIndex(index).managedReferenceValue = copyLast ? Clone(last) : null;
            }
        }

        void DrawListElement(InspectorMember m, ListDrawerSettingsAttribute settings, SerializedProperty list, int index, int size,
            bool managed, Type elementType, bool readOnly, InspectorScope scope, ref int remove, ref int moveFrom, ref int moveTo)
        {
            var element = list.GetArrayElementAtIndex(index);
            string beginCallback = settings?.OnBeginListElementGUI;
            string endCallback = settings?.OnEndListElementGUI;
            bool customBox = !string.IsNullOrEmpty(beginCallback);
            bool simple = !managed && !(element.propertyType == SerializedPropertyType.Generic && element.hasVisibleChildren);

            if (customBox) InvokeIndexed(scope, beginCallback, index);
            else EditorGUILayout.BeginVertical(simple ? GUIStyle.none : Styles.GroupBox);

            string key = StateKey(scope, "elem/" + element.propertyPath);
            bool expanded = SessionState.GetBool(key, true);

            EditorGUILayout.BeginHorizontal();
            if (simple)
            {
                var label = settings != null && settings.ShowIndexLabels ? new GUIContent(index.ToString()) : GUIContent.none;
                var valueDropdown = m.Get<ValueDropdownAttribute>();
                if (valueDropdown != null) DrawDropdown(valueDropdown, element, label, scope, elementType);
                else EditorGUILayout.PropertyField(element, label, true);
            }
            else
            {
                string text = ElementLabel(element, index, settings, managed, scope);
                if (customBox)
                {
                    GUILayout.FlexibleSpace();
                }
                else
                {
                    var foldRect = GUILayoutUtility.GetRect(new GUIContent(text), Styles.BoldFoldout, GUILayout.ExpandWidth(true));
                    bool next = EditorGUI.Foldout(foldRect, expanded, text, true, Styles.BoldFoldout);
                    if (next != expanded) SessionState.SetBool(key, expanded = next);
                }

                if (managed)
                {
                    var content = new GUIContent(TypeLabel(element.managedReferenceValue));
                    var typeRect = GUILayoutUtility.GetRect(content, EditorStyles.popup, GUILayout.ExpandWidth(false), GUILayout.MinWidth(80f));
                    if (EditorGUI.DropdownButton(typeRect, content, FocusType.Keyboard)) ShowTypeMenu(element, typeRect, false);
                }
            }

            if (!readOnly && GUI.enabled)
            {
                if (settings?.DraggableItems ?? true)
                {
                    using (new EditorGUI.DisabledScope(index == 0))
                    {
                        if (GUILayout.Button("▲", EditorStyles.miniButtonLeft, GUILayout.Width(20f))) { moveFrom = index; moveTo = index - 1; }
                    }
                    using (new EditorGUI.DisabledScope(index == size - 1))
                    {
                        if (GUILayout.Button("▼", EditorStyles.miniButtonMid, GUILayout.Width(20f))) { moveFrom = index; moveTo = index + 1; }
                    }
                }
                if (!(settings?.HideRemoveButton ?? false))
                {
                    if (GUILayout.Button("✕", EditorStyles.miniButtonRight, GUILayout.Width(20f))) remove = index;
                }
            }
            EditorGUILayout.EndHorizontal();

            if (!simple && (expanded || customBox))
            {
                if (managed)
                {
                    var value = element.managedReferenceValue;
                    if (value != null) DrawPropertyChildren(element, value.GetType(), scope);
                }
                else
                {
                    DrawPropertyChildren(element, elementType, scope);
                }
            }

            if (customBox)
            {
                if (!string.IsNullOrEmpty(endCallback)) InvokeIndexed(scope, endCallback, index);
            }
            else EditorGUILayout.EndVertical();
        }

        string ElementLabel(SerializedProperty element, int index, ListDrawerSettingsAttribute settings, bool managed, InspectorScope scope)
        {
            if (!string.IsNullOrEmpty(settings?.ListElementLabelName))
            {
                var instance = InspectorPath.GetValue(scope.Targets[0], element.propertyPath);
                if (instance != null)
                {
                    try
                    {
                        var value = InspectorExpression.GetMember(settings.ListElementLabelName, instance, instance.GetType());
                        if (value != null) return value.ToString();
                    }
                    catch (Exception e)
                    {
                        LogOnce($"ListElementLabelName '{settings.ListElementLabelName}': {e.GetBaseException().Message}");
                    }
                }
            }
            if (managed) return TypeLabel(element.managedReferenceValue);
            return "Element " + index;
        }

        void InvokeIndexed(InspectorScope scope, string methodName, int index)
        {
            var method = InspectorExpression.FindMember(scope.Type, methodName) as MethodInfo;
            if (method == null)
            {
                LogOnce($"List callback '{methodName}' not found on {scope.Type?.Name}");
                return;
            }
            Call(method, scope.Instance, method.GetParameters().Length == 1 ? new object[] { index } : Array.Empty<object>());
        }

        #endregion

        #region Buttons

        void DrawButton(InspectorMember m, InspectorScope scope, float groupHeight, bool inRow)
        {
            var attr = m.Get<ButtonAttribute>();
            var method = m.Method;
            var state = BeginMember(m, scope);

            string name = attr?.Name ?? ObjectNames.NicifyVariableName(method.Name);
            var content = ButtonContent(name, attr?.Icon ?? SdfIconType.None);
            var tooltip = m.Get<TooltipAttribute>();
            if (tooltip != null) content.tooltip = tooltip.tooltip;

            float height = attr != null && attr.ButtonHeight > 0 ? attr.ButtonHeight : groupHeight > 0f ? groupHeight : DefaultButtonHeight;
            var parameters = method.GetParameters();

            if (parameters.Length > 0)
            {
                DrawButtonWithParameters(m, scope, content, height, parameters);
            }
            else
            {
                bool stretch = attr?.Stretch ?? true;
                if (inRow || stretch)
                {
                    if (GUILayout.Button(content, GUILayout.Height(height), GUILayout.ExpandWidth(true)))
                        Invoke(method, scope, Array.Empty<object>());
                }
                else
                {
                    float align = attr.ButtonAlignment;
                    EditorGUILayout.BeginHorizontal();
                    if (align > 0.25f) GUILayout.FlexibleSpace();
                    bool clicked = GUILayout.Button(content, GUILayout.Height(height), GUILayout.ExpandWidth(false));
                    if (align < 0.75f) GUILayout.FlexibleSpace();
                    EditorGUILayout.EndHorizontal();
                    if (clicked) Invoke(method, scope, Array.Empty<object>());
                }
            }

            EndMember(state);
        }

        void DrawButtonWithParameters(InspectorMember m, InspectorScope scope, GUIContent content, float height, ParameterInfo[] parameters)
        {
            var method = m.Method;
            string key = scope.Type?.FullName + "." + method.Name + "/" + scope.Path;
            if (!s_buttonArgs.TryGetValue(key, out var args) || args.Length != parameters.Length)
            {
                args = parameters.Select(p => p.HasDefaultValue && p.DefaultValue != null ? p.DefaultValue : DefaultValue(p.ParameterType)).ToArray();
                s_buttonArgs[key] = args;
            }

            string foldKey = StateKey(scope, "button/" + method.Name);
            bool expanded = SessionState.GetBool(foldKey, (m.Get<ButtonAttribute>()?.Expanded) ?? false);

            EditorGUILayout.BeginVertical(Styles.GroupBox);
            EditorGUILayout.BeginHorizontal();
            var foldRect = GUILayoutUtility.GetRect(14f, height, GUILayout.Width(14f));
            bool next = EditorGUI.Foldout(foldRect, expanded, GUIContent.none, true);
            if (next != expanded) SessionState.SetBool(foldKey, expanded = next);
            bool clicked = GUILayout.Button(content, GUILayout.Height(height), GUILayout.ExpandWidth(true));
            EditorGUILayout.EndHorizontal();

            if (expanded)
            {
                EditorGUI.indentLevel++;
                for (int i = 0; i < parameters.Length; i++)
                    args[i] = DrawValueField(new GUIContent(ObjectNames.NicifyVariableName(parameters[i].Name)), parameters[i].ParameterType, args[i]);
                EditorGUI.indentLevel--;
            }
            EditorGUILayout.EndVertical();

            if (clicked) Invoke(method, scope, (object[])args.Clone());
        }

        static object DefaultValue(Type type)
        {
            if (type == typeof(string)) return "";
            if (type.IsValueType) return Activator.CreateInstance(type);
            return null;
        }

        static GUIContent ButtonContent(string name, SdfIconType icon)
        {
            var texture = IconTexture(icon);
            if (texture != null) return string.IsNullOrEmpty(name) ? new GUIContent(texture) : new GUIContent(" " + name, texture);
            if (string.IsNullOrEmpty(name)) return new GUIContent(IconGlyph(icon));
            return new GUIContent(name);
        }

        static readonly Dictionary<SdfIconType, Texture> s_icons = new Dictionary<SdfIconType, Texture>();

        static Texture IconTexture(SdfIconType icon)
        {
            if (icon == SdfIconType.None) return null;
            if (s_icons.TryGetValue(icon, out var cached)) return cached;
            string name;
            switch (icon)
            {
                case SdfIconType.PlayFill: name = "PlayButton"; break;
                case SdfIconType.PauseFill: name = "PauseButton"; break;
                case SdfIconType.SkipStartFill: name = "Animation.FirstKey"; break;
                case SdfIconType.SkipEndFill: name = "Animation.LastKey"; break;
                case SdfIconType.SkipBackwardFill: name = "Animation.PrevKey"; break;
                case SdfIconType.SkipForwardFill: name = "Animation.NextKey"; break;
                case SdfIconType.ArrowClockwise: name = "Refresh"; break;
                case SdfIconType.Trash: name = "TreeEditor.Trash"; break;
                case SdfIconType.Plus: name = "Toolbar Plus"; break;
                case SdfIconType.Gear: name = "Settings"; break;
                default: name = null; break;
            }
            var texture = name != null ? EditorGUIUtility.FindTexture(name) : null;
            s_icons[icon] = texture;
            return texture;
        }

        static string IconGlyph(SdfIconType icon)
        {
            switch (icon)
            {
                case SdfIconType.PlayFill: return "▶";
                case SdfIconType.StopFill: return "■";
                case SdfIconType.PauseFill: return "❚❚";
                case SdfIconType.SkipStartFill: return "|◀";
                case SdfIconType.SkipEndFill: return "▶|";
                case SdfIconType.SkipBackwardFill: return "◀◀";
                case SdfIconType.SkipForwardFill: return "▶▶";
                case SdfIconType.Dice3Fill:
                case SdfIconType.Dice5Fill: return "⚄";
                default: return "•";
            }
        }

        void Invoke(MethodInfo method, InspectorScope scope, object[] args)
        {
            scope.SerializedObject.ApplyModifiedProperties();
            try
            {
                if (method.IsStatic)
                {
                    method.Invoke(null, args);
                }
                else
                {
                    var instances = scope.AllInstances().ToList();
                    Undo.RecordObjects(scope.Targets, ObjectNames.NicifyVariableName(method.Name));
                    foreach (var pair in instances)
                    {
                        if (pair.Value == null) continue;
                        method.Invoke(pair.Value, args);
                        MarkDirty(pair.Key);
                    }
                }
            }
            catch (TargetInvocationException e)
            {
                if (e.InnerException is ExitGUIException) throw e.InnerException;
                Debug.LogException(e.InnerException ?? e);
            }
            catch (ExitGUIException)
            {
                throw;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            if (scope.SerializedObject.targetObject != null) scope.SerializedObject.Update();
            GUIUtility.ExitGUI();
        }

        void DrawOnInspectorGUI(InspectorMember m, InspectorScope scope)
        {
            var state = BeginMember(m, scope);
            var method = m.Method;
            Call(method, method.IsStatic ? null : scope.Instance, Array.Empty<object>());
            EndMember(state);
        }

        #endregion

        #region Reflected values

        void DrawReflected(InspectorMember m, InspectorScope scope)
        {
            object value;
            try
            {
                var instance = IsStatic(m.Member) ? null : scope.Instance;
                if (instance == null && !IsStatic(m.Member)) return;
                value = InspectorExpression.ReadMember(m.Member, instance);
            }
            catch (Exception e)
            {
                LogOnce($"ShowInInspector '{m.Name}': {e.GetBaseException().Message}");
                return;
            }

            bool writable = m.Member is FieldInfo f ? !f.IsInitOnly && !f.IsLiteral : m.Member is PropertyInfo p && p.GetSetMethod(true) != null;
            var state = BeginMember(m, scope);
            using (new EditorGUI.DisabledScope(!writable))
            {
                EditorGUI.BeginChangeCheck();
                var next = DrawValueField(MakeLabel(m, scope), m.ValueType, value);
                if (EditorGUI.EndChangeCheck() && writable) SetOnAll(m.Member, scope, next, "Change " + m.Name);
            }
            EndMember(state);
        }

        static bool IsStatic(MemberInfo member)
        {
            switch (member)
            {
                case FieldInfo f: return f.IsStatic;
                case PropertyInfo p: return (p.GetGetMethod(true) ?? p.GetSetMethod(true))?.IsStatic ?? false;
                case MethodInfo mi: return mi.IsStatic;
            }
            return false;
        }

        static object DrawValueField(GUIContent label, Type type, object value)
        {
            if (type == typeof(int)) return EditorGUILayout.IntField(label, value is int i ? i : 0);
            if (type == typeof(float)) return EditorGUILayout.FloatField(label, value is float fl ? fl : 0f);
            if (type == typeof(double)) return EditorGUILayout.DoubleField(label, value is double d ? d : 0d);
            if (type == typeof(long)) return EditorGUILayout.LongField(label, value is long l ? l : 0L);
            if (type == typeof(bool)) return EditorGUILayout.Toggle(label, value is bool b && b);
            if (type == typeof(string)) return EditorGUILayout.TextField(label, value as string ?? "");
            if (type == typeof(Vector2)) return EditorGUILayout.Vector2Field(label, value is Vector2 v2 ? v2 : default);
            if (type == typeof(Vector3)) return EditorGUILayout.Vector3Field(label, value is Vector3 v3 ? v3 : default);
            if (type == typeof(Vector4)) return EditorGUILayout.Vector4Field(label, value is Vector4 v4 ? v4 : default);
            if (type == typeof(Vector2Int)) return EditorGUILayout.Vector2IntField(label, value is Vector2Int v2i ? v2i : default);
            if (type == typeof(Vector3Int)) return EditorGUILayout.Vector3IntField(label, value is Vector3Int v3i ? v3i : default);
            if (type == typeof(Color)) return EditorGUILayout.ColorField(label, value is Color c ? c : Color.white);
            if (type == typeof(Rect)) return EditorGUILayout.RectField(label, value is Rect r ? r : default);
            if (type == typeof(Bounds)) return EditorGUILayout.BoundsField(label, value is Bounds bo ? bo : default);
            if (type == typeof(AnimationCurve)) return EditorGUILayout.CurveField(label, value as AnimationCurve ?? new AnimationCurve());
            if (type == typeof(LayerMask)) return (LayerMask)EditorGUILayout.MaskField(label, value is LayerMask lm ? lm.value : 0, UnityEditorInternal.InternalEditorUtility.layers);
            if (type.IsEnum)
            {
                var e = (Enum)(value ?? Activator.CreateInstance(type));
                return type.IsDefined(typeof(FlagsAttribute), false) ? EditorGUILayout.EnumFlagsField(label, e) : EditorGUILayout.EnumPopup(label, e);
            }
            if (typeof(Object).IsAssignableFrom(type)) return EditorGUILayout.ObjectField(label, value as Object, type, true);
            EditorGUILayout.LabelField(label, new GUIContent(value?.ToString() ?? "Null"));
            return value;
        }

        void SetOnAll(MemberInfo member, InspectorScope scope, object value, string undoName)
        {
            scope.SerializedObject.ApplyModifiedProperties();
            Undo.RecordObjects(scope.Targets, undoName);
            foreach (var pair in scope.AllInstances())
            {
                var instance = IsStatic(member) ? null : pair.Value;
                if (instance == null && !IsStatic(member)) continue;
                try { InspectorExpression.WriteMember(member, instance, value); }
                catch (Exception e) { Debug.LogException(e); }
                MarkDirty(pair.Key);
            }
            scope.SerializedObject.Update();
        }

        void RunAction(string action, InspectorScope scope)
        {
            scope.SerializedObject.ApplyModifiedProperties();
            Undo.RecordObjects(scope.Targets, action);
            foreach (var pair in scope.AllInstances().ToList())
            {
                if (pair.Value == null) continue;
                try
                {
                    if (action.StartsWith("@")) InspectorExpression.Evaluate(action.Substring(1), pair.Value, pair.Value.GetType());
                    else
                    {
                        var member = InspectorExpression.FindMember(pair.Value.GetType(), action);
                        if (member is MethodInfo method) method.Invoke(method.IsStatic ? null : pair.Value, Array.Empty<object>());
                        else LogOnce($"InlineButton action '{action}' not found");
                    }
                }
                catch (Exception e)
                {
                    Debug.LogException(e.GetBaseException());
                }
                MarkDirty(pair.Key);
            }
            scope.SerializedObject.Update();
            GUIUtility.ExitGUI();
        }

        static void MarkDirty(Object target)
        {
            if (target == null) return;
            EditorUtility.SetDirty(target);
            if (PrefabUtility.IsPartOfPrefabInstance(target)) PrefabUtility.RecordPrefabInstancePropertyModifications(target);
        }

        #endregion

        #region Conditions

        bool IsVisible(InspectorMember m, InspectorScope scope)
        {
            foreach (var a in m.GetAll<ShowIfAttribute>())
                if (!Condition(a.Condition, a.HasValue, a.Value, scope)) return false;
            foreach (var a in m.GetAll<HideIfAttribute>())
                if (Condition(a.Condition, a.HasValue, a.Value, scope)) return false;
            return true;
        }

        bool IsEnabled(InspectorMember m, InspectorScope scope)
        {
            if (m.Has<ReadOnlyAttribute>()) return false;
            foreach (var a in m.GetAll<EnableIfAttribute>())
                if (!Condition(a.Condition, a.HasValue, a.Value, scope)) return false;
            foreach (var a in m.GetAll<DisableIfAttribute>())
                if (Condition(a.Condition, a.HasValue, a.Value, scope)) return false;
            return true;
        }

        bool Condition(string condition, bool hasValue, object expected, InspectorScope scope)
        {
            try
            {
                var value = InspectorExpression.GetMember(condition, scope.Instance, scope.Type);
                return hasValue ? InspectorExpression.AreEqual(value, expected) : InspectorExpression.IsTrue(value);
            }
            catch (Exception e)
            {
                LogOnce($"Condition '{condition}' on {scope.Type?.Name}: {e.GetBaseException().Message}");
                return true;
            }
        }

        string ResolveText(string text, InspectorScope scope)
        {
            if (string.IsNullOrEmpty(text) || (text[0] != '@' && text[0] != '$')) return text;
            try
            {
                var value = InspectorExpression.GetMember(text.Substring(1), scope.Instance, scope.Type);
                return value?.ToString() ?? "";
            }
            catch (Exception e)
            {
                LogOnce($"Text '{text}' on {scope.Type?.Name}: {e.GetBaseException().Message}");
                return text;
            }
        }

        Color ResolveColor(GUIColorAttribute attr, InspectorScope scope, Color fallback)
        {
            if (attr.GetColor == null) return new Color(attr.R, attr.G, attr.B, attr.A);
            try
            {
                var value = InspectorExpression.GetMember(attr.GetColor, scope.Instance, scope.Type);
                return value is Color c ? c : fallback;
            }
            catch (Exception e)
            {
                LogOnce($"GUIColor '{attr.GetColor}' on {scope.Type?.Name}: {e.GetBaseException().Message}");
                return fallback;
            }
        }

        void Clamp(InspectorMember m, SerializedProperty prop, InspectorScope scope)
        {
            var minAttr = m.Get<MinValueAttribute>();
            var maxAttr = m.Get<MaxValueAttribute>();
            if ((minAttr == null && maxAttr == null) || prop.hasMultipleDifferentValues) return;

            double min = double.NegativeInfinity, max = double.PositiveInfinity;
            if (minAttr != null) min = minAttr.Expression != null ? ToDouble(InspectorExpression.GetMember(minAttr.Expression, scope.Instance, scope.Type), min) : minAttr.MinValue;
            if (maxAttr != null) max = maxAttr.Expression != null ? ToDouble(InspectorExpression.GetMember(maxAttr.Expression, scope.Instance, scope.Type), max) : maxAttr.MaxValue;

            switch (prop.propertyType)
            {
                case SerializedPropertyType.Integer:
                {
                    long v = prop.longValue;
                    long c = (long)Math.Min(Math.Max(v, min), max);
                    if (c != v) prop.longValue = c;
                    break;
                }
                case SerializedPropertyType.Float:
                {
                    double v = prop.doubleValue;
                    double c = Math.Min(Math.Max(v, min), max);
                    if (c != v) prop.doubleValue = c;
                    break;
                }
                case SerializedPropertyType.Vector2:
                {
                    var v = prop.vector2Value;
                    var c = new Vector2(ClampF(v.x, min, max), ClampF(v.y, min, max));
                    if (c != v) prop.vector2Value = c;
                    break;
                }
                case SerializedPropertyType.Vector3:
                {
                    var v = prop.vector3Value;
                    var c = new Vector3(ClampF(v.x, min, max), ClampF(v.y, min, max), ClampF(v.z, min, max));
                    if (c != v) prop.vector3Value = c;
                    break;
                }
                case SerializedPropertyType.Vector2Int:
                {
                    var v = prop.vector2IntValue;
                    var c = new Vector2Int((int)ClampF(v.x, min, max), (int)ClampF(v.y, min, max));
                    if (c != v) prop.vector2IntValue = c;
                    break;
                }
            }
        }

        static float ClampF(float v, double min, double max) => (float)Math.Min(Math.Max(v, min), max);

        static double ToDouble(object value, double fallback)
        {
            try { return value == null ? fallback : Convert.ToDouble(value); }
            catch { return fallback; }
        }

        void Validate(InspectorMember m, InspectorScope scope)
        {
            foreach (var attr in m.GetAll<ValidateInputAttribute>())
            {
                string message = attr.DefaultMessage;
                bool ok = true;
                try
                {
                    if (attr.Condition.StartsWith("@"))
                    {
                        ok = InspectorExpression.IsTrue(InspectorExpression.Evaluate(attr.Condition.Substring(1), scope.Instance, scope.Type));
                    }
                    else if (InspectorExpression.FindMember(scope.Type, attr.Condition) is MethodInfo method)
                    {
                        object value = scope.Instance != null ? InspectorExpression.ReadMember(m.Member, scope.Instance) : null;
                        var ps = method.GetParameters();
                        var args = new object[ps.Length];
                        if (ps.Length > 0) args[0] = value;
                        if (ps.Length > 1) args[1] = message;
                        if (ps.Length > 2) args[2] = attr.MessageType;
                        ok = InspectorExpression.IsTrue(Call(method, scope.Instance, args));
                        if (ps.Length > 1 && args[1] is string custom && !string.IsNullOrEmpty(custom)) message = custom;
                    }
                }
                catch (Exception e)
                {
                    LogOnce($"ValidateInput '{attr.Condition}': {e.GetBaseException().Message}");
                }
                if (!ok) EditorGUILayout.HelpBox(message ?? "Invalid value", ToMessageType(attr.MessageType));
            }
        }

        static MessageType ToMessageType(InfoMessageType type)
        {
            switch (type)
            {
                case InfoMessageType.Info: return MessageType.Info;
                case InfoMessageType.Warning: return MessageType.Warning;
                case InfoMessageType.Error: return MessageType.Error;
                default: return MessageType.None;
            }
        }

        #endregion

        #region Helpers

        static object Call(MethodInfo method, object instance, object[] args)
        {
            try
            {
                return method.Invoke(method.IsStatic ? null : instance, args);
            }
            catch (TargetInvocationException e)
            {
                if (e.InnerException is ExitGUIException) throw e.InnerException;
                Debug.LogException(e.InnerException ?? e);
                return null;
            }
        }

        static object GetPropertyValue(SerializedProperty prop, Type type)
        {
            switch (prop.propertyType)
            {
                case SerializedPropertyType.String: return prop.stringValue;
                case SerializedPropertyType.Integer: return prop.intValue;
                case SerializedPropertyType.Float: return prop.floatValue;
                case SerializedPropertyType.Boolean: return prop.boolValue;
                case SerializedPropertyType.Enum: return type != null && type.IsEnum ? Enum.ToObject(type, prop.intValue) : (object)prop.intValue;
                case SerializedPropertyType.ObjectReference: return prop.objectReferenceValue;
                case SerializedPropertyType.Color: return prop.colorValue;
                case SerializedPropertyType.Vector2: return prop.vector2Value;
                case SerializedPropertyType.Vector3: return prop.vector3Value;
                default: return null;
            }
        }

        static void SetPropertyValue(SerializedObject so, string path, object value)
        {
            so.Update();
            var p = so.FindProperty(path);
            if (p == null) return;
            switch (p.propertyType)
            {
                case SerializedPropertyType.String: p.stringValue = value?.ToString() ?? ""; break;
                case SerializedPropertyType.Integer: p.intValue = Convert.ToInt32(value); break;
                case SerializedPropertyType.Float: p.floatValue = Convert.ToSingle(value); break;
                case SerializedPropertyType.Boolean: p.boolValue = Convert.ToBoolean(value); break;
                case SerializedPropertyType.Enum: p.intValue = Convert.ToInt32(value); break;
                case SerializedPropertyType.ObjectReference: p.objectReferenceValue = value as Object; break;
                case SerializedPropertyType.Color: if (value is Color c) p.colorValue = c; break;
                case SerializedPropertyType.Vector2: if (value is Vector2 v2) p.vector2Value = v2; break;
                case SerializedPropertyType.Vector3: if (value is Vector3 v3) p.vector3Value = v3; break;
            }
            so.ApplyModifiedProperties();
        }

        static string StateKey(InspectorScope scope, string suffix) => "Tidz.Inspector/" + scope.Targets[0].GetType().FullName + "/" + scope.Path + "/" + suffix;

        static void LogOnce(string message)
        {
            if (s_loggedErrors.Add(message)) Debug.LogWarning("[Tidz.Inspector] " + message);
        }

        #endregion
    }
}
