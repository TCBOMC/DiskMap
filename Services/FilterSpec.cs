using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DiskMap.Services;

/// <summary>SpaceSniffer-style filter expression: "*.mkv;>1gb;|*.tmp;\temp".</summary>
public sealed class FilterSpec
{
    private static readonly Regex SizeRe = new(@"^([0-9]+(?:\.[0-9]+)?)\s*(B|KB|MB|GB|TB)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static readonly FilterSpec Empty = new();

    public List<string> IncludeNames { get; } = new();
    public List<string> ExcludeNames { get; } = new();
    public List<string> IncludeDirs { get; } = new();
    public List<string> ExcludeDirs { get; } = new();
    public List<ulong> IncludeMinSize { get; } = new();
    public List<ulong> IncludeMaxSize { get; } = new();
    public List<ulong> ExcludeMinSize { get; } = new();
    public List<ulong> ExcludeMaxSize { get; } = new();

    public string Expression { get; private set; } = string.Empty;

    public bool IsEmpty =>
        IncludeNames.Count == 0 && ExcludeNames.Count == 0 &&
        IncludeDirs.Count == 0 && ExcludeDirs.Count == 0 &&
        IncludeMinSize.Count == 0 && IncludeMaxSize.Count == 0 &&
        ExcludeMinSize.Count == 0 && ExcludeMaxSize.Count == 0;

    public static FilterSpec Parse(string expr)
    {
        var spec = new FilterSpec { Expression = (expr ?? string.Empty).Trim() };
        if (spec.Expression.Length == 0) return Empty;
        foreach (string raw in spec.Expression.Split(';'))
        {
            string part = raw.Trim();
            if (part.Length == 0) continue;
            bool neg = part.StartsWith('|');
            string tok = (neg ? part[1..] : part).Trim();
            if (tok.Length == 0) continue;

            if (tok[0] == '\\' || tok[0] == '/')
            {
                string mask = tok.TrimStart('\\', '/');
                if (mask.Length > 0) (neg ? spec.ExcludeDirs : spec.IncludeDirs).Add(mask);
            }
            else if (tok[0] == '>' || tok[0] == '<' || tok[0] == '=')
            {
                string body;
                bool ge, le;
                if (tok.StartsWith(">="))
                {
                    ge = true; le = false; body = tok[2..];
                }
                else if (tok.StartsWith("<="))
                {
                    ge = false; le = true; body = tok[2..];
                }
                else if (tok[0] == '>')
                {
                    // >v means size >= v+1 for integer byte sizes
                    ge = true; le = false; body = tok[1..];
                    if (TryParseSize(body, out ulong vStrict))
                    {
                        ulong adj = vStrict == ulong.MaxValue ? vStrict : vStrict + 1;
                        AddSize(neg, spec, ge, le, adj);
                        continue;
                    }
                    body = string.Empty;
                }
                else if (tok[0] == '<')
                {
                    ge = false; le = true; body = tok[1..];
                    if (TryParseSize(body, out ulong vStrict))
                    {
                        ulong adj = vStrict == 0 ? 0 : vStrict - 1;
                        AddSize(neg, spec, ge, le, adj);
                        continue;
                    }
                    body = string.Empty;
                }
                else
                {
                    ge = true; le = true; body = tok[1..];
                }

                if (TryParseSize(body, out ulong val))
                    AddSize(neg, spec, ge, le, val);
            }
            else
            {
                (neg ? spec.ExcludeNames : spec.IncludeNames).Add(tok);
            }
        }
        return spec.IsEmpty ? Empty : spec;
    }

    private static void AddSize(bool neg, FilterSpec spec, bool ge, bool le, ulong val)
    {
        if (ge) (neg ? spec.ExcludeMinSize : spec.IncludeMinSize).Add(val);
        if (le) (neg ? spec.ExcludeMaxSize : spec.IncludeMaxSize).Add(val);
    }

    public static ulong? ParseSizeText(string text)
        => TryParseSize(text, out ulong v) ? v : null;

    private static bool TryParseSize(string text, out ulong value)
    {
        value = 0;
        var m = SizeRe.Match(text.Trim());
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
            _ => 1d
        };
        double result = n * mul;
        if (result >= ulong.MaxValue) value = ulong.MaxValue;
        else value = (ulong)Math.Round(result);
        return true;
    }

    public bool FileMatches(string name, ulong size)
    {
        if (IncludeNames.Count > 0)
        {
            bool any = false;
            for (int i = 0; i < IncludeNames.Count; i++)
                if (WildcardMatch(IncludeNames[i], name)) { any = true; break; }
            if (!any) return false;
        }
        for (int i = 0; i < ExcludeNames.Count; i++)
            if (WildcardMatch(ExcludeNames[i], name)) return false;
        for (int i = 0; i < IncludeMinSize.Count; i++)
            if (size < IncludeMinSize[i]) return false;
        for (int i = 0; i < IncludeMaxSize.Count; i++)
            if (size > IncludeMaxSize[i]) return false;
        for (int i = 0; i < ExcludeMinSize.Count; i++)
            if (size >= ExcludeMinSize[i]) return false;
        for (int i = 0; i < ExcludeMaxSize.Count; i++)
            if (size <= ExcludeMaxSize[i]) return false;
        return true;
    }

    public bool DirExcluded(string name)
    {
        for (int i = 0; i < ExcludeDirs.Count; i++)
            if (WildcardMatch(ExcludeDirs[i], name)) return true;
        return false;
    }

    public bool DirMatchesInclude(string name)
    {
        for (int i = 0; i < IncludeDirs.Count; i++)
            if (WildcardMatch(IncludeDirs[i], name)) return true;
        return false;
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
}
