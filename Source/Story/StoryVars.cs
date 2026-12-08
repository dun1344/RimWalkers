// ═══════════════════════════════════════════════════════════════════════
//  StoryVars.cs — 剧情文本里的占位符替换
// ───────────────────────────────────────────────────────────────────────
//  【为什么需要这个】
//  男主（也就是玩家操控的主角）名字是**随机生成、玩家可以自己改**的。
//  但剧本文本是死的，写"张三说"就会永远是张三。
//  所以我们在 JSON 里写 {主角}，运行时再换成他真正的名字。
//
//  【支持哪些占位符】
//      {主角}   {hero}             → 男主的名字（短名，比如"李四"）
//      {全名}   {heroname}         → 男主的完整姓名（"李四·某某"）
//      {女主}   {heroine}          → 女主的名字
//      {女主全名}                  → 女主的完整姓名
//
//  写错名字会怎样？→ 原样保留不替换，也不会报错。
//  角色还没出现/已经死了会怎样？→ 退化成"你"/"她"，句子读起来仍然通顺。
//
//  【给接手的人】
//  想加新占位符（比如 {殖民地名}）→ 在 Resolve() 的 switch 里加一个 case。
// ═══════════════════════════════════════════════════════════════════════

using System.Text;
using System.Text.RegularExpressions;
using Verse;

namespace MiliraStory.Story
{
    /// <summary>
    /// 剧情文本的占位符解析器。全部静态方法，无状态。
    /// </summary>
    public static class StoryVars
    {
        /// <summary>
        /// 匹配 {xxx} 这种花括号占位符。
        /// （和黑龙 mod 的 Dialog_CustomDisplay.FormatDescription 用的是同一个正则）
        /// </summary>
        private static readonly Regex PlaceholderRegex = new Regex(@"\{(.+?)\}");

        /// <summary>
        /// 把文本里的 {主角} / {女主} 之类换成真正的名字。
        /// 一个人都找不到时返回空串，调用方自己决定怎么兜底。
        /// </summary>
        public static string Resolve(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return raw;

            // 没装花括号就直接返回，省一次正则
            if (raw.IndexOf('{') < 0) return raw;

            return PlaceholderRegex.Replace(raw, new MatchEvaluator(ReplaceOne));
        }

        /// <summary>正则回调：拿到 "主角" 这种键，返回替换后的文字</summary>
        private static string ReplaceOne(Match m)
        {
            // m.Groups[1] 是花括号里面的内容
            string key = m.Groups[1].Value.Trim();

            switch (key)
            {
                // ── 男主 ──
                case "主角":
                case "hero":
                case "HERO":
                    return HeroShortName();

                case "全名":
                case "主角全名":
                case "heroname":
                    return HeroFullName();

                // ── 女主 ──
                case "女主":
                case "heroine":
                case "HEROINE":
                    return HeroineShortName();

                case "女主全名":
                case "heroinename":
                    return HeroineFullName();

                // ── 认不出来的键：原样保留 ──
                // 这样写错了能一眼在游戏里看出来，而不是悄悄变成空白
                default:
                    return m.Value;
            }
        }

        // ── 具体取值 ───────────────────────────────────────────────────

        private static string HeroShortName()
        {
            Pawn p = StoryProgress.GetMainCharacterCached();
            if (p == null || p.Name == null) return "你";   // 主角没了 → 用"你"兜底
            return p.Name.ToStringShort;
        }

        private static string HeroFullName()
        {
            Pawn p = StoryProgress.GetMainCharacterCached();
            if (p == null || p.Name == null) return "你";
            return p.Name.ToStringFull;
        }

        private static string HeroineShortName()
        {
            Pawn p = StoryProgress.GetHeroineCached();
            if (p == null || p.Name == null) return "她";
            return p.Name.ToStringShort;
        }

        private static string HeroineFullName()
        {
            Pawn p = StoryProgress.GetHeroineCached();
            if (p == null || p.Name == null) return "她";
            return p.Name.ToStringFull;
        }
    }
}
