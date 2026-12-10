// ═══════════════════════════════════════════════════════════════════════
//  StoryPortrait.cs — 立绘的"表情差分"解析
// ───────────────────────────────────────────────────────────────────────
//  【这个文件解决什么问题】
//  galgame 里同一个角色有好几种表情：平静、微笑、害羞、哭……
//  如果每个表情都当成一张独立的、跟节点一一对应的图去写，剧情 JSON 里
//  就会变成 "portrait": "Story/heroine_sailin_shy" 这样每句都写全路径。
//  角色一多、表情一多，路径就成了复制粘贴的灾难，写错一个字就是黑屏。
//
//  所以拆成两层：
//    portrait   ← 角色（谁），只写底图路径：Story/heroine_sailin
//    expression ← 表情（什么表情），只写一个词：shy
//  实际去找的图 = Story/heroine_sailin_shy
//
//  【回退链 —— 这就是为什么美术不用一次画全】
//    1. 先找 <底图>_<表情>
//    2. 找不到就退回 <底图>（当作"这张图还没画这个表情"）
//    3. 底图也没有 → 不显示立绘（剧情照常跑，只是没有人物）
//  一条链下来，美术可以先把底图画出来，表情一张张补，中间任何时候
//  游戏都不会崩、不会紫粉方格，只是表情暂时共用一张脸。
//
//  【底图就是 normal】
//    不写 expression 等同于 normal，直接找底图。
//    所以老剧情（134 节点里那 36 句）一个字都不用改就能出图。
//
//  【给接手的人】
//    想加表情 → 不用改这个文件，直接在 JSON 里写新词 + 让美术按
//    <底图>_<新词>.png 出图。KNOWN_EXPRESSIONS 只是一份"推荐清单"，
//    校验脚本会拿它提示"这个词不在推荐列表里"，但不会拦住你。
// ═══════════════════════════════════════════════════════════════════════

using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimWalkers.Story
{
    /// <summary>
    /// 立绘贴图的解析器：把（角色底图, 表情）翻译成实际要读的贴图路径，
    /// 并按「差分 → 底图 → 空」的顺序回退。
    /// </summary>
    public static class StoryPortrait
    {
        /// <summary>不写 expression 时的默认表情。它等同于"读底图"。</summary>
        public const string DEFAULT_EXPRESSION = "normal";

        /// <summary>
        /// 推荐表情清单。**这只是给美术和校验脚本看的建议，不是硬限制。**
        ///
        /// 选这 12 个的理由：它们覆盖了 galgame 里 95% 的台词情绪，
        /// 而且大多只需要换五官（差分），不必重画身体。
        ///
        /// 【当前剧本实际用到的】见 docs/美术需求清单.md 自动生成的那份，
        /// 别照着这张表全画 —— 只画剧情里出现过的。
        /// </summary>
        public static readonly string[] KNOWN_EXPRESSIONS = new string[]
        {
            "normal",   // 平静（= 底图）
            "smile",    // 微笑
            "happy",    // 开心/大笑
            "shy",      // 害羞/脸红
            "sad",      // 难过
            "cry",      // 哭
            "angry",    // 生气
            "annoyed",  // 不耐烦/嫌弃
            "surprise", // 惊讶
            "serious",  // 认真/冷峻
            "pain",     // 疼痛/受伤
            "tired",    // 疲惫
        };

        /// <summary>
        /// 已经报过"缺图"的路径，只报一次。
        ///
        /// 【为什么用 List 不用 HashSet】
        ///  本机是手工 csc 编译（见 tools/build.sh），HashSet&lt;T&gt; 会同时命中
        ///  System.Core 和 System.Private.CoreLib 两份定义，报 CS0433 二义性。
        ///  这个列表最多十几条，List.Contains 的开销可以忽略。
        ///
        /// 【为什么是 static】
        ///  只存路径字符串、不含任何存档数据；同一个角色在多个窗口里缺图，
        ///  报一次就够。安全。
        /// </summary>
        private static readonly List<string> warnedPaths = new List<string>();

        /// <summary>
        /// 把表情词归一化：去首尾空白、转小写。
        /// 写 "Shy" / " shy " 都认，免得因为大小写黑屏又查半天。
        /// </summary>
        public static string NormalizeExpression(string expression)
        {
            if (string.IsNullOrEmpty(expression)) return "";
            string e = expression.Trim().ToLowerInvariant();
            return e == DEFAULT_EXPRESSION ? "" : e;
        }

        /// <summary>这个词是不是推荐清单里的（给校验脚本/日志用，不参与运行逻辑）</summary>
        public static bool IsKnownExpression(string expression)
        {
            string e = NormalizeExpression(expression);
            if (e.Length == 0) return true; // 空 = normal，合法
            for (int i = 0; i < KNOWN_EXPRESSIONS.Length; i++)
            {
                if (KNOWN_EXPRESSIONS[i] == e) return true;
            }
            return false;
        }

        /// <summary>
        /// 实际要读的差分图路径。表情为空时返回底图本身（也就是 null）。
        ///
        /// 注意：这只是"首选路径"，不代表文件一定存在 ——
        /// 找图走 <see cref="Load"/>，那里才有回退。
        /// </summary>
        public static string DiffPath(string basePath, string expression)
        {
            if (string.IsNullOrEmpty(basePath)) return null;
            string e = NormalizeExpression(expression);
            if (e.Length == 0) return null;
            return basePath + "_" + e;
        }

        /// <summary>
        /// 读贴图。找不到差分就退回底图，底图也没有就返回 null（不显示立绘）。
        /// **永不抛异常** —— 缺图绝不能变成剧情崩溃。
        /// </summary>
        /// <param name="basePath">角色底图路径，如 "Story/heroine_sailin"</param>
        /// <param name="expression">表情词，如 "shy"；空 / normal = 用底图</param>
        public static Texture2D Load(string basePath, string expression)
        {
            if (string.IsNullOrEmpty(basePath)) return null;

            string diff = DiffPath(basePath, expression);
            if (diff != null)
            {
                // 第二个参数 false = 找不到时不要往日志里刷红字
                Texture2D tex = ContentFinder<Texture2D>.Get(diff, false);
                if (tex != null) return tex;

                WarnOnce("expr:" + diff,
                    "[RimWalkers] 表情差分缺失，回退底图：" + diff + "（底图 " + basePath + "）");
            }

            Texture2D baseTex = ContentFinder<Texture2D>.Get(basePath, false);
            if (baseTex == null)
            {
                WarnOnce("base:" + basePath,
                    "[RimWalkers] 立绘缺失（不影响运行）：" + basePath);
            }
            return baseTex;
        }

        /// <summary>同一条日志只打一次，避免 134 个节点刷满控制台。</summary>
        private static void WarnOnce(string key, string message)
        {
            if (warnedPaths.Contains(key)) return;
            warnedPaths.Add(key);
            Log.Message(message);
        }
    }
}
