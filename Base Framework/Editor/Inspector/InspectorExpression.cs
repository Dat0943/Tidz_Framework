using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Tidz.Editors
{
    public static class InspectorExpression
    {
        const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

        static readonly Dictionary<string, Node> s_cache = new Dictionary<string, Node>();
        static Dictionary<string, Type> s_typesByFullName;
        static Dictionary<string, List<Type>> s_typesByName;

        public static object Evaluate(string expression, object target, Type contextType)
        {
            if (string.IsNullOrEmpty(expression)) return null;
            if (contextType == null) contextType = target?.GetType();
            string key = contextType?.AssemblyQualifiedName + "|" + expression;
            if (!s_cache.TryGetValue(key, out var node))
            {
                node = new Parser(expression, contextType).ParseRoot();
                s_cache[key] = node;
            }
            return node.Eval(target);
        }

        public static object GetMember(string expressionOrMember, object target, Type contextType)
        {
            if (string.IsNullOrEmpty(expressionOrMember)) return null;
            string expr = expressionOrMember.StartsWith("@") ? expressionOrMember.Substring(1) : expressionOrMember;
            return Evaluate(expr, target, contextType);
        }

        public static bool IsTrue(object value)
        {
            switch (value)
            {
                case null: return false;
                case bool b: return b;
                case UnityEngine.Object o: return o != null;
                case string s: return !string.IsNullOrEmpty(s);
            }
            if (IsNumeric(value)) return Convert.ToDouble(value, CultureInfo.InvariantCulture) != 0;
            return true;
        }

        public static bool AreEqual(object a, object b)
        {
            if (a is UnityEngine.Object ua && b == null) return ua == null;
            if (b is UnityEngine.Object ub && a == null) return ub == null;
            if (a == null || b == null) return a == null && b == null;
            if (a.GetType().IsEnum && b.GetType().IsEnum && a.GetType() == b.GetType()) return a.Equals(b);
            if ((IsNumeric(a) || a.GetType().IsEnum) && (IsNumeric(b) || b.GetType().IsEnum))
                return Convert.ToDouble(a, CultureInfo.InvariantCulture) == Convert.ToDouble(b, CultureInfo.InvariantCulture);
            return a.Equals(b);
        }

        static bool IsNumeric(object v) =>
            v is int || v is float || v is double || v is long || v is short || v is byte || v is uint || v is ulong || v is ushort || v is sbyte || v is decimal;

        public static Type FindType(string name, Type contextType)
        {
            BuildTypeCache();
            for (var t = contextType; t != null; t = t.DeclaringType)
                if (s_typesByFullName.TryGetValue(t.FullName.Replace('+', '.') + "." + name, out var nested)) return nested;
            for (var t = contextType?.BaseType; t != null; t = t.BaseType)
                if (s_typesByFullName.TryGetValue(t.FullName.Replace('+', '.') + "." + name, out var nestedBase)) return nestedBase;
            if (contextType != null && !string.IsNullOrEmpty(contextType.Namespace))
            {
                string ns = contextType.Namespace;
                while (!string.IsNullOrEmpty(ns))
                {
                    if (s_typesByFullName.TryGetValue(ns + "." + name, out var inNs)) return inNs;
                    int dot = ns.LastIndexOf('.');
                    ns = dot > 0 ? ns.Substring(0, dot) : null;
                }
            }
            if (s_typesByFullName.TryGetValue(name, out var full)) return full;
            if (s_typesByFullName.TryGetValue("UnityEngine." + name, out var unity)) return unity;
            if (s_typesByFullName.TryGetValue("System." + name, out var sys)) return sys;
            if (!name.Contains('.') && s_typesByName.TryGetValue(name, out var list) && list.Count > 0) return list[0];
            return null;
        }

        static void BuildTypeCache()
        {
            if (s_typesByFullName != null) return;
            s_typesByFullName = new Dictionary<string, Type>();
            s_typesByName = new Dictionary<string, List<Type>>();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                catch { continue; }
                foreach (var t in types)
                {
                    if (t.FullName == null) continue;
                    string full = t.FullName.Replace('+', '.');
                    if (!s_typesByFullName.ContainsKey(full)) s_typesByFullName[full] = t;
                    if (!s_typesByName.TryGetValue(t.Name, out var list)) s_typesByName[t.Name] = list = new List<Type>();
                    list.Add(t);
                }
            }
        }

        public static MemberInfo FindMember(Type type, string name)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                var members = t.GetMember(name, AnyMember | BindingFlags.DeclaredOnly);
                if (members.Length > 0) return members[0];
            }
            return null;
        }

        public static object ReadMember(MemberInfo member, object instance, object[] args = null)
        {
            switch (member)
            {
                case Type nested: return nested;
                case FieldInfo f: return f.GetValue(f.IsStatic ? null : instance);
                case PropertyInfo p: return p.GetValue(p.GetGetMethod(true)?.IsStatic == true ? null : instance);
                case MethodInfo m:
                    var ps = m.GetParameters();
                    var callArgs = new object[ps.Length];
                    for (int i = 0; i < ps.Length; i++)
                        callArgs[i] = args != null && i < args.Length ? ConvertTo(args[i], ps[i].ParameterType) : (ps[i].HasDefaultValue ? ps[i].DefaultValue : null);
                    return m.Invoke(m.IsStatic ? null : instance, callArgs);
            }
            return null;
        }

        public static void WriteMember(MemberInfo member, object instance, object value)
        {
            switch (member)
            {
                case FieldInfo f: f.SetValue(f.IsStatic ? null : instance, ConvertTo(value, f.FieldType)); break;
                case PropertyInfo p: p.SetValue(p.GetSetMethod(true)?.IsStatic == true ? null : instance, ConvertTo(value, p.PropertyType)); break;
            }
        }

        public static object ConvertTo(object value, Type type)
        {
            if (value == null || type == null) return value;
            if (type.IsInstanceOfType(value)) return value;
            if (type.IsEnum) return Enum.ToObject(type, Convert.ToInt64(value, CultureInfo.InvariantCulture));
            try { return Convert.ChangeType(value, type, CultureInfo.InvariantCulture); }
            catch { return value; }
        }

        abstract class Node
        {
            public abstract object Eval(object target);
            public virtual void Assign(object target, object value) => throw new InvalidOperationException("Expression is not assignable");
        }

        sealed class Constant : Node
        {
            readonly object _value;
            public Constant(object value) { _value = value; }
            public override object Eval(object target) => _value;
        }

        sealed class TypeRef : Node
        {
            public readonly Type Type;
            public TypeRef(Type type) { Type = type; }
            public override object Eval(object target) => Type;
        }

        sealed class MemberAccess : Node
        {
            readonly Node _owner;
            readonly string _name;
            readonly Type _staticType;
            readonly bool _onTarget;
            readonly Node[] _args;

            public MemberAccess(Node owner, string name, Type staticType, bool onTarget, Node[] args)
            {
                _owner = owner;
                _name = name;
                _staticType = staticType;
                _onTarget = onTarget;
                _args = args;
            }

            object Instance(object target, out Type type)
            {
                if (_onTarget) { type = target?.GetType() ?? _staticType; return target; }
                if (_staticType != null) { type = _staticType; return null; }
                var inst = _owner.Eval(target);
                if (inst is Type t) { type = t; return null; }
                type = inst?.GetType();
                return inst;
            }

            public override object Eval(object target)
            {
                var inst = Instance(target, out var type);
                if (type == null) return null;
                if (type.IsEnum && inst == null)
                {
                    try { return Enum.Parse(type, _name); } catch { }
                }
                var member = FindMember(type, _name);
                if (member == null)
                {
                    var nested = type.GetNestedType(_name, BindingFlags.Public | BindingFlags.NonPublic);
                    return nested;
                }
                object[] args = _args?.Select(a => a.Eval(target)).ToArray();
                return ReadMember(member, inst, args);
            }

            public override void Assign(object target, object value)
            {
                var inst = Instance(target, out var type);
                var member = type != null ? FindMember(type, _name) : null;
                if (member == null) throw new MissingMemberException(type?.Name, _name);
                WriteMember(member, inst, value);
            }
        }

        sealed class NewObject : Node
        {
            readonly Type _type;
            readonly Node[] _args;
            public NewObject(Type type, Node[] args) { _type = type; _args = args; }

            public override object Eval(object target)
            {
                var values = _args.Select(a => a.Eval(target)).ToArray();
                foreach (var ctor in _type.GetConstructors())
                {
                    var ps = ctor.GetParameters();
                    if (ps.Length < values.Length || ps.Skip(values.Length).Any(p => !p.HasDefaultValue)) continue;
                    var call = new object[ps.Length];
                    for (int i = 0; i < ps.Length; i++) call[i] = i < values.Length ? ConvertTo(values[i], ps[i].ParameterType) : ps[i].DefaultValue;
                    try { return ctor.Invoke(call); } catch { }
                }
                return values.Length == 0 ? Activator.CreateInstance(_type) : null;
            }
        }

        sealed class Unary : Node
        {
            readonly string _op;
            readonly Node _operand;
            public Unary(string op, Node operand) { _op = op; _operand = operand; }

            public override object Eval(object target)
            {
                var v = _operand.Eval(target);
                if (_op == "!") return !IsTrue(v);
                return -Convert.ToDouble(v, CultureInfo.InvariantCulture);
            }
        }

        sealed class Binary : Node
        {
            readonly string _op;
            readonly Node _left, _right;
            public Binary(string op, Node left, Node right) { _op = op; _left = left; _right = right; }

            public override object Eval(object target)
            {
                if (_op == "&&") return IsTrue(_left.Eval(target)) && IsTrue(_right.Eval(target));
                if (_op == "||") return IsTrue(_left.Eval(target)) || IsTrue(_right.Eval(target));
                var a = _left.Eval(target);
                var b = _right.Eval(target);
                switch (_op)
                {
                    case "==": return AreEqual(a, b);
                    case "!=": return !AreEqual(a, b);
                }
                if (_op == "+" && (a is string || b is string)) return Convert.ToString(a, CultureInfo.InvariantCulture) + Convert.ToString(b, CultureInfo.InvariantCulture);
                double x = Convert.ToDouble(a, CultureInfo.InvariantCulture);
                double y = Convert.ToDouble(b, CultureInfo.InvariantCulture);
                switch (_op)
                {
                    case "<": return x < y;
                    case ">": return x > y;
                    case "<=": return x <= y;
                    case ">=": return x >= y;
                    case "+": return x + y;
                    case "-": return x - y;
                    case "*": return x * y;
                    case "/": return x / y;
                    case "%": return x % y;
                }
                throw new InvalidOperationException(_op);
            }
        }

        sealed class Conditional : Node
        {
            readonly Node _cond, _a, _b;
            public Conditional(Node cond, Node a, Node b) { _cond = cond; _a = a; _b = b; }
            public override object Eval(object target) => IsTrue(_cond.Eval(target)) ? _a.Eval(target) : _b.Eval(target);
        }

        sealed class Assignment : Node
        {
            readonly Node _left, _right;
            public Assignment(Node left, Node right) { _left = left; _right = right; }

            public override object Eval(object target)
            {
                var v = _right.Eval(target);
                _left.Assign(target, v);
                return v;
            }
        }

        sealed class Parser
        {
            readonly string _s;
            readonly Type _context;
            int _i;

            public Parser(string s, Type context)
            {
                _s = s.Trim();
                if (_s.StartsWith("@")) _s = _s.Substring(1);
                _context = context;
            }

            public Node ParseRoot()
            {
                var node = ParseAssignment();
                SkipWs();
                if (_i < _s.Length) throw new FormatException($"Unexpected '{_s.Substring(_i)}' in expression '{_s}'");
                return node;
            }

            Node ParseAssignment()
            {
                var left = ParseConditional();
                SkipWs();
                if (Peek("=") && !Peek("=="))
                {
                    _i++;
                    return new Assignment(left, ParseAssignment());
                }
                return left;
            }

            Node ParseConditional()
            {
                var cond = ParseBinary(0);
                SkipWs();
                if (Peek("?"))
                {
                    _i++;
                    var a = ParseAssignment();
                    Expect(":");
                    var b = ParseAssignment();
                    return new Conditional(cond, a, b);
                }
                return cond;
            }

            static readonly string[][] Levels =
            {
                new[] { "||" },
                new[] { "&&" },
                new[] { "==", "!=" },
                new[] { "<=", ">=", "<", ">" },
                new[] { "+", "-" },
                new[] { "*", "/", "%" },
            };

            Node ParseBinary(int level)
            {
                if (level >= Levels.Length) return ParseUnary();
                var left = ParseBinary(level + 1);
                while (true)
                {
                    SkipWs();
                    string op = Levels[level].FirstOrDefault(Peek);
                    if (op == null) return left;
                    _i += op.Length;
                    left = new Binary(op, left, ParseBinary(level + 1));
                }
            }

            Node ParseUnary()
            {
                SkipWs();
                if (Peek("!") && !Peek("!=")) { _i++; return new Unary("!", ParseUnary()); }
                if (Peek("-")) { _i++; return new Unary("-", ParseUnary()); }
                return ParsePrimary();
            }

            Node ParsePrimary()
            {
                SkipWs();
                if (_i >= _s.Length) throw new FormatException("Unexpected end of expression: " + _s);
                char c = _s[_i];
                if (c == '(')
                {
                    _i++;
                    var inner = ParseAssignment();
                    Expect(")");
                    return inner;
                }
                if (c == '"') return new Constant(ReadString());
                if (char.IsDigit(c) || (c == '.' && _i + 1 < _s.Length && char.IsDigit(_s[_i + 1]))) return new Constant(ReadNumber());
                if (char.IsLetter(c) || c == '_')
                {
                    string ident = ReadIdent();
                    switch (ident)
                    {
                        case "true": return new Constant(true);
                        case "false": return new Constant(false);
                        case "null": return new Constant(null);
                        case "this": return ParsePostfix(new TargetNode());
                        case "new": return ParseNew();
                    }
                    return ParsePath(ident);
                }
                throw new FormatException($"Unexpected '{c}' in expression '{_s}'");
            }

            sealed class TargetNode : Node
            {
                public override object Eval(object target) => target;
            }

            Node ParseNew()
            {
                SkipWs();
                var name = ReadIdent();
                while (Peek("."))
                {
                    _i++;
                    name += "." + ReadIdent();
                }
                var type = FindType(name, _context) ?? throw new FormatException("Unknown type " + name);
                Expect("(");
                var args = ParseArgs();
                return new NewObject(type, args);
            }

            Node[] ParseArgs()
            {
                var list = new List<Node>();
                SkipWs();
                if (Peek(")")) { _i++; return list.ToArray(); }
                while (true)
                {
                    list.Add(ParseAssignment());
                    SkipWs();
                    if (Peek(",")) { _i++; continue; }
                    Expect(")");
                    return list.ToArray();
                }
            }

            Node ParsePath(string first)
            {
                Node current;
                if (_context != null && FindMember(_context, first) != null)
                {
                    current = new MemberAccess(null, first, _context, true, TryCallArgs());
                }
                else
                {
                    Type found = FindType(first, _context);
                    int foundAt = _i;
                    string probe = first;
                    while (true)
                    {
                        SkipWs();
                        if (!Peek(".")) break;
                        int before = _i;
                        _i++;
                        SkipWs();
                        if (_i >= _s.Length || !(char.IsLetter(_s[_i]) || _s[_i] == '_')) { _i = before; break; }
                        probe += "." + ReadIdent();
                        var t = FindType(probe, _context);
                        if (t != null) { found = t; foundAt = _i; }
                    }
                    if (found == null) throw new FormatException($"Unknown member or type '{first}' in '{_s}'");
                    _i = foundAt;
                    current = new TypeRef(found);
                }
                return ParsePostfix(current);
            }

            Node ParsePostfix(Node current)
            {
                while (true)
                {
                    SkipWs();
                    if (!Peek(".")) return current;
                    _i++;
                    string name = ReadIdent();
                    Type staticType = current is TypeRef tr ? tr.Type : null;
                    current = new MemberAccess(current, name, staticType, false, TryCallArgs());
                }
            }

            Node[] TryCallArgs()
            {
                SkipWs();
                if (!Peek("(")) return null;
                _i++;
                return ParseArgs();
            }

            string ReadIdent()
            {
                SkipWs();
                int start = _i;
                while (_i < _s.Length && (char.IsLetterOrDigit(_s[_i]) || _s[_i] == '_')) _i++;
                if (start == _i) throw new FormatException($"Identifier expected in '{_s}'");
                return _s.Substring(start, _i - start);
            }

            object ReadNumber()
            {
                int start = _i;
                while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.')) _i++;
                string num = _s.Substring(start, _i - start);
                if (_i < _s.Length && "fFdDmM".IndexOf(_s[_i]) >= 0)
                {
                    char suffix = char.ToLowerInvariant(_s[_i]);
                    _i++;
                    if (suffix == 'f') return float.Parse(num, CultureInfo.InvariantCulture);
                    return double.Parse(num, CultureInfo.InvariantCulture);
                }
                if (num.Contains('.')) return double.Parse(num, CultureInfo.InvariantCulture);
                return int.Parse(num, CultureInfo.InvariantCulture);
            }

            string ReadString()
            {
                _i++;
                var sb = new System.Text.StringBuilder();
                while (_i < _s.Length && _s[_i] != '"')
                {
                    if (_s[_i] == '\\' && _i + 1 < _s.Length)
                    {
                        _i++;
                        char e = _s[_i];
                        sb.Append(e == 'n' ? '\n' : e == 't' ? '\t' : e);
                    }
                    else sb.Append(_s[_i]);
                    _i++;
                }
                _i++;
                return sb.ToString();
            }

            void SkipWs()
            {
                while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
            }

            bool Peek(string token) => string.CompareOrdinal(_s, _i, token, 0, token.Length) == 0;

            void Expect(string token)
            {
                SkipWs();
                if (!Peek(token)) throw new FormatException($"'{token}' expected in '{_s}'");
                _i += token.Length;
            }
        }
    }
}
