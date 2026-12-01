using System;
using System.Diagnostics;

namespace Tidz.Inspector
{
    public enum ObjectFieldAlignment { Left, Center, Right }

    public enum InfoMessageType { None, Info, Warning, Error }

    public enum SdfIconType
    {
        None,
        PlayFill,
        StopFill,
        PauseFill,
        SkipStartFill,
        SkipEndFill,
        SkipBackwardFill,
        SkipForwardFill,
        Dice3Fill,
        Dice5Fill,
        ArrowClockwise,
        Trash,
        Plus,
        Gear,
    }

    [Conditional("UNITY_EDITOR")]
    public abstract class InspectorGroupAttribute : Attribute
    {
        public string GroupID { get; private set; }
        public string GroupName { get; set; }
        public float Order { get; set; }

        protected InspectorGroupAttribute(string groupId, float order)
        {
            GroupID = string.IsNullOrEmpty(groupId) ? "_Default" : groupId.Trim('/');
            int slash = GroupID.LastIndexOf('/');
            GroupName = slash >= 0 ? GroupID.Substring(slash + 1) : GroupID;
            Order = order;
        }
    }

    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public class FoldoutGroupAttribute : InspectorGroupAttribute
    {
        bool _expanded;
        public bool HasDefinedExpanded { get; private set; }

        public bool Expanded
        {
            get => _expanded;
            set { _expanded = value; HasDefinedExpanded = true; }
        }

        public FoldoutGroupAttribute(string groupName, float order = 0f) : base(groupName, order) { }

        public FoldoutGroupAttribute(string groupName, bool expanded, float order = 0f) : base(groupName, order)
        {
            Expanded = expanded;
        }
    }

    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public class BoxGroupAttribute : InspectorGroupAttribute
    {
        public bool ShowLabel { get; set; }
        public bool CenterLabel { get; set; }

        public BoxGroupAttribute(string group = "_DefaultBoxGroup", bool showLabel = true, bool centerLabel = false, float order = 0f)
            : base(group, order)
        {
            ShowLabel = showLabel;
            CenterLabel = centerLabel;
        }
    }

    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public class HorizontalGroupAttribute : InspectorGroupAttribute
    {
        public float Width { get; set; }
        public float MarginLeft { get; set; }
        public float MarginRight { get; set; }
        public float PaddingLeft { get; set; }
        public float PaddingRight { get; set; }
        public float MinWidth { get; set; }
        public float MaxWidth { get; set; }
        public string Title { get; set; }
        public float LabelWidth { get; set; }

        public HorizontalGroupAttribute(string group, float width = 0f, int marginLeft = 0, int marginRight = 0, float order = 0f)
            : base(group, order)
        {
            Width = width;
            MarginLeft = marginLeft;
            MarginRight = marginRight;
        }

        public HorizontalGroupAttribute(float width = 0f, int marginLeft = 0, int marginRight = 0, float order = 0f)
            : this("_DefaultHorizontalGroup", width, marginLeft, marginRight, order) { }
    }

    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public class VerticalGroupAttribute : InspectorGroupAttribute
    {
        public float PaddingTop { get; set; }
        public float PaddingBottom { get; set; }

        public VerticalGroupAttribute(string groupId, float order = 0f) : base(groupId, order) { }

        public VerticalGroupAttribute(float order = 0f) : this("_DefaultVerticalGroup", order) { }
    }

    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public class ButtonGroupAttribute : InspectorGroupAttribute
    {
        public int ButtonHeight { get; set; }

        public ButtonGroupAttribute(string group = "_DefaultGroup", float order = 0f) : base(group, order) { }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class TitleAttribute : Attribute
    {
        public string Title { get; private set; }
        public string Subtitle { get; private set; }
        public bool Bold { get; private set; }
        public bool HorizontalLine { get; private set; }

        public TitleAttribute(string title, string subtitle = null, bool horizontalLine = true, bool bold = true)
        {
            Title = title ?? "";
            Subtitle = subtitle;
            HorizontalLine = horizontalLine;
            Bold = bold;
        }
    }

    [Conditional("UNITY_EDITOR")]
    public abstract class InspectorConditionAttribute : Attribute
    {
        public string Condition { get; private set; }
        public object Value { get; private set; }
        public bool HasValue { get; private set; }
        public bool Animate { get; set; }

        protected InspectorConditionAttribute(string condition, bool animate)
        {
            Condition = condition;
            Animate = animate;
        }

        protected InspectorConditionAttribute(string condition, object optionalValue, bool animate)
        {
            Condition = condition;
            Value = optionalValue;
            HasValue = true;
            Animate = animate;
        }
    }

    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public class ShowIfAttribute : InspectorConditionAttribute
    {
        public ShowIfAttribute(string condition, bool animate = true) : base(condition, animate) { }
        public ShowIfAttribute(string condition, object optionalValue, bool animate = true) : base(condition, optionalValue, animate) { }
    }

    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public class HideIfAttribute : InspectorConditionAttribute
    {
        public HideIfAttribute(string condition, bool animate = true) : base(condition, animate) { }
        public HideIfAttribute(string condition, object optionalValue, bool animate = true) : base(condition, optionalValue, animate) { }
    }

    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public class EnableIfAttribute : InspectorConditionAttribute
    {
        public EnableIfAttribute(string condition) : base(condition, false) { }
        public EnableIfAttribute(string condition, object optionalValue) : base(condition, optionalValue, false) { }
    }

    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public class DisableIfAttribute : InspectorConditionAttribute
    {
        public DisableIfAttribute(string condition) : base(condition, false) { }
        public DisableIfAttribute(string condition, object optionalValue) : base(condition, optionalValue, false) { }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class ReadOnlyAttribute : Attribute { }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class HideLabelAttribute : Attribute { }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class InlinePropertyAttribute : Attribute
    {
        public int LabelWidth { get; set; }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
    public class ShowInInspectorAttribute : Attribute { }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class AssetsOnlyAttribute : Attribute { }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class ToggleLeftAttribute : Attribute { }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class EnumToggleButtonsAttribute : Attribute { }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public class OnInspectorGUIAttribute : Attribute { }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class LabelTextAttribute : Attribute
    {
        public string Text { get; private set; }

        public LabelTextAttribute(string text)
        {
            Text = text;
        }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class LabelWidthAttribute : Attribute
    {
        public float Width { get; private set; }

        public LabelWidthAttribute(float width)
        {
            Width = width;
        }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class MinValueAttribute : Attribute
    {
        public double MinValue { get; private set; }
        public string Expression { get; private set; }

        public MinValueAttribute(double minValue)
        {
            MinValue = minValue;
        }

        public MinValueAttribute(string expression)
        {
            Expression = expression;
        }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class MaxValueAttribute : Attribute
    {
        public double MaxValue { get; private set; }
        public string Expression { get; private set; }

        public MaxValueAttribute(double maxValue)
        {
            MaxValue = maxValue;
        }

        public MaxValueAttribute(string expression)
        {
            Expression = expression;
        }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class PreviewFieldAttribute : Attribute
    {
        public float Height { get; set; }
        public ObjectFieldAlignment Alignment { get; set; }

        public PreviewFieldAttribute()
        {
            Height = 0f;
            Alignment = ObjectFieldAlignment.Right;
        }

        public PreviewFieldAttribute(float height)
        {
            Height = height;
            Alignment = ObjectFieldAlignment.Right;
        }

        public PreviewFieldAttribute(float height, ObjectFieldAlignment alignment)
        {
            Height = height;
            Alignment = alignment;
        }

        public PreviewFieldAttribute(ObjectFieldAlignment alignment)
        {
            Height = 0f;
            Alignment = alignment;
        }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class GUIColorAttribute : Attribute
    {
        public float R { get; private set; }
        public float G { get; private set; }
        public float B { get; private set; }
        public float A { get; private set; }
        public string GetColor { get; private set; }

        public GUIColorAttribute(float r, float g, float b, float a = 1f)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }

        public GUIColorAttribute(string getColor)
        {
            GetColor = getColor;
        }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class ValueDropdownAttribute : Attribute
    {
        public string ValuesGetter { get; private set; }

        public ValueDropdownAttribute(string valuesGetter)
        {
            ValuesGetter = valuesGetter;
        }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class MinMaxSliderAttribute : Attribute
    {
        public float MinValue { get; private set; }
        public float MaxValue { get; private set; }
        public bool ShowFields { get; set; }

        public MinMaxSliderAttribute(float minValue, float maxValue, bool showFields = false)
        {
            MinValue = minValue;
            MaxValue = maxValue;
            ShowFields = showFields;
        }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class PropertyOrderAttribute : Attribute
    {
        public float Order { get; private set; }

        public PropertyOrderAttribute(float order)
        {
            Order = order;
        }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class SuffixLabelAttribute : Attribute
    {
        public string Label { get; private set; }
        public bool Overlay { get; set; }

        public SuffixLabelAttribute(string label, bool overlay = false)
        {
            Label = label;
            Overlay = overlay;
        }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public class InlineButtonAttribute : Attribute
    {
        public string Action { get; private set; }
        public string Label { get; set; }
        public string ShowIf { get; set; }

        public InlineButtonAttribute(string action, string label = null)
        {
            Action = action;
            Label = label;
        }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public class ButtonAttribute : Attribute
    {
        public string Name { get; set; }
        public int ButtonHeight { get; set; }
        public SdfIconType Icon { get; set; }
        public bool Stretch { get; set; } = true;
        public float ButtonAlignment { get; set; } = 0.5f;
        public bool Expanded { get; set; }

        public ButtonAttribute() { }

        public ButtonAttribute(string name)
        {
            Name = name;
        }

        public ButtonAttribute(string name, int buttonSize)
        {
            Name = name;
            ButtonHeight = buttonSize;
        }

        public ButtonAttribute(int buttonSize)
        {
            ButtonHeight = buttonSize;
        }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
    public class ListDrawerSettingsAttribute : Attribute
    {
        bool _expanded;
        public bool HasDefinedExpanded { get; private set; }

        public bool Expanded
        {
            get => _expanded;
            set { _expanded = value; HasDefinedExpanded = true; }
        }

        public bool ShowIndexLabels { get; set; }
        public bool HideAddButton { get; set; }
        public bool HideRemoveButton { get; set; }
        public bool DraggableItems { get; set; } = true;
        public bool AddCopiesLastElement { get; set; }
        public bool IsReadOnly { get; set; }
        public string ListElementLabelName { get; set; }
        public string OnBeginListElementGUI { get; set; }
        public string OnEndListElementGUI { get; set; }
        public int NumberOfItemsPerPage { get; set; }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class CustomValueDrawerAttribute : Attribute
    {
        public string Action { get; private set; }

        public CustomValueDrawerAttribute(string action)
        {
            Action = action;
        }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public class ValidateInputAttribute : Attribute
    {
        public string Condition { get; private set; }
        public string DefaultMessage { get; private set; }
        public InfoMessageType MessageType { get; private set; }

        public ValidateInputAttribute(string condition, string defaultMessage = null, InfoMessageType messageType = InfoMessageType.Error)
        {
            Condition = condition;
            DefaultMessage = defaultMessage;
            MessageType = messageType;
        }
    }

    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public class InfoBoxAttribute : Attribute
    {
        public string Message { get; private set; }
        public InfoMessageType InfoMessageType { get; private set; }
        public string VisibleIf { get; set; }

        public InfoBoxAttribute(string message, InfoMessageType infoMessageType = InfoMessageType.Info, string visibleIfMemberName = null)
        {
            Message = message;
            InfoMessageType = infoMessageType;
            VisibleIf = visibleIfMemberName;
        }
    }
}
