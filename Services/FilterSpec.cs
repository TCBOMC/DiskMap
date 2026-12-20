using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DiskMap.Services;

/// <summary>
/// Windows 文件资源管理器搜索框风格的过滤表达式（高级查询语法 AQS 的常用子集）。
/// 支持：名称/通配符、ext:、kind:、type:、size:、datemodified:/created:/date:、folder:/path:，
/// 以及空格(AND)、OR、NOT/-、括号和引号。
/// </summary>
public sealed class FilterSpec
{
    private static readonly Regex SizeRe = new(@"^([0-9]+(?:\.[0-9]+)?)\s*(b|kb|mb|gb|tb|pb)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static readonly FilterSpec Empty = new();

    private readonly Node _root;

    public string Expression { get; private set; } = string.Empty;

    public bool IsEmpty => _root == null;

    private FilterSpec()
    {
    }

    private FilterSpec(string expression, Node root)
    {
        Expression = expression;
        _root = root;
    }

    public static FilterSpec Parse(string expr)
    {
        string text = (expr ?? string.Empty).Trim();
        if (text.Length == 0) return Empty;
        List<Token> tokens = Tokenize(text);
        if (tokens.Count == 0) return Empty;
        var parser = new Parser(tokens);
        Node root = parser.Parse();
        if (root == null) return Empty;
        return new FilterSpec(text, root);
    }

    /// <summary>按资源管理器搜索语义判断节点（文件或目录）本身是否匹配。</summary>
    public bool Matches(IScanData data, int index)
    {
        if (_root == null) return true;
        if (data == null || index < 0 || index >= data.Count) return false;
        ref readonly DmNode n = ref data.GetNode(index);
        var ctx = new Ctx(data, index, in n);
        return _root.Eval(ref ctx);
    }

    /// <summary>节点是否由正向条件匹配（否定条件不单独使目录触发整树保留）。</summary>
    public bool MatchesPositive(IScanData data, int index)
    {
        if (_root == null) return true;
        if (data == null || index < 0 || index >= data.Count) return false;
        ref readonly DmNode n = ref data.GetNode(index);
        var ctx = new Ctx(data, index, in n);
        return _root.PositiveEval(ref ctx) == PosState.True;
    }

    public static bool WildcardMatch(string pattern, string text)
    {
        int p = 0, t = 0, star = -1, mark = 0;
        int plen = pattern.Length, tlen = text.Length;
        while (t < tlen)
        {
            if (p < plen && (pattern[p] == '?' ||
                             char.ToLowerInvariant(pattern[p]) == char.ToLowerInvariant(text[t])))
            {
                p++;
                t++;
            }
            else if (p < plen && pattern[p] == '*')
            {
                star = p++;
                mark = t;
            }
            else if (star != -1)
            {
                p = star + 1;
                t = ++mark;
            }
            else
            {
                return false;
            }
        }
        while (p < plen && pattern[p] == '*') p++;
        return p == plen;
    }

    private static bool HasWildcard(string s) => s.IndexOf('*') >= 0 || s.IndexOf('?') >= 0;

    // ==================== 求值上下文 ====================

    private ref struct Ctx
    {
        private readonly IScanData _data;
        private readonly int _index;
        public readonly bool IsDir;
        public readonly ulong Size;
        public readonly ulong Created;
        public readonly ulong Modified;
        public readonly ulong Accessed;
        public readonly ulong FileCount;
        private string _name;
        private string _path;
        private string _parentName;
        private bool _parentNameLoaded;
        private int _category;

        public Ctx(IScanData data, int index, in DmNode node)
        {
            _data = data;
            _index = index;
            IsDir = node.IsDir;
            Size = node.Size;
            Created = node.Created;
            Modified = node.Modified;
            Accessed = node.Accessed;
            FileCount = node.FileCount;
            _name = null;
            _path = null;
            _parentName = null;
            _parentNameLoaded = false;
            _category = -1;
        }

        public string Name => _name ??= _data.GetName(_index);

        public string Path => _path ??= _data.GetPath(_index);

        public string ParentName
        {
            get
            {
                if (!_parentNameLoaded)
                {
                    _parentNameLoaded = true;
                    int p = _data.GetNode(_index).Parent;
                    _parentName = p >= 0 ? _data.GetName(p) : string.Empty;
                }
                return _parentName;
            }
        }

        public int Category
        {
            get
            {
                if (_category < 0) _category = FileCategories.Of(Name);
                return _category;
            }
        }
    }

    // ==================== 表达式节点 ====================

    private enum PosState { False, Unknown, True }

    private abstract class Node
    {
        public abstract bool Eval(ref Ctx ctx);

        // 用于判断“正向匹配”：否定条件只记为 Unknown，不单独触发目录整树保留
        public virtual PosState PositiveEval(ref Ctx ctx) => Eval(ref ctx) ? PosState.True : PosState.False;
    }

    private sealed class AlwaysNode : Node
    {
        public static readonly AlwaysNode Instance = new();
        public override bool Eval(ref Ctx ctx) => true;
    }

    private sealed class NeverNode : Node
    {
        public static readonly NeverNode Instance = new();
        public override bool Eval(ref Ctx ctx) => false;
    }

    private sealed class AndNode : Node
    {
        private readonly Node _a;
        private readonly Node _b;

        public AndNode(Node a, Node b) { _a = a; _b = b; }

        public override bool Eval(ref Ctx ctx) => _a.Eval(ref ctx) && _b.Eval(ref ctx);

        public override PosState PositiveEval(ref Ctx ctx)
        {
            PosState a = _a.PositiveEval(ref ctx);
            if (a == PosState.False) return PosState.False;
            PosState b = _b.PositiveEval(ref ctx);
            if (b == PosState.False) return PosState.False;
            if (a == PosState.True || b == PosState.True) return PosState.True;
            return PosState.Unknown;
        }
    }

    private sealed class OrNode : Node
    {
        private readonly Node _a;
        private readonly Node _b;

        public OrNode(Node a, Node b) { _a = a; _b = b; }

        public override bool Eval(ref Ctx ctx) => _a.Eval(ref ctx) || _b.Eval(ref ctx);

        public override PosState PositiveEval(ref Ctx ctx)
        {
            PosState a = _a.PositiveEval(ref ctx);
            if (a == PosState.True) return PosState.True;
            PosState b = _b.PositiveEval(ref ctx);
            if (b == PosState.True) return PosState.True;
            if (a == PosState.False && b == PosState.False) return PosState.False;
            return PosState.Unknown;
        }
    }

    private sealed class NotNode : Node
    {
        private readonly Node _inner;

        public NotNode(Node inner) { _inner = inner; }

        public override bool Eval(ref Ctx ctx) => !_inner.Eval(ref ctx);

        public override PosState PositiveEval(ref Ctx ctx) => PosState.Unknown;
    }

    private enum PropKind
    {
        Unknown, Never, Name, Ext, Kind, Type, Size, FileCount, DateModified, DateCreated, DateAccessed, Folder, Path, Store
    }

    private sealed class EmptyValueNode : Node
    {
        private readonly PropKind _kind;

        public EmptyValueNode(PropKind kind) { _kind = kind; }

        public override bool Eval(ref Ctx ctx)
        {
            switch (_kind)
            {
                case PropKind.Ext:
                {
                    if (ctx.IsDir) return false;
                    string name = ctx.Name;
                    int dot = name.LastIndexOf('.');
                    return dot < 0 || dot == name.Length - 1;
                }
                case PropKind.DateModified: return ctx.Modified == 0;
                case PropKind.DateCreated: return ctx.Created == 0;
                case PropKind.DateAccessed: return ctx.Accessed == 0;
            }
            return false;
        }
    }

    private enum StringTarget { Name, ParentFolder, Path }

    private enum StringOp
    {
        Contains, Exact, NotEqual, StartsWith, EndsWith, NotContains, Wildcard, NotWildcard,
        WordStartsWith, WordEqual
    }

    private sealed class StringNode : Node
    {
        private readonly StringTarget _target;
        private readonly StringOp _op;
        private readonly string _value;

        public StringNode(StringTarget target, StringOp op, string value)
        {
            _target = target;
            _op = op;
            _value = value;
        }

        public override bool Eval(ref Ctx ctx)
        {
            string text = _target switch
            {
                StringTarget.Name => ctx.Name,
                StringTarget.ParentFolder => ctx.ParentName,
                _ => ctx.Path,
            };
            if (_target == StringTarget.ParentFolder && text.Length == 0) return false;
            switch (_op)
            {
                case StringOp.Contains:
                    return text.IndexOf(_value, StringComparison.OrdinalIgnoreCase) >= 0;
                case StringOp.Exact:
                    return text.Equals(_value, StringComparison.OrdinalIgnoreCase);
                case StringOp.NotEqual:
                    return !text.Equals(_value, StringComparison.OrdinalIgnoreCase);
                case StringOp.StartsWith:
                    return text.StartsWith(_value, StringComparison.OrdinalIgnoreCase);
                case StringOp.EndsWith:
                    return text.EndsWith(_value, StringComparison.OrdinalIgnoreCase);
                case StringOp.NotContains:
                    return text.IndexOf(_value, StringComparison.OrdinalIgnoreCase) < 0;
                case StringOp.Wildcard:
                    return WildcardMatch(_value, text);
                case StringOp.NotWildcard:
                    return !WildcardMatch(_value, text);
                case StringOp.WordStartsWith:
                    return WordStartsWith(text, _value);
                case StringOp.WordEqual:
                    return WordEqual(text, _value);
            }
            return false;
        }

        private static bool IsCjk(char c) => c >= 0x2E80;

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) && !IsCjk(c);

        private static int FindWordStart(string text, string value, int from)
        {
            if (value.Length == 0) return from;
            int idx = from;
            while (idx <= text.Length - value.Length)
            {
                idx = text.IndexOf(value, idx, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) return -1;
                if (idx == 0 || !IsWordChar(text[idx - 1]) || IsCjk(text[idx])) return idx;
                idx++;
            }
            return -1;
        }

        private static bool WordStartsWith(string text, string value)
        {
            string[] words = value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return false;
            int pos = 0;
            for (int i = 0; i < words.Length; i++)
            {
                int found = FindWordStart(text, words[i], pos);
                if (found < 0) return false;
                pos = found + words[i].Length;
            }
            return true;
        }

        private static bool WordEqual(string text, string value)
        {
            string[] words = value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return false;
            int pos = 0;
            for (int i = 0; i < words.Length; i++)
            {
                int found = FindWordStart(text, words[i], pos);
                if (found < 0) return false;
                pos = found + words[i].Length;
            }
            if (pos < text.Length && IsWordChar(text[pos]) && !IsCjk(text[pos - 1])) return false;
            return true;
        }
    }

    private sealed class ExtNode : Node
    {
        private readonly string _ext;
        private readonly bool _wildcard;

        public ExtNode(string ext, bool wildcard)
        {
            _ext = ext;
            _wildcard = wildcard;
        }

        public override bool Eval(ref Ctx ctx)
        {
            if (ctx.IsDir) return false;
            string name = ctx.Name;
            int dot = name.LastIndexOf('.');
            string actual = dot >= 0 && dot < name.Length - 1 ? name.Substring(dot + 1) : string.Empty;
            return _wildcard
                ? WildcardMatch(_ext, actual)
                : actual.Equals(_ext, StringComparison.OrdinalIgnoreCase);
        }
    }

    private enum KindValue
    {
        Everything, Folder, Video, Picture, Audio, Document, Text, Spreadsheet, Presentation,
        Archive, Code, Program, ModelData, Other, Link,
        Communication, Contact, Email, InstantMessage, Calendar, Task, Note, Journal, Favorite,
        Feed, Game, Playlist, RecordedTv, WebHistory, SearchFolder, Attachment, Unknown
    }

    private sealed class KindNode : Node
    {
        private readonly KindValue _kind;

        public KindNode(KindValue kind) { _kind = kind; }

        public override bool Eval(ref Ctx ctx)
        {
            if (_kind == KindValue.Everything) return true;
            if (_kind == KindValue.Folder) return ctx.IsDir;
            if (ctx.IsDir) return false;
            switch (_kind)
            {
                case KindValue.Video: return ctx.Category == 0;
                case KindValue.Picture: return ctx.Category == 1;
                case KindValue.Audio: return ctx.Category == 2;
                case KindValue.Archive: return ctx.Category == 3;
                case KindValue.Code: return ctx.Category == 4;
                case KindValue.Document: return ctx.Category == 5;
                case KindValue.Program: return ctx.Category == 6;
                case KindValue.ModelData: return ctx.Category == 7;
                case KindValue.Other: return ctx.Category == 8;
                case KindValue.Link: return ExtIn(ctx.Name, "lnk", "url");
                case KindValue.Text: return ExtIn(ctx.Name, "txt", "md", "rtf", "log", "ini", "cfg", "nfo", "srt", "ass", "ssa", "sub", "lrc");
                case KindValue.Spreadsheet: return ExtIn(ctx.Name, "xls", "xlsx", "xlsm", "xlsb", "csv", "ods", "et");
                case KindValue.Presentation: return ExtIn(ctx.Name, "ppt", "pptx", "pps", "ppsx", "odp", "dps");
                case KindValue.Email: return ExtIn(ctx.Name, "eml", "msg", "oft", "mht", "mhtml");
                case KindValue.Contact: return ExtIn(ctx.Name, "contact", "vcf", "vcard");
                case KindValue.Calendar: return ExtIn(ctx.Name, "ics", "vcs", "ical", "icalendar");
                case KindValue.Communication: return ExtIn(ctx.Name, "eml", "msg", "oft", "mht", "mhtml", "contact", "vcf", "vcard", "ics", "vcs", "ical");
                case KindValue.Note: return ExtIn(ctx.Name, "one", "onetoc2", "onepkg", "note");
                case KindValue.Journal: return ExtIn(ctx.Name, "jnt");
                case KindValue.Favorite: return ExtIn(ctx.Name, "url");
                case KindValue.Feed: return ExtIn(ctx.Name, "rss", "atom", "feed");
                case KindValue.Playlist: return ExtIn(ctx.Name, "m3u", "m3u8", "wpl", "zpl", "pls", "asx");
                case KindValue.RecordedTv: return ExtIn(ctx.Name, "wtv", "dvr-ms");
                case KindValue.SearchFolder: return ExtIn(ctx.Name, "search-ms", "searchconnector-ms");
            }
            return false;
        }

        private static bool ExtIn(string name, params string[] exts)
        {
            int dot = name.LastIndexOf('.');
            if (dot < 0 || dot == name.Length - 1) return false;
            ReadOnlySpan<char> actual = name.AsSpan(dot + 1);
            for (int i = 0; i < exts.Length; i++)
                if (actual.Equals(exts[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    private enum NumOp { Equal, NotEqual, Greater, GreaterOrEqual, Less, LessOrEqual, Between }

    private sealed class SizeNode : Node
    {
        private readonly NumOp _op;
        private readonly ulong _a;
        private readonly ulong _b;

        public SizeNode(NumOp op, ulong a, ulong b = 0)
        {
            _op = op;
            _a = a;
            _b = b;
        }

        public override bool Eval(ref Ctx ctx)
        {
            if (ctx.IsDir) return false;
            ulong s = ctx.Size;
            switch (_op)
            {
                case NumOp.Equal: return s == _a;
                case NumOp.NotEqual: return s != _a;
                case NumOp.Greater: return s > _a;
                case NumOp.GreaterOrEqual: return s >= _a;
                case NumOp.Less: return s < _a;
                case NumOp.LessOrEqual: return s <= _a;
                case NumOp.Between: return s >= _a && s <= _b;
            }
            return false;
        }
    }

    private sealed class FileCountNode : Node
    {
        private readonly NumOp _op;
        private readonly ulong _a;
        private readonly ulong _b;

        public FileCountNode(NumOp op, ulong a, ulong b = 0)
        {
            _op = op;
            _a = a;
            _b = b;
        }

        public override bool Eval(ref Ctx ctx)
        {
            ulong s = ctx.FileCount;
            switch (_op)
            {
                case NumOp.Equal: return s == _a;
                case NumOp.NotEqual: return s != _a;
                case NumOp.Greater: return s > _a;
                case NumOp.GreaterOrEqual: return s >= _a;
                case NumOp.Less: return s < _a;
                case NumOp.LessOrEqual: return s <= _a;
                case NumOp.Between: return s >= _a && s <= _b;
            }
            return false;
        }
    }

    private enum DateField { Modified, Created, Accessed }

    private enum DateOp { Equal, NotEqual, Before, BeforeOrEqual, After, AfterOrEqual, Between }

    private readonly struct DatePoint
    {
        public readonly long Start;
        public readonly long EndExclusive;

        public DatePoint(long start, long endExclusive)
        {
            Start = start;
            EndExclusive = endExclusive;
        }
    }

    private sealed class DateNode : Node
    {
        private readonly DateField _field;
        private readonly DateOp _op;
        private readonly DatePoint _a;
        private readonly DatePoint _b;

        public DateNode(DateField field, DateOp op, DatePoint a, DatePoint b = default)
        {
            _field = field;
            _op = op;
            _a = a;
            _b = b;
        }

        public override bool Eval(ref Ctx ctx)
        {
            ulong raw = _field switch
            {
                DateField.Created => ctx.Created,
                DateField.Accessed => ctx.Accessed,
                _ => ctx.Modified,
            };
            if (raw == 0) return false;
            long t = (long)raw;
            switch (_op)
            {
                case DateOp.Equal: return t >= _a.Start && t < _a.EndExclusive;
                case DateOp.NotEqual: return t < _a.Start || t >= _a.EndExclusive;
                case DateOp.Before: return t < _a.Start;
                case DateOp.BeforeOrEqual: return t < _a.EndExclusive;
                case DateOp.After: return t >= _a.EndExclusive;
                case DateOp.AfterOrEqual: return t >= _a.Start;
                case DateOp.Between: return t >= _a.Start && t < _b.EndExclusive;
            }
            return false;
        }
    }

    // ==================== 词法分析 ====================

    private readonly struct Token
    {
        public readonly string Text;
        public readonly int QuoteStart; // 第一个引号片段在 Text 中的起始下标，-1 表示无引号

        public Token(string text, int quoteStart)
        {
            Text = text;
            QuoteStart = quoteStart;
        }

        public bool Quoted => QuoteStart == 0;

        public bool HasQuote => QuoteStart >= 0;
    }

    private static List<Token> Tokenize(string s)
    {
        var list = new List<Token>();
        int i = 0;
        int n = s.Length;
        var sb = new StringBuilder();
        while (i < n)
        {
            while (i < n && char.IsWhiteSpace(s[i])) i++;
            if (i >= n) break;
            if (s[i] == '(' || s[i] == ')')
            {
                list.Add(new Token(s[i].ToString(), -1));
                i++;
                continue;
            }
            sb.Clear();
            int quoteStart = -1;
            while (i < n && !char.IsWhiteSpace(s[i]))
            {
                char c = s[i];
                if (c == '(' || c == ')')
                {
                    if (sb.Length == 0) break;
                    break;
                }
                if (c == '"')
                {
                    if (quoteStart < 0) quoteStart = sb.Length;
                    i++;
                    while (i < n)
                    {
                        if (s[i] == '"')
                        {
                            if (i + 1 < n && s[i + 1] == '"')
                            {
                                sb.Append('"');
                                i += 2;
                                continue;
                            }
                            i++;
                            break;
                        }
                        sb.Append(s[i]);
                        i++;
                    }
                    continue;
                }
                sb.Append(c);
                i++;
            }
            if (sb.Length > 0) list.Add(new Token(sb.ToString(), quoteStart));
            else if (i < n && (s[i] == '(' || s[i] == ')'))
            {
                list.Add(new Token(s[i].ToString(), -1));
                i++;
            }
        }
        return list;
    }

    // ==================== 语法分析 ====================

    private sealed class Parser
    {
        private readonly List<Token> _tokens;
        private int _pos;
        private PropKind _pendingProp = PropKind.Unknown;

        public Parser(List<Token> tokens)
        {
            _tokens = tokens;
        }

        public Node Parse()
        {
            if (_tokens.Count == 0) return null;
            return ParseExpr();
        }

        private bool AtEnd => _pos >= _tokens.Count;

        private Token Peek => _tokens[_pos];

        private bool IsSymbol(string text)
        {
            return !AtEnd && !Peek.Quoted && Peek.Text == text;
        }

        private bool TryConsume(out Token tok)
        {
            if (_pos < _tokens.Count)
            {
                tok = _tokens[_pos++];
                return true;
            }
            tok = default;
            return false;
        }

        private static bool IsValueToken(Token t)
        {
            if (t.Quoted) return true;
            if (t.Text.Length == 0) return false;
            if (t.Text == ")" || t.Text == "(" || t.Text == "OR" || t.Text == "AND") return false;
            return true;
        }

        // AQS 中 AND / OR 同级且从左到右结合，空格等价于 AND
        private Node ParseExpr()
        {
            Node left = ParsePrimary();
            if (left == null) return null;
            while (!AtEnd)
            {
                if (IsSymbol(")")) break;
                if (IsSymbol("OR"))
                {
                    _pos++;
                    Node right = ParsePrimary();
                    if (right == null) break;
                    left = new OrNode(left, right);
                }
                else if (IsSymbol("AND"))
                {
                    _pos++;
                    Node right = ParsePrimary();
                    if (right == null) break;
                    left = new AndNode(left, right);
                }
                else
                {
                    Node right = ParsePrimary();
                    if (right == null) break;
                    left = new AndNode(left, right);
                }
            }
            return left;
        }

        private Node ParsePrimary()
        {
            if (AtEnd) return null;
            Token tok = Peek;
            if (!tok.Quoted && tok.Text == ")") return null;
            if (!tok.Quoted && tok.Text == "(")
            {
                _pos++;
                Node inner = ParseExpr();
                if (IsSymbol(")")) _pos++;
                return inner ?? AlwaysNode.Instance;
            }
            if (!tok.Quoted && tok.Text == "NOT")
            {
                _pos++;
                Node inner = ParsePrimary();
                return inner == null ? null : new NotNode(inner);
            }
            if (!tok.Quoted && tok.Text.Length > 1 && tok.Text[0] == '-')
            {
                _pos++;
                Node inner = ParseTermToken(new Token(tok.Text.Substring(1), tok.QuoteStart > 0 ? tok.QuoteStart - 1 : -1));
                return inner == null ? null : new NotNode(inner);
            }
            if (!tok.Quoted && tok.Text == "-")
            {
                _pos++;
                Node inner = ParsePrimary();
                return inner == null ? null : new NotNode(inner);
            }
            if (!tok.Quoted && tok.Text.Length > 1 && tok.Text[0] == '+')
            {
                _pos++;
                return ParseTermToken(new Token(tok.Text.Substring(1), tok.QuoteStart > 0 ? tok.QuoteStart - 1 : -1));
            }
            _pos++;
            return ParseTermToken(tok);
        }

        private static bool LooksLikePropertyName(string prefix)
        {
            if (prefix.Length == 0) return false;
            char c0 = prefix[0];
            if (!char.IsLetter(c0) && c0 != '_') return false;
            for (int i = 1; i < prefix.Length; i++)
            {
                char c = prefix[i];
                if (!char.IsLetterOrDigit(c) && c != '_' && c != '.') return false;
            }
            return true;
        }

        private Node ParseTermToken(Token tok)
        {
            string text = tok.Text;
            if (text.Length == 0) return null;
            if (!tok.Quoted)
            {
                int colon = text.IndexOf(':');
                if (colon > 0 && (tok.QuoteStart < 0 || colon < tok.QuoteStart))
                {
                    string prefix = text.Substring(0, colon);
                    string rest = text.Substring(colon + 1);
                    if (LooksLikePropertyName(prefix))
                    {
                        PropKind pk = MapProperty(prefix);
                        if (pk != PropKind.Unknown)
                        {
                            bool valueQuoted = tok.QuoteStart == colon + 1;
                            return ParsePropertyTerm(pk, rest, valueQuoted);
                        }
                    }
                }
            }
            if (_pendingProp != PropKind.Unknown)
                return ParsePropertyTerm(_pendingProp, text, tok.Quoted);
            return MakePlainTerm(text, tok.Quoted);
        }

        private static Node MakePlainTerm(string text, bool quoted)
        {
            if (text.Length == 0) return null;
            StringOp op = !quoted && HasWildcard(text) ? StringOp.Wildcard : StringOp.WordStartsWith;
            return new StringNode(StringTarget.Name, op, text);
        }

        private static PropKind MapProperty(string prefix)
        {
            switch (prefix.ToLowerInvariant())
            {
                case "name":
                case "filename":
                case "file":
                case "system.filename":
                case "名称":
                case "文件名":
                    return PropKind.Name;
                case "ext":
                case "fileext":
                case "extension":
                case "system.fileextension":
                case "扩展名":
                    return PropKind.Ext;
                case "kind":
                case "system.kind":
                case "system.kindtext":
                case "种类":
                case "类型":
                    return PropKind.Kind;
                case "type":
                case "system.itemtype":
                case "system.itemtypetext":
                    return PropKind.Type;
                case "size":
                case "system.size":
                case "大小":
                    return PropKind.Size;
                case "system.filecount":
                    return PropKind.FileCount;
                case "store":
                case "system.search.store":
                    return PropKind.Store;
                case "datemodified":
                case "modified":
                case "system.datemodified":
                case "date":
                case "system.itemdate":
                case "修改日期":
                case "修改时间":
                case "日期":
                    return PropKind.DateModified;
                case "datecreated":
                case "created":
                case "system.datecreated":
                case "创建日期":
                case "创建时间":
                    return PropKind.DateCreated;
                case "dateaccessed":
                case "accessed":
                case "system.dateaccessed":
                case "访问日期":
                case "访问时间":
                    return PropKind.DateAccessed;
                case "folder":
                case "foldername":
                case "in":
                case "under":
                case "path":
                case "system.itemfoldernamedisplay":
                case "文件夹":
                    return PropKind.Folder;
                case "system.itempathdisplay":
                case "路径":
                    return PropKind.Path;
                case "content":
                case "system.search.contents":
                case "title": case "subject": case "about": case "status": case "importance": case "priority":
                case "deleted": case "isdeleted": case "isattachment": case "to": case "toname": case "cc": case "ccname":
                case "company": case "location": case "category": case "keywords": case "album": case "genre":
                case "author": case "by": case "people": case "with":
                case "from": case "organizer": case "received": case "sent":
                case "hasattachments": case "hasattachment": case "attachments": case "attachment":
                case "bcc": case "bccname": case "bccaddress": case "ccaddress": case "followupflag": case "duedate": case "due":
                case "read": case "isread": case "iscompleted": case "incomplete": case "isincomplete":
                case "hasflag": case "isflagged": case "has": case "duration":
                case "comments": case "lastsavedby": case "documentmanager": case "revisionnumber": case "documentformat": case "datelastprinted":
                case "slidecount": case "bitrate": case "rate": case "artist": case "track": case "year":
                case "cameramake": case "cameramodel": case "dimensions": case "orientation": case "datetaken": case "width": case "height":
                case "is": case "isonline": case "isrecurring": case "recurring": case "jobtitle": case "imaddress":
                    return PropKind.Never;
            }
            if (prefix.StartsWith("System.", StringComparison.OrdinalIgnoreCase)) return PropKind.Never;
            return PropKind.Unknown;
        }

        private Node ParsePropertyGroup(PropKind pk, bool negated)
        {
            if (!IsSymbol("(")) return NeverNode.Instance;
            _pos++;
            PropKind prev = _pendingProp;
            _pendingProp = pk;
            Node inner = ParseExpr();
            _pendingProp = prev;
            if (IsSymbol(")")) _pos++;
            if (inner == null) inner = AlwaysNode.Instance;
            return negated ? new NotNode(inner) : inner;
        }

        private Node ParsePropertyTerm(PropKind pk, string rest, bool quoted)
        {
            bool negated = false;
            if (!quoted)
            {
                while (true)
                {
                    if (rest.Length == 0)
                    {
                        if (IsSymbol("(")) return ParsePropertyGroup(pk, negated);
                        if (!AtEnd && !Peek.Quoted && Peek.Text == "NOT") { negated = true; _pos++; continue; }
                        if (!AtEnd && !Peek.Quoted && Peek.Text == "-") { negated = true; _pos++; continue; }
                        if (!AtEnd && !Peek.Quoted && Peek.Text.Length > 1 && Peek.Text[0] == '-')
                        {
                            negated = true;
                            Token nt = Peek;
                            _pos++;
                            rest = nt.Text.Substring(1);
                            quoted = nt.QuoteStart > 0;
                            continue;
                        }
                        if (!TryConsume(out Token val) || !IsValueToken(val)) return NeverNode.Instance;
                        rest = val.Text;
                        quoted = val.Quoted;
                        break;
                    }
                    if (rest == "NOT" || rest == "-") { negated = true; rest = string.Empty; continue; }
                    if (rest.Length > 1 && rest[0] == '-') { negated = true; rest = rest.Substring(1); continue; }
                    break;
                }
            }

            if (!quoted)
            {
                if (rest.Length > 0 && rest[0] == '=' && (rest == "=[]" || rest == "=[-]")) rest = rest.Substring(1);
                if (rest == "[]" || rest == "[-]")
                {
                    Node empty = pk == PropKind.Never ? (Node)AlwaysNode.Instance : new EmptyValueNode(pk);
                    return negated ? new NotNode(empty) : empty;
                }
            }
            if (pk == PropKind.Never) return NeverNode.Instance;

            if (!quoted && (pk == PropKind.Ext || pk == PropKind.Kind || pk == PropKind.Type) && rest.StartsWith("=", StringComparison.Ordinal))
                rest = rest.Substring(1);

            switch (pk)
            {
                case PropKind.Size:
                {
                    Node node = ParseSizeTerm(rest);
                    return negated ? new NotNode(node) : node;
                }
                case PropKind.FileCount:
                {
                    Node node = ParseFileCountTerm(rest);
                    return negated ? new NotNode(node) : node;
                }
                case PropKind.Store:
                {
                    string value = TakeSimpleValue(ref rest, ref quoted);
                    if (value.Length == 0) return NeverNode.Instance;
                    bool neg = negated;
                    if (!quoted && TryStripNotEqual(value, ref neg, out string v2)) value = v2;
                    string store = value.Trim().ToLowerInvariant();
                    Node node = store == "file" || store == "files" ? (Node)AlwaysNode.Instance : NeverNode.Instance;
                    return neg ? new NotNode(node) : node;
                }
                case PropKind.DateModified:
                {
                    Node node = ParseDateTerm(DateField.Modified, rest, quoted);
                    return negated ? new NotNode(node) : node;
                }
                case PropKind.DateCreated:
                {
                    Node node = ParseDateTerm(DateField.Created, rest, quoted);
                    return negated ? new NotNode(node) : node;
                }
                case PropKind.DateAccessed:
                {
                    Node node = ParseDateTerm(DateField.Accessed, rest, quoted);
                    return negated ? new NotNode(node) : node;
                }
                case PropKind.Name:
                {
                    string value = TakeSimpleValue(ref rest, ref quoted);
                    if (value.Length == 0) return NeverNode.Instance;
                    Node node = MakeStringCondition(StringTarget.Name, value, quoted);
                    return negated ? new NotNode(node) : node;
                }
                case PropKind.Folder:
                {
                    string value = TakeSimpleValue(ref rest, ref quoted);
                    if (value.Length == 0) return NeverNode.Instance;
                    Node node = MakeStringCondition(StringTarget.ParentFolder, value, quoted);
                    return negated ? new NotNode(node) : node;
                }
                case PropKind.Path:
                {
                    string value = TakeSimpleValue(ref rest, ref quoted);
                    if (value.Length == 0) return NeverNode.Instance;
                    Node node = MakeStringCondition(StringTarget.Path, value, quoted);
                    return negated ? new NotNode(node) : node;
                }
                case PropKind.Ext:
                {
                    string value = TakeSimpleValue(ref rest, ref quoted);
                    if (value.Length == 0) return NeverNode.Instance;
                    bool neg = negated;
                    if (!quoted && TryStripNotEqual(value, ref neg, out string v2)) value = v2;
                    string ext = NormalizeExt(value);
                    if (ext.Length == 0) return NeverNode.Instance;
                    Node node = new ExtNode(ext, !quoted && HasWildcard(ext));
                    return neg ? new NotNode(node) : node;
                }
                case PropKind.Kind:
                {
                    string value = TakeSimpleValue(ref rest, ref quoted);
                    if (value.Length == 0) return NeverNode.Instance;
                    bool neg = negated;
                    if (!quoted && TryStripNotEqual(value, ref neg, out string v2)) value = v2;
                    if (!TryParseKind(value, out KindValue kind)) return NeverNode.Instance;
                    Node node = new KindNode(kind);
                    return neg ? new NotNode(node) : node;
                }
                case PropKind.Type:
                {
                    string value = TakeSimpleValue(ref rest, ref quoted);
                    if (value.Length == 0) return NeverNode.Instance;
                    bool neg = negated;
                    if (!quoted && TryStripNotEqual(value, ref neg, out string v2)) value = v2;
                    Node node = ParseTypeValue(value);
                    return neg ? new NotNode(node) : node;
                }
            }
            return NeverNode.Instance;
        }

        private static bool TryStripNotEqual(string value, ref bool neg, out string rest)
        {
            if (value.StartsWith("<>", StringComparison.Ordinal))
            {
                neg = !neg;
                rest = value.Substring(2);
                return true;
            }
            if (value.StartsWith("!=", StringComparison.Ordinal) || value.StartsWith("≠", StringComparison.Ordinal))
            {
                neg = !neg;
                rest = value.Substring(value.StartsWith("!=", StringComparison.Ordinal) ? 2 : 1);
                return true;
            }
            rest = value;
            return false;
        }

        private string TakeSimpleValue(ref string rest, ref bool quoted)
        {
            if (rest.Length > 0) return rest;
            if (!TryConsume(out Token nt) || !IsValueToken(nt)) return string.Empty;
            quoted = nt.Quoted;
            return nt.Text;
        }

        private static Node MakeStringCondition(StringTarget target, string value, bool quoted)
        {
            if (value.Length == 0) return NeverNode.Instance;
            if (quoted)
                return new StringNode(target, StringOp.Contains, value);
            bool negated = false;
            if (TryStripNotEqual(value, ref negated, out string v2))
            {
                if (v2.Length == 0) return NeverNode.Instance;
                Node exact = new StringNode(target, StringOp.Exact, v2);
                Node neq = new StringNode(target, StringOp.NotEqual, v2);
                return negated ? neq : exact;
            }
            StringOp op = StringOp.WordStartsWith;
            string val = value;
            if (val.StartsWith("~~", StringComparison.Ordinal)) { op = StringOp.Contains; val = val.Substring(2); }
            else if (val.StartsWith("~=", StringComparison.Ordinal)) { op = StringOp.Contains; val = val.Substring(2); }
            else if (val.StartsWith("~<", StringComparison.Ordinal)) { op = StringOp.StartsWith; val = val.Substring(2); }
            else if (val.StartsWith("~>", StringComparison.Ordinal)) { op = StringOp.EndsWith; val = val.Substring(2); }
            else if (val.StartsWith("~!", StringComparison.Ordinal)) { op = StringOp.NotContains; val = val.Substring(2); }
            else if (val.StartsWith("$$", StringComparison.Ordinal)) { op = StringOp.WordEqual; val = val.Substring(2); }
            else if (val.StartsWith("$=", StringComparison.Ordinal)) { op = StringOp.WordEqual; val = val.Substring(2); }
            else if (val.StartsWith("$<", StringComparison.Ordinal)) { op = StringOp.WordStartsWith; val = val.Substring(2); }
            else if (val.StartsWith("=", StringComparison.Ordinal)) { op = StringOp.Exact; val = val.Substring(1); }
            else if (val.StartsWith("~", StringComparison.Ordinal))
            {
                val = val.Substring(1);
                op = HasWildcard(val) ? StringOp.Wildcard : StringOp.Contains;
            }
            else if (HasWildcard(val))
            {
                op = StringOp.Wildcard;
            }
            if (val.Length == 0) return NeverNode.Instance;
            Node node = new StringNode(target, op, val);
            return negated ? new NotNode(node) : node;
        }

        private static string NormalizeExt(string value)
        {
            string v = value.Trim();
            if (v.StartsWith("*.", StringComparison.Ordinal)) v = v.Substring(2);
            else if (v.StartsWith(".", StringComparison.Ordinal)) v = v.Substring(1);
            return v;
        }

        private static Node ParseTypeValue(string value)
        {
            string v = value.Trim();
            if (v.Length == 0) return NeverNode.Instance;
            if (TryParseKind(v, out KindValue kind)) return new KindNode(kind);
            string lower = v.ToLowerInvariant();
            if (lower.EndsWith(" file", StringComparison.Ordinal))
            {
                string prefix = lower.Substring(0, lower.Length - 5).Trim();
                if (prefix.Length > 0 && prefix.Length <= 12 && prefix.IndexOf(' ') < 0)
                {
                    string ext0 = NormalizeExt(prefix);
                    if (ext0.Length > 0) return new ExtNode(ext0, HasWildcard(ext0));
                }
            }
            string ext = NormalizeExt(v);
            if (ext.Length == 0) return NeverNode.Instance;
            if (HasWildcard(ext)) return new ExtNode(ext, true);
            for (int i = 0; i < ext.Length; i++)
            {
                char c = ext[i];
                if (!char.IsLetterOrDigit(c) && c != '_' && c != '+' && c != '-') return NeverNode.Instance;
            }
            return new ExtNode(ext, false);
        }

        private Node ParseSizeTerm(string rest)
        {
            string value = rest;
            if (value.Length == 0 || IsComparatorOnly(value))
            {
                string opPart = IsComparatorOnly(value) ? value : string.Empty;
                if (!TryConsume(out Token vTok) || !IsValueToken(vTok)) return NeverNode.Instance;
                string v = vTok.Text;
                if (opPart.Length == 0 && IsComparatorOnly(v))
                {
                    opPart = v;
                    if (!TryConsume(out Token v2) || !IsValueToken(v2)) return NeverNode.Instance;
                    v = v2.Text;
                }
                value = opPart + v;
            }
            Node node = ParseSizeCondition(value);
            return node ?? NeverNode.Instance;
        }

        private Node ParseFileCountTerm(string rest)
        {
            string value = rest;
            if (value.Length == 0 || IsComparatorOnly(value))
            {
                string opPart = IsComparatorOnly(value) ? value : string.Empty;
                if (!TryConsume(out Token vTok) || !IsValueToken(vTok)) return NeverNode.Instance;
                string v = vTok.Text;
                if (opPart.Length == 0 && IsComparatorOnly(v))
                {
                    opPart = v;
                    if (!TryConsume(out Token v2) || !IsValueToken(v2)) return NeverNode.Instance;
                    v = v2.Text;
                }
                value = opPart + v;
            }
            Node node = ParseFileCountCondition(value);
            return node ?? NeverNode.Instance;
        }

        private static bool IsComparatorOnly(string s)
        {
            return s == ">" || s == ">=" || s == "≥" || s == "<" || s == "<=" || s == "≤" || s == "=" || s == "<>" || s == "!=" || s == "≠";
        }

        private Node ParseDateTerm(DateField field, string rest, bool quoted)
        {
            string opPrefix = string.Empty;
            string value = rest;
            bool valueQuoted = quoted;
            if (IsComparatorOnly(value))
            {
                opPrefix = value;
                value = string.Empty;
            }
            if (value.Length == 0)
            {
                if (!TryConsume(out Token vTok) || !IsValueToken(vTok)) return NeverNode.Instance;
                value = vTok.Text;
                valueQuoted = vTok.Quoted;
            }
            if (!valueQuoted)
            {
                if (IsRelativePrefix(value) && !AtEnd && !Peek.Quoted && IsDateUnit(Peek.Text))
                {
                    value = value + " " + Peek.Text;
                    _pos++;
                }
                else if (!AtEnd && !Peek.Quoted && IsTimeToken(Peek.Text) && !HasExplicitTime(value))
                {
                    value = value + " " + Peek.Text;
                    _pos++;
                }
            }
            Node node = ParseDateCondition(field, opPrefix + value);
            return node ?? NeverNode.Instance;
        }

        private static bool IsTimeToken(string s)
        {
            int colon = s.IndexOf(':');
            if (colon < 1 || colon > 2) return false;
            for (int i = 0; i < colon; i++)
                if (!char.IsDigit(s[i])) return false;
            int rest = s.Length - colon - 1;
            if (rest != 2 && rest != 5) return false;
            if (rest == 5 && s[colon + 3] != ':') return false;
            for (int i = colon + 1; i < s.Length; i++)
                if (i != colon + 3 && !char.IsDigit(s[i])) return false;
            return true;
        }

        private static bool HasExplicitTime(string s) => s.IndexOf(':') >= 0 || s.IndexOf('T') >= 0 || s.IndexOf('t') >= 0;

        private static bool IsRelativePrefix(string s)
        {
            string l = s.ToLowerInvariant();
            return l == "this" || l == "last" || l == "next" || l == "past" || l == "coming";
        }

        private static bool IsDateUnit(string s)
        {
            string l = s.ToLowerInvariant();
            return l == "day" || l == "week" || l == "month" || l == "year";
        }
    }

    // ==================== 值解析：大小 / 日期 / 类型 ====================

    private static Node ParseFileCountCondition(string raw)
    {
        string s = raw.Trim();
        if (s.Length == 0) return null;
        int rangeIdx = s.IndexOf("..", StringComparison.Ordinal);
        if (rangeIdx > 0 && rangeIdx < s.Length - 2)
        {
            if (!ulong.TryParse(s.Substring(0, rangeIdx).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out ulong lo) ||
                !ulong.TryParse(s.Substring(rangeIdx + 2).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out ulong hi))
                return null;
            if (lo > hi) (lo, hi) = (hi, lo);
            return new FileCountNode(NumOp.Between, lo, hi);
        }
        NumOp op = NumOp.Equal;
        if (s.StartsWith(">=", StringComparison.Ordinal) || s.StartsWith("≥", StringComparison.Ordinal)) { op = NumOp.GreaterOrEqual; s = s.Substring(s[0] == '≥' ? 1 : 2); }
        else if (s.StartsWith("<=", StringComparison.Ordinal) || s.StartsWith("≤", StringComparison.Ordinal)) { op = NumOp.LessOrEqual; s = s.Substring(s[0] == '≤' ? 1 : 2); }
        else if (s.StartsWith("<>", StringComparison.Ordinal) || s.StartsWith("!=", StringComparison.Ordinal) || s.StartsWith("≠", StringComparison.Ordinal))
        {
            op = NumOp.NotEqual;
            s = s.Substring(s[0] == '≠' ? 1 : 2);
        }
        else if (s.StartsWith(">", StringComparison.Ordinal)) { op = NumOp.Greater; s = s.Substring(1); }
        else if (s.StartsWith("<", StringComparison.Ordinal)) { op = NumOp.Less; s = s.Substring(1); }
        else if (s.StartsWith("=", StringComparison.Ordinal)) { s = s.Substring(1); }
        if (!ulong.TryParse(s.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out ulong value)) return null;
        return new FileCountNode(op, value);
    }

    private static Node ParseSizeCondition(string raw)
    {
        string s = raw.Trim();
        if (s.Length == 0) return null;
        string lower = s.ToLowerInvariant();
        switch (lower)
        {
            case "empty": return new SizeNode(NumOp.Equal, 0);
            case "tiny": return new SizeNode(NumOp.Between, 1UL, 16382UL);
            case "small": return new SizeNode(NumOp.Between, 16383UL, 1048576UL);
            case "medium": return new SizeNode(NumOp.Between, 1048577UL, 134217728UL);
            case "large": return new SizeNode(NumOp.Between, 134217729UL, 1073741824UL);
            case "huge": return new SizeNode(NumOp.Between, 1073741825UL, 4294967296UL);
            case "gigantic": return new SizeNode(NumOp.Between, 4294967297UL, ulong.MaxValue);
        }
        int rangeIdx = s.IndexOf("..", StringComparison.Ordinal);
        if (rangeIdx > 0 && rangeIdx < s.Length - 2)
        {
            string left = s.Substring(0, rangeIdx);
            string right = s.Substring(rangeIdx + 2);
            if (!TryParseSizeValue(left, out ulong lo) || !TryParseSizeValue(right, out ulong hi)) return null;
            if (lo > hi) (lo, hi) = (hi, lo);
            return new SizeNode(NumOp.Between, lo, hi);
        }
        NumOp op = NumOp.Equal;
        if (s.StartsWith(">=", StringComparison.Ordinal) || s.StartsWith("≥", StringComparison.Ordinal)) { op = NumOp.GreaterOrEqual; s = s.Substring(s[0] == '≥' ? 1 : 2); }
        else if (s.StartsWith("<=", StringComparison.Ordinal) || s.StartsWith("≤", StringComparison.Ordinal)) { op = NumOp.LessOrEqual; s = s.Substring(s[0] == '≤' ? 1 : 2); }
        else if (s.StartsWith("<>", StringComparison.Ordinal) || s.StartsWith("!=", StringComparison.Ordinal) || s.StartsWith("≠", StringComparison.Ordinal))
        {
            op = NumOp.NotEqual;
            s = s.Substring(s[0] == '≠' ? 1 : 2);
        }
        else if (s.StartsWith(">", StringComparison.Ordinal)) { op = NumOp.Greater; s = s.Substring(1); }
        else if (s.StartsWith("<", StringComparison.Ordinal)) { op = NumOp.Less; s = s.Substring(1); }
        else if (s.StartsWith("=", StringComparison.Ordinal) || s.StartsWith("~=", StringComparison.Ordinal))
        {
            op = NumOp.Equal;
            s = s.Substring(s.StartsWith("~=", StringComparison.Ordinal) ? 2 : 1);
        }
        if (!TryParseSizeValue(s, out ulong value)) return null;
        return new SizeNode(op, value);
    }

    private static bool TryParseSizeValue(string text, out ulong value)
    {
        value = 0;
        Match m = SizeRe.Match(text.Trim());
        if (!m.Success) return false;
        if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ||
            n < 0 || double.IsNaN(n) || double.IsInfinity(n))
            return false;
        string unit = m.Groups[2].Success ? m.Groups[2].Value.ToUpperInvariant() : "B";
        double mul = unit switch
        {
            "KB" => 1024d,
            "MB" => 1024d * 1024,
            "GB" => 1024d * 1024 * 1024,
            "TB" => 1024d * 1024 * 1024 * 1024,
            "PB" => 1024d * 1024 * 1024 * 1024 * 1024,
            _ => 1d,
        };
        double result = n * mul;
        if (result >= ulong.MaxValue) value = ulong.MaxValue;
        else value = (ulong)Math.Round(result);
        return true;
    }

    private static bool TryParseKind(string value, out KindValue kind)
    {
        string v = value.Trim().ToLowerInvariant();
        switch (v)
        {
            case "everything": case "all": case "any": case "全部": case "所有": case "任意": kind = KindValue.Everything; return true;
            case "folder": case "folders": case "directory": case "directories": case "文件夹": case "目录": kind = KindValue.Folder; return true;
            case "video": case "videos": case "movie": case "movies": case "film": case "films": case "视频": case "影片": case "电影": kind = KindValue.Video; return true;
            case "picture": case "pictures": case "pic": case "pics": case "image": case "images": case "photo": case "photos": case "图片": case "图像": case "照片": kind = KindValue.Picture; return true;
            case "music": case "audio": case "sound": case "song": case "songs": case "音乐": case "音频": case "声音": kind = KindValue.Audio; return true;
            case "doc": case "docs": case "document": case "documents": case "文档": kind = KindValue.Document; return true;
            case "text": case "txt": case "文本": kind = KindValue.Text; return true;
            case "spreadsheet": case "spreadsheets": case "表格": case "电子表格": kind = KindValue.Spreadsheet; return true;
            case "presentation": case "presentations": case "演示文稿": case "幻灯片": kind = KindValue.Presentation; return true;
            case "archive": case "archives": case "compressed": case "zip": case "压缩": case "压缩文件": case "压缩包": case "档案": kind = KindValue.Archive; return true;
            case "code": case "source": case "sources": case "代码": case "源代码": case "源码": kind = KindValue.Code; return true;
            case "program": case "programs": case "application": case "applications": case "app": case "apps": case "executable": case "executables": case "程序": case "应用程序": case "可执行文件": kind = KindValue.Program; return true;
            case "model": case "models": case "data": case "database": case "databases": case "模型": case "数据": case "数据库": kind = KindValue.ModelData; return true;
            case "other": case "others": case "其他": case "其它": kind = KindValue.Other; return true;
            case "link": case "links": case "shortcut": case "shortcuts": case "链接": case "快捷方式": kind = KindValue.Link; return true;
            case "communication": case "communications": case "通讯": case "通信": kind = KindValue.Communication; return true;
            case "contact": case "contacts": case "person": case "people": case "联系人": kind = KindValue.Contact; return true;
            case "email": case "emails": case "e-mail": case "e-mails": case "message": case "messages": case "mail": case "邮件": kind = KindValue.Email; return true;
            case "im": case "ims": case "instantmessage": case "instantmessages": case "instant message": case "instant messages": kind = KindValue.InstantMessage; return true;
            case "calendar": case "meeting": case "meetings": case "appointment": case "appointments": case "日历": case "会议": kind = KindValue.Calendar; return true;
            case "task": case "tasks": case "任务": kind = KindValue.Task; return true;
            case "note": case "notes": case "便笺": case "笔记": kind = KindValue.Note; return true;
            case "journal": case "journals": case "日记": kind = KindValue.Journal; return true;
            case "favorite": case "favorites": case "favourites": case "收藏": kind = KindValue.Favorite; return true;
            case "feed": case "feeds": kind = KindValue.Feed; return true;
            case "game": case "games": case "游戏": kind = KindValue.Game; return true;
            case "playlist": case "playlists": case "播放列表": kind = KindValue.Playlist; return true;
            case "recordedtv": case "tv": kind = KindValue.RecordedTv; return true;
            case "webhistory": case "history": case "webpage": case "webpages": kind = KindValue.WebHistory; return true;
            case "searchfolder": case "search": case "saved search": case "searchfolders": kind = KindValue.SearchFolder; return true;
            case "attachment": case "attachments": case "附件": kind = KindValue.Attachment; return true;
            case "unknown": kind = KindValue.Unknown; return true;
        }
        kind = KindValue.Other;
        return false;
    }

    private static Node ParseDateCondition(DateField field, string raw)
    {
        string s = raw.Trim();
        if (s.Length == 0) return null;
        DateOp op = DateOp.Equal;
        if (s.StartsWith(">=", StringComparison.Ordinal) || s.StartsWith("≥", StringComparison.Ordinal)) { op = DateOp.AfterOrEqual; s = s.Substring(s[0] == '≥' ? 1 : 2); }
        else if (s.StartsWith("<=", StringComparison.Ordinal) || s.StartsWith("≤", StringComparison.Ordinal)) { op = DateOp.BeforeOrEqual; s = s.Substring(s[0] == '≤' ? 1 : 2); }
        else if (s.StartsWith("<>", StringComparison.Ordinal) || s.StartsWith("!=", StringComparison.Ordinal) || s.StartsWith("≠", StringComparison.Ordinal))
        {
            op = DateOp.NotEqual;
            s = s.Substring(s[0] == '≠' ? 1 : 2);
        }
        else if (s.StartsWith(">", StringComparison.Ordinal)) { op = DateOp.After; s = s.Substring(1); }
        else if (s.StartsWith("<", StringComparison.Ordinal)) { op = DateOp.Before; s = s.Substring(1); }
        else if (s.StartsWith("=", StringComparison.Ordinal)) { op = DateOp.Equal; s = s.Substring(1); }
        s = s.Trim();
        if (s.Length == 0) return null;

        int rangeIdx = s.IndexOf("..", StringComparison.Ordinal);
        if (rangeIdx > 0 && rangeIdx < s.Length - 2)
        {
            string left = s.Substring(0, rangeIdx);
            string right = s.Substring(rangeIdx + 2);
            if (!TryParseDatePoint(left, out DatePoint a) || !TryParseDatePoint(right, out DatePoint b)) return null;
            return new DateNode(field, DateOp.Between, a, b);
        }
        if (!TryParseDatePoint(s, out DatePoint p)) return null;
        return new DateNode(field, op, p);
    }

    private static bool TryParseDatePoint(string raw, out DatePoint point)
    {
        point = default;
        string s = raw.Trim();
        if (s.Length == 0) return false;

        if (s.IndexOf('#') >= 0)
        {
            s = s.Substring(s.LastIndexOf('#') + 1);
        }
        string lower = Regex.Replace(s.ToLowerInvariant(), @"\s+", " ");
        DateTime now = DateTime.Now;

        // 规范相对日期：#Today / #LastMonth / #ComingYear 等
        string compact = lower.Replace(" ", string.Empty);
        switch (compact)
        {
            case "today": return DayPoint(now.Date, out point);
            case "yesterday": return DayPoint(now.Date.AddDays(-1), out point);
            case "tomorrow": return DayPoint(now.Date.AddDays(1), out point);
            case "thisweek": return WeekPoint(now, 0, out point);
            case "lastweek": case "pastweek": return WeekPoint(now, -1, out point);
            case "nextweek": case "comingweek": return WeekPoint(now, 1, out point);
            case "thismonth": return MonthPoint(now, 0, out point);
            case "lastmonth": case "pastmonth": return MonthPoint(now, -1, out point);
            case "nextmonth": case "comingmonth": return MonthPoint(now, 1, out point);
            case "thisyear": return YearPoint(now, 0, out point);
            case "lastyear": case "pastyear": return YearPoint(now, -1, out point);
            case "nextyear": case "comingyear": return YearPoint(now, 1, out point);
        }

        if (TryParseWeekday(lower, now, out point)) return true;
        if (TryParseMonthName(lower, now, out point)) return true;

        bool hasTime = s.IndexOf(':') >= 0 || s.IndexOf('T') >= 0;
        bool hasSeconds = false;
        int plus = s.LastIndexOf('+');
        string timeProbe = plus > 0 ? s.Substring(0, plus) : s;
        int colons = 0;
        for (int i = 0; i < timeProbe.Length; i++) if (timeProbe[i] == ':') colons++;
        hasSeconds = colons >= 2;
        DateTime dt;
        string[] isoFormats =
        {
            "yyyy-M-d", "yyyy/M/d", "yyyy.M.d",
            "yyyy-M-d H:mm", "yyyy-M-d H:mm:ss", "yyyy-M-dTH:mm", "yyyy-M-dTH:mm:ss",
            "yyyy/M/d H:mm", "yyyy/M/d H:mm:ss", "yyyy/M/dTH:mm", "yyyy/M/dTH:mm:ss",
        };
        if (DateTime.TryParseExact(s, isoFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces, out dt))
        {
            return MakeDatePoint(dt, hasTime, hasSeconds, out point);
        }
        if (s.EndsWith("Z", StringComparison.OrdinalIgnoreCase) &&
            DateTime.TryParse(s, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out dt))
        {
            return MakeDatePoint(dt, true, hasSeconds, out point);
        }
        if (DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out dt))
        {
            return MakeDatePoint(dt, hasTime, hasSeconds, out point);
        }
        if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out dt))
        {
            return MakeDatePoint(dt, hasTime, hasSeconds, out point);
        }
        return false;
    }

    private static bool MakeDatePoint(DateTime dt, bool hasTime, bool hasSeconds, out DatePoint point)
    {
        point = default;
        if (hasTime)
        {
            DateTimeOffset dto = dt.Kind == DateTimeKind.Utc ? new DateTimeOffset(dt) : new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Local));
            long start = dto.ToUnixTimeSeconds();
            point = new DatePoint(start, start + (hasSeconds ? 1 : 60));
            return true;
        }
        DateTime dayStart = new DateTime(dt.Year, dt.Month, dt.Day, 0, 0, 0, DateTimeKind.Local);
        long s = new DateTimeOffset(dayStart).ToUnixTimeSeconds();
        long e = new DateTimeOffset(dayStart.AddDays(1)).ToUnixTimeSeconds();
        point = new DatePoint(s, e);
        return true;
    }

    private static bool DayPoint(DateTime day, out DatePoint point)
    {
        DateTime start = DateTime.SpecifyKind(day.Date, DateTimeKind.Local);
        long s = new DateTimeOffset(start).ToUnixTimeSeconds();
        long e = new DateTimeOffset(start.AddDays(1)).ToUnixTimeSeconds();
        point = new DatePoint(s, e);
        return true;
    }

    private static DateTime StartOfWeek(DateTime day)
    {
        DayOfWeek first = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        int diff = (7 + (day.DayOfWeek - first)) % 7;
        return day.Date.AddDays(-diff);
    }

    private static bool WeekPoint(DateTime now, int offsetWeeks, out DatePoint point)
    {
        DateTime ws = StartOfWeek(now).AddDays(offsetWeeks * 7);
        return DayPoint(ws, out point) && RangeEnd(ws.AddDays(7), ref point);
    }

    private static bool MonthPoint(DateTime now, int offsetMonths, out DatePoint point)
    {
        DateTime start = new DateTime(now.Year, now.Month, 1).AddMonths(offsetMonths);
        DateTime end = start.AddMonths(1);
        return RangePoint(start, end, out point);
    }

    private static bool YearPoint(DateTime now, int offsetYears, out DatePoint point)
    {
        DateTime start = new DateTime(now.Year + offsetYears, 1, 1);
        DateTime end = start.AddYears(1);
        return RangePoint(start, end, out point);
    }

    private static bool RangePoint(DateTime startDay, DateTime endDayExclusive, out DatePoint point)
    {
        DateTime s = DateTime.SpecifyKind(startDay.Date, DateTimeKind.Local);
        DateTime e = DateTime.SpecifyKind(endDayExclusive.Date, DateTimeKind.Local);
        point = new DatePoint(new DateTimeOffset(s).ToUnixTimeSeconds(), new DateTimeOffset(e).ToUnixTimeSeconds());
        return true;
    }

    private static bool RangeEnd(DateTime endDayExclusive, ref DatePoint point)
    {
        DateTime e = DateTime.SpecifyKind(endDayExclusive.Date, DateTimeKind.Local);
        point = new DatePoint(point.Start, new DateTimeOffset(e).ToUnixTimeSeconds());
        return true;
    }

    private static readonly string[] EnglishDayNames = { "sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday" };
    private static readonly string[] EnglishDayAbbr = { "sun", "mon", "tue", "tues", "wed", "thu", "thur", "thurs", "fri", "sat" };
    private static readonly int[] EnglishDayAbbrIndex = { 0, 1, 2, 2, 3, 4, 4, 4, 5, 6 };

    private static bool TryParseWeekday(string lower, DateTime now, out DatePoint point)
    {
        point = default;
        DateTimeFormatInfo fi = CultureInfo.CurrentCulture.DateTimeFormat;
        DayOfWeek target = DayOfWeek.Sunday;
        bool found = false;
        for (int i = 0; i < 7; i++)
        {
            if (string.Equals(lower, fi.DayNames[i], StringComparison.OrdinalIgnoreCase) ||
                string.Equals(lower, fi.AbbreviatedDayNames[i], StringComparison.OrdinalIgnoreCase))
            {
                target = (DayOfWeek)i;
                found = true;
                break;
            }
        }
        if (!found)
        {
            for (int i = 0; i < EnglishDayNames.Length; i++)
            {
                if (string.Equals(lower, EnglishDayNames[i], StringComparison.OrdinalIgnoreCase))
                {
                    target = (DayOfWeek)i;
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                for (int i = 0; i < EnglishDayAbbr.Length; i++)
                {
                    if (string.Equals(lower, EnglishDayAbbr[i], StringComparison.OrdinalIgnoreCase))
                    {
                        target = (DayOfWeek)EnglishDayAbbrIndex[i];
                        found = true;
                        break;
                    }
                }
            }
        }
        if (!found) return false;
        DateTime ws = StartOfWeek(now);
        int offset = (7 + (target - fi.FirstDayOfWeek)) % 7;
        return DayPoint(ws.AddDays(offset), out point);
    }

    private static readonly string[] EnglishMonthNames =
    {
        "january", "february", "march", "april", "may", "june",
        "july", "august", "september", "october", "november", "december"
    };
    private static readonly string[] EnglishMonthAbbr =
    {
        "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "sept", "oct", "nov", "dec"
    };
    private static readonly int[] EnglishMonthAbbrIndex = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 9, 10, 11, 12 };

    private static bool TryParseMonthName(string lower, DateTime now, out DatePoint point)
    {
        point = default;
        DateTimeFormatInfo fi = CultureInfo.CurrentCulture.DateTimeFormat;
        int month = 0;
        for (int i = 0; i < 12; i++)
        {
            if (string.Equals(lower, fi.MonthNames[i], StringComparison.OrdinalIgnoreCase) ||
                string.Equals(lower, fi.AbbreviatedMonthNames[i], StringComparison.OrdinalIgnoreCase))
            {
                month = i + 1;
                break;
            }
        }
        if (month == 0)
        {
            for (int i = 0; i < EnglishMonthNames.Length; i++)
            {
                if (string.Equals(lower, EnglishMonthNames[i], StringComparison.OrdinalIgnoreCase))
                {
                    month = i + 1;
                    break;
                }
            }
        }
        if (month == 0)
        {
            for (int i = 0; i < EnglishMonthAbbr.Length; i++)
            {
                if (string.Equals(lower, EnglishMonthAbbr[i], StringComparison.OrdinalIgnoreCase))
                {
                    month = EnglishMonthAbbrIndex[i];
                    break;
                }
            }
        }
        if (month == 0) return false;
        DateTime start = new DateTime(now.Year, month, 1);
        return RangePoint(start, start.AddMonths(1), out point);
    }
}
