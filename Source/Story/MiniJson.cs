// ═══════════════════════════════════════════════════════════════════════
//  MiniJson.cs — 极简 JSON 解析器
// ───────────────────────────────────────────────────────────────────────
//  【为什么自己写一个 JSON 解析器？】
//  1.7（Waylith）引擎里虽然有 System.Text.Json.dll，但 mod 程序集引用它
//  在不同环境下可能加载失败。为了「进游戏一定能跑」，这里手写一个
//  约 200 行的解析器，零外部依赖 —— 只用到 System 和 System.Collections.Generic。
//
//  【支持什么】
//  完整的 JSON 语法：对象 {}、数组 []、字符串 "..."（含 \n \" \\ \uXXXX 转义）、
//  数字（整数/小数/负号/科学计数）、true / false / null。
//
//  【解析结果类型】
//  JSON 对象  → Dictionary<string, object>
//  JSON 数组  → List<object>
//  JSON 字符串 → string
//  JSON 数字  → double
//  true/false → bool
//  null       → null
//
//  【怎么取值】用下面的辅助方法，避免到处写强制类型转换：
//      JsonHelper.GetString(dict, "name", "默认值")
//      JsonHelper.GetInt(dict, "day", 0)
//      JsonHelper.GetList(dict, "nodes")
//
//  【给接手的人】如果你要改剧情，不需要动这个文件 —— 去改
//  Story/Story_Milira.json 就好。
// ═══════════════════════════════════════════════════════════════════════

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MiliraStory.Story
{
    /// <summary>
    /// 极简 JSON 解析器。用法：
    ///   object root = MiniJson.Parse(jsonText);
    ///   Dictionary&lt;string, object&gt; dict = root as Dictionary&lt;string, object&gt;;
    /// </summary>
    public static class MiniJson
    {
        /// <summary>
        /// 解析一段 JSON 文本。失败时返回 null，并通过 out error 给出错误原因
        /// （而不是抛异常 —— 这样 mod 里解析剧本出错时游戏不会崩，只会在日志里报错）。
        /// </summary>
        public static object Parse(string json, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(json))
            {
                error = "JSON 文本为空";
                return null;
            }

            try
            {
                int pos = 0;
                object result = ParseValue(json, ref pos);
                SkipWhitespace(json, ref pos);
                if (pos < json.Length)
                {
                    error = "JSON 解析结束后还有多余内容，位置 " + pos;
                    return null;
                }
                return result;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        // ── 内部：核心递归下降解析 ─────────────────────────────────────

        private static object ParseValue(string s, ref int pos)
        {
            SkipWhitespace(s, ref pos);
            if (pos >= s.Length) throw new Exception("JSON 意外结束");

            char c = s[pos];
            switch (c)
            {
                case '{': return ParseObject(s, ref pos);
                case '[': return ParseArray(s, ref pos);
                case '"': return ParseString(s, ref pos);
                case 't': Expect(s, ref pos, "true"); return true;
                case 'f': Expect(s, ref pos, "false"); return false;
                case 'n': Expect(s, ref pos, "null"); return null;
                default: return ParseNumber(s, ref pos);
            }
        }

        private static Dictionary<string, object> ParseObject(string s, ref int pos)
        {
            var dict = new Dictionary<string, object>();
            pos++; // 吃掉 '{'
            SkipWhitespace(s, ref pos);

            if (pos < s.Length && s[pos] == '}')
            {
                pos++;
                return dict;
            }

            while (true)
            {
                SkipWhitespace(s, ref pos);
                if (pos >= s.Length) throw new Exception("JSON 对象未闭合");
                if (s[pos] != '"') throw new Exception("JSON 对象的键必须是字符串，位置 " + pos);

                string key = ParseString(s, ref pos);
                SkipWhitespace(s, ref pos);
                if (pos >= s.Length || s[pos] != ':') throw new Exception("JSON 键后面缺少冒号，位置 " + pos);
                pos++; // 吃掉 ':'

                object val = ParseValue(s, ref pos);
                dict[key] = val;

                SkipWhitespace(s, ref pos);
                if (pos >= s.Length) throw new Exception("JSON 对象未闭合");
                if (s[pos] == ',') { pos++; continue; }
                if (s[pos] == '}') { pos++; return dict; }
                throw new Exception("JSON 对象里出现了意外字符 '" + s[pos] + "'，位置 " + pos);
            }
        }

        private static List<object> ParseArray(string s, ref int pos)
        {
            var list = new List<object>();
            pos++; // 吃掉 '['
            SkipWhitespace(s, ref pos);

            if (pos < s.Length && s[pos] == ']')
            {
                pos++;
                return list;
            }

            while (true)
            {
                object val = ParseValue(s, ref pos);
                list.Add(val);

                SkipWhitespace(s, ref pos);
                if (pos >= s.Length) throw new Exception("JSON 数组未闭合");
                if (s[pos] == ',') { pos++; continue; }
                if (s[pos] == ']') { pos++; return list; }
                throw new Exception("JSON 数组里出现了意外字符 '" + s[pos] + "'，位置 " + pos);
            }
        }

        private static string ParseString(string s, ref int pos)
        {
            pos++; // 吃掉开头的引号
            var sb = new StringBuilder();

            while (true)
            {
                if (pos >= s.Length) throw new Exception("JSON 字符串未闭合");
                char c = s[pos];

                if (c == '"')
                {
                    pos++;
                    return sb.ToString();
                }

                if (c == '\\')
                {
                    pos++;
                    if (pos >= s.Length) throw new Exception("JSON 转义符后意外结束");
                    char esc = s[pos];
                    switch (esc)
                    {
                        case '"':  sb.Append('"');  break;
                        case '\\': sb.Append('\\'); break;
                        case '/':  sb.Append('/');  break;
                        case 'b':  sb.Append('\b'); break;
                        case 'f':  sb.Append('\f'); break;
                        case 'n':  sb.Append('\n'); break;
                        case 'r':  sb.Append('\r'); break;
                        case 't':  sb.Append('\t'); break;
                        case 'u':
                            // \uXXXX —— 中文剧情文本常用这个，必须支持
                            if (pos + 4 >= s.Length) throw new Exception("JSON 的 \\u 转义不完整");
                            string hex = s.Substring(pos + 1, 4);
                            sb.Append((char)Convert.ToInt32(hex, 16));
                            pos += 4;
                            break;
                        default:
                            throw new Exception("未知的 JSON 转义符 \\" + esc);
                    }
                    pos++;
                    continue;
                }

                sb.Append(c);
                pos++;
            }
        }

        private static double ParseNumber(string s, ref int pos)
        {
            int start = pos;
            if (pos < s.Length && (s[pos] == '-' || s[pos] == '+')) pos++;
            while (pos < s.Length)
            {
                char c = s[pos];
                if ((c >= '0' && c <= '9') || c == '.' || c == 'e' || c == 'E' || c == '-' || c == '+')
                {
                    pos++;
                }
                else
                {
                    break;
                }
            }

            string num = s.Substring(start, pos - start);
            if (num.Length == 0) throw new Exception("JSON 数字格式错误，位置 " + start);

            double d;
            if (!double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                throw new Exception("JSON 数字无法解析：'" + num + "'");
            return d;
        }

        private static void Expect(string s, ref int pos, string literal)
        {
            if (pos + literal.Length > s.Length || s.Substring(pos, literal.Length) != literal)
                throw new Exception("JSON 期望 '" + literal + "'，位置 " + pos);
            pos += literal.Length;
        }

        private static void SkipWhitespace(string s, ref int pos)
        {
            while (pos < s.Length)
            {
                char c = s[pos];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                {
                    pos++;
                }
                else
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// 从解析结果里安全取值的辅助方法。
    /// 所有方法都不会抛异常 —— 找不到或类型不对时返回你给的默认值。
    /// 这样即使剧本 JSON 写错一个字段，游戏也不会崩，只是那处用默认值。
    /// </summary>
    public static class JsonHelper
    {
        /// <summary>把 object 当作字典取出来；不是字典就返回 null</summary>
        public static Dictionary<string, object> AsDict(object o)
        {
            return o as Dictionary<string, object>;
        }

        /// <summary>把 object 当作列表取出来；不是列表就返回 null</summary>
        public static List<object> AsList(object o)
        {
            return o as List<object>;
        }

        /// <summary>取字符串字段，缺失时返回 defaultValue</summary>
        public static string GetString(Dictionary<string, object> dict, string key, string defaultValue = null)
        {
            if (dict == null) return defaultValue;
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return defaultValue;
            return v as string ?? v.ToString();
        }

        /// <summary>取整数字段，缺失时返回 defaultValue</summary>
        public static int GetInt(Dictionary<string, object> dict, string key, int defaultValue = 0)
        {
            if (dict == null) return defaultValue;
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return defaultValue;
            if (v is double) return (int)(double)v;
            if (v is string)
            {
                int parsed;
                if (int.TryParse((string)v, out parsed)) return parsed;
            }
            return defaultValue;
        }

        /// <summary>取浮点字段，缺失时返回 defaultValue</summary>
        public static float GetFloat(Dictionary<string, object> dict, string key, float defaultValue = 0f)
        {
            if (dict == null) return defaultValue;
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return defaultValue;
            if (v is double) return (float)(double)v;
            return defaultValue;
        }

        /// <summary>取布尔字段，缺失时返回 defaultValue</summary>
        public static bool GetBool(Dictionary<string, object> dict, string key, bool defaultValue = false)
        {
            if (dict == null) return defaultValue;
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return defaultValue;
            if (v is bool) return (bool)v;
            return defaultValue;
        }

        /// <summary>取数组字段，缺失或类型不对时返回空列表</summary>
        public static List<object> GetList(Dictionary<string, object> dict, string key)
        {
            if (dict == null) return new List<object>();
            object v;
            if (!dict.TryGetValue(key, out v)) return new List<object>();
            var list = v as List<object>;
            return list ?? new List<object>();
        }

        /// <summary>取子对象字段，缺失或类型不对时返回 null</summary>
        public static Dictionary<string, object> GetDict(Dictionary<string, object> dict, string key)
        {
            if (dict == null) return null;
            object v;
            if (!dict.TryGetValue(key, out v)) return null;
            return v as Dictionary<string, object>;
        }
    }
}
