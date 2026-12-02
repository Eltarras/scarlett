using System;
using System.Collections.Generic;
using System.Text;

namespace Scarlett.Services.Library
{
    /// <summary>Minimal parser for Valve's KeyValues text format (.vdf / .acf).</summary>
    internal sealed class VdfNode
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, VdfNode> Children { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? Get(string key) => Values.TryGetValue(key, out var v) ? v : null;
        public VdfNode? Child(string key) => Children.TryGetValue(key, out var c) ? c : null;

        public static VdfNode Parse(string text)
        {
            int i = 0;
            var root = new VdfNode();
            ParseInto(root, text, ref i);
            return root;
        }

        private static void ParseInto(VdfNode node, string s, ref int i)
        {
            while (true)
            {
                var key = NextToken(s, ref i);
                if (key == null || key == "}") return;
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == '{')
                {
                    i++;
                    var child = new VdfNode();
                    ParseInto(child, s, ref i);
                    node.Children[key] = child;
                }
                else
                {
                    var value = NextToken(s, ref i);
                    if (value == null) return;
                    node.Values[key] = value;
                }
            }
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length)
            {
                if (char.IsWhiteSpace(s[i])) { i++; continue; }
                if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '/')
                {
                    while (i < s.Length && s[i] != '\n') i++;
                    continue;
                }
                break;
            }
        }

        private static string? NextToken(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) return null;
            if (s[i] == '}') { i++; return "}"; }
            if (s[i] == '"')
            {
                i++;
                var sb = new StringBuilder();
                while (i < s.Length && s[i] != '"')
                {
                    if (s[i] == '\\' && i + 1 < s.Length)
                    {
                        char n = s[i + 1];
                        sb.Append(n switch { 'n' => '\n', 't' => '\t', _ => n });
                        i += 2;
                        continue;
                    }
                    sb.Append(s[i++]);
                }
                i++; // closing quote
                return sb.ToString();
            }
            int start = i;
            while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != '{' && s[i] != '}') i++;
            return s[start..i];
        }
    }
}
