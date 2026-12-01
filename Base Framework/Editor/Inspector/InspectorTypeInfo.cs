using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Tidz.Inspector;
using UnityEngine;

namespace Tidz.Editors
{
    public enum InspectorMemberKind { SerializedField, ShowInInspector, Method }

    public sealed class InspectorMember
    {
        public MemberInfo Member;
        public InspectorMemberKind Kind;
        public Type ValueType;
        public Attribute[] Attributes;
        public float Order;
        public int DeclarationIndex;

        public string Name => Member.Name;
        public MethodInfo Method => Member as MethodInfo;
        public FieldInfo Field => Member as FieldInfo;

        public T Get<T>() where T : Attribute
        {
            for (int i = 0; i < Attributes.Length; i++)
                if (Attributes[i] is T t) return t;
            return null;
        }

        public IEnumerable<T> GetAll<T>() where T : Attribute
        {
            for (int i = 0; i < Attributes.Length; i++)
                if (Attributes[i] is T t) yield return t;
        }

        public bool Has<T>() where T : Attribute => Get<T>() != null;
    }

    public sealed class InspectorGroup
    {
        public string Path;
        public string Label;
        public InspectorGroupAttribute Attribute;
        public readonly List<object> Children = new List<object>();
        public float Order;
    }

    public sealed class InspectorTypeInfo
    {
        const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        static readonly Dictionary<Type, InspectorTypeInfo> s_cache = new Dictionary<Type, InspectorTypeInfo>();
        static readonly HashSet<Type> s_building = new HashSet<Type>();

        public readonly Type Type;
        public readonly List<InspectorMember> Members = new List<InspectorMember>();
        public readonly InspectorGroup Root = new InspectorGroup { Path = "" };
        public bool UsesTidz { get; private set; }

        InspectorTypeInfo(Type type)
        {
            Type = type;
        }

        public static InspectorTypeInfo Get(Type type)
        {
            if (type == null) return null;
            if (s_cache.TryGetValue(type, out var info)) return info;
            info = new InspectorTypeInfo(type);
            s_cache[type] = info;
            s_building.Add(type);
            try { info.Build(); }
            finally { s_building.Remove(type); }
            return info;
        }

        public static bool TypeUsesTidz(Type type)
        {
            if (type == null || type.IsPrimitive || type == typeof(string) || type.IsEnum) return false;
            if (typeof(UnityEngine.Object).IsAssignableFrom(type)) return false;
            if (type.Namespace != null && (type.Namespace.StartsWith("UnityEngine") || type.Namespace.StartsWith("System"))) return false;
            if (s_building.Contains(type)) return false;
            return Get(type).UsesTidz;
        }

        public static Type GetElementType(Type listType)
        {
            if (listType == null) return null;
            if (listType.IsArray) return listType.GetElementType();
            if (listType.IsGenericType && typeof(IList).IsAssignableFrom(listType)) return listType.GetGenericArguments()[0];
            return null;
        }

        static bool IsTidzAttribute(Attribute a) => a.GetType().Namespace == "Tidz.Inspector";

        void Build()
        {
            var chain = new List<Type>();
            for (var t = Type; t != null && t != typeof(object) && t != typeof(MonoBehaviour) && t != typeof(ScriptableObject)
                            && t != typeof(Behaviour) && t != typeof(Component) && t != typeof(UnityEngine.Object); t = t.BaseType)
                chain.Insert(0, t);

            int depth = 0;
            foreach (var t in chain)
            {
                foreach (var f in t.GetFields(Declared).OrderBy(f => f.MetadataToken))
                {
                    if (f.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false) && !f.IsDefined(typeof(SerializeField), false)) continue;
                    var attrs = f.GetCustomAttributes(true).OfType<Attribute>().ToArray();
                    bool serialized = !f.IsStatic && !f.IsNotSerialized && !f.IsInitOnly && !f.IsLiteral
                                      && (f.IsPublic || f.IsDefined(typeof(SerializeField), true) || f.IsDefined(typeof(SerializeReference), true));
                    bool show = attrs.OfType<ShowInInspectorAttribute>().Any();
                    if (!serialized && !show) continue;
                    if (f.IsDefined(typeof(HideInInspector), true) && !show)
                    {
                        Members.Add(new InspectorMember { Member = f, Kind = InspectorMemberKind.SerializedField, ValueType = f.FieldType, Attributes = attrs, DeclarationIndex = -1 });
                        continue;
                    }
                    Members.Add(new InspectorMember
                    {
                        Member = f,
                        Kind = serialized ? InspectorMemberKind.SerializedField : InspectorMemberKind.ShowInInspector,
                        ValueType = f.FieldType,
                        Attributes = attrs,
                        DeclarationIndex = depth * 100000 + Members.Count,
                    });
                }
                depth++;
            }

            depth = 0;
            foreach (var t in chain)
            {
                foreach (var p in t.GetProperties(Declared).OrderBy(p => p.MetadataToken))
                {
                    if (!p.IsDefined(typeof(ShowInInspectorAttribute), true) || p.GetIndexParameters().Length > 0) continue;
                    Members.Add(new InspectorMember
                    {
                        Member = p,
                        Kind = InspectorMemberKind.ShowInInspector,
                        ValueType = p.PropertyType,
                        Attributes = p.GetCustomAttributes(true).OfType<Attribute>().ToArray(),
                        DeclarationIndex = 10000000 + depth * 100000 + Members.Count,
                    });
                }
                depth++;
            }

            depth = 0;
            foreach (var t in chain)
            {
                foreach (var m in t.GetMethods(Declared).OrderBy(m => m.MetadataToken))
                {
                    if (!m.IsDefined(typeof(ButtonAttribute), true) && !m.IsDefined(typeof(OnInspectorGUIAttribute), true)) continue;
                    Members.Add(new InspectorMember
                    {
                        Member = m,
                        Kind = InspectorMemberKind.Method,
                        ValueType = m.ReturnType,
                        Attributes = m.GetCustomAttributes(true).OfType<Attribute>().ToArray(),
                        DeclarationIndex = 20000000 + depth * 100000 + Members.Count,
                    });
                }
                depth++;
            }

            foreach (var m in Members)
                m.Order = m.Get<PropertyOrderAttribute>()?.Order ?? 0f;

            UsesTidz = Members.Any(m => m.Attributes.Any(IsTidzAttribute) || m.Attributes.Any(a => a is SerializeReference));
            if (!UsesTidz)
            {
                foreach (var m in Members)
                {
                    if (m.Kind != InspectorMemberKind.SerializedField || m.DeclarationIndex < 0) continue;
                    var vt = GetElementType(m.ValueType) ?? m.ValueType;
                    if (TypeUsesTidz(vt)) { UsesTidz = true; break; }
                }
            }

            _declaredGroups = new HashSet<string>(Members.SelectMany(m => m.GetAll<InspectorGroupAttribute>()).Select(g => g.GroupID));

            foreach (var m in Members.Where(m => m.DeclarationIndex >= 0).OrderBy(m => m.DeclarationIndex))
            {
                var groups = m.GetAll<InspectorGroupAttribute>().ToList();
                InspectorGroup target = Root;
                if (groups.Count > 0)
                {
                    foreach (var g in groups) EnsureGroup(g.GroupID, g);
                    var deepest = groups.OrderByDescending(g => SplitPath(g.GroupID).Count).First();
                    target = EnsureGroup(deepest.GroupID, deepest);
                }
                target.Children.Add(m);
            }

            SortGroup(Root);
        }

        HashSet<string> _declaredGroups = new HashSet<string>();

        List<string> SplitPath(string path)
        {
            var raw = path.Split('/');
            var parts = new List<string>();
            string prefix = "";
            string segment = "";
            for (int i = 0; i < raw.Length; i++)
            {
                prefix = i == 0 ? raw[0] : prefix + "/" + raw[i];
                segment = segment.Length == 0 ? raw[i] : segment + "/" + raw[i];
                if (i == raw.Length - 1 || _declaredGroups.Contains(prefix))
                {
                    parts.Add(segment);
                    segment = "";
                }
            }
            return parts;
        }

        InspectorGroup EnsureGroup(string path, InspectorGroupAttribute attr)
        {
            var parts = SplitPath(path);
            var node = Root;
            string current = "";
            for (int i = 0; i < parts.Count; i++)
            {
                current = i == 0 ? parts[0] : current + "/" + parts[i];
                InspectorGroup child = null;
                foreach (var c in node.Children)
                    if (c is InspectorGroup g && g.Path == current) { child = g; break; }
                if (child == null)
                {
                    child = new InspectorGroup { Path = current, Label = parts[i] };
                    node.Children.Add(child);
                }
                if (i == parts.Count - 1 && attr != null)
                {
                    if (child.Attribute == null)
                    {
                        child.Attribute = attr;
                        child.Order = attr.Order;
                    }
                    else if (child.Order == 0f && attr.Order != 0f)
                    {
                        child.Order = attr.Order;
                    }
                    int slash = attr.GroupID.LastIndexOf('/');
                    string defaultName = slash >= 0 ? attr.GroupID.Substring(slash + 1) : attr.GroupID;
                    if (!string.IsNullOrEmpty(attr.GroupName) && attr.GroupName != defaultName) child.Label = attr.GroupName;
                }
                node = child;
            }
            return node;
        }

        static float OrderOf(object item) => item is InspectorMember m ? m.Order : ((InspectorGroup)item).Order;

        static void SortGroup(InspectorGroup group)
        {
            var sorted = group.Children.Select((c, i) => (c, i)).OrderBy(x => OrderOf(x.c)).ThenBy(x => x.i).Select(x => x.c).ToList();
            group.Children.Clear();
            group.Children.AddRange(sorted);
            foreach (var c in group.Children)
                if (c is InspectorGroup g) SortGroup(g);
        }
    }
}
