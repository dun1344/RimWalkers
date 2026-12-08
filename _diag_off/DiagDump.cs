using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Verse;
using RimWorld;
using HarmonyLib;

namespace MiliraStory.Story
{
    // ══════════════════════════════════════════════════════════════════════
    //  【这个文件是干什么的 —— 诊断工具，不参与游戏逻辑】
    //
    //  为什么需要它：
    //    我们花了好几轮都没修好「选人界面按『随机』背景会变」这个问题。
    //    盲猜下去只会继续浪费时间，所以这里做两件事，把真相打到日志里：
    //
    //      ① 启动时用反射，把几个关键类的**真实方法签名**列进日志
    //         （参数叫什么、什么类型、是不是静态/虚方法）。
    //         有了它，"该把 Harmony 补丁挂到哪个方法上"就不用猜了。
    //
    //      ② 选人界面每帧检查一次"待选小人列表"，一旦列表内容变化
    //         （玩家按了「随机」，小人被重掷），立刻把变化前后打出来。
    //         这样能直接看到：按随机之后 kindDef 变了没、背景换成了什么。
    //
    //  怎么找日志：
    //    游戏日志里搜 [MiliraStory-DIAG] 这个前缀。
    //
    //  ⚠ 诊断输出只在内容「变化」时打印，不会每帧刷屏。
    //    bug 修完之后想关掉它：把文件顶部 DIAG_ENABLED 改成 false 即可。
    // ══════════════════════════════════════════════════════════════════════

    [StaticConstructorOnStartup]
    public static class DiagDump
    {
        /// <summary>改成 false 就完全停止诊断输出（不影响游戏）。</summary>
        public const bool DIAG_ENABLED = true;

        private const string TAG = "[MiliraStory-DIAG] ";

        /// <summary>上一次打印过的"小人列表指纹"，用来判断内容有没有变。</summary>
        private static string lastFingerprint = "";

        /// <summary>是否已经打过一次签名普查（只打一次，避免读档后重复）。</summary>
        private static bool signaturesDumped = false;

        // ── 启动时机 ───────────────────────────────────────────────────
        // [StaticConstructorOnStartup] = 所有 Def 加载完、游戏刚起来时跑一次。
        // 这里不能抛异常（会让启动卡住），所以整体包 try/catch。
        static DiagDump()
        {
            if (!DIAG_ENABLED) return;
            try
            {
                DumpSignatures();
            }
            catch (Exception e)
            {
                Log.Error(TAG + "签名普查失败（不影响游戏）：" + e);
            }
        }

        // ── ① 签名普查 ────────────────────────────────────────────────

        private static void DumpSignatures()
        {
            if (signaturesDumped) return;
            signaturesDumped = true;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine(TAG + "══════ 反射签名普查（给开发者看，普通玩家可以忽略）══════");

            // 这四个类和"选小人 / 掷背景"直接相关
            DumpMethods(sb, typeof(StartingPawnUtility));
            DumpMethods(sb, typeof(Page_ConfigureStartingPawns));
            DumpMethods(sb, typeof(PawnBioAndNameGenerator));

            // PawnKindDef 上到底有哪些"背景"相关的成员，可写吗
            sb.AppendLine(TAG + "-- PawnKindDef 上所有名字含 backstory 的成员 --");
            FieldInfo[] kdFields = typeof(PawnKindDef).GetFields(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            for (int i = 0; i < kdFields.Length; i++)
            {
                if (kdFields[i].Name.ToLowerInvariant().Contains("backstory"))
                {
                    sb.AppendLine(TAG + "   [字段] " + kdFields[i].FieldType.Name + " " + kdFields[i].Name);
                }
            }
            PropertyInfo[] kdProps = typeof(PawnKindDef).GetProperties(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            for (int i = 0; i < kdProps.Length; i++)
            {
                if (kdProps[i].Name.ToLowerInvariant().Contains("backstory"))
                {
                    sb.AppendLine(TAG + "   [属性] " + kdProps[i].PropertyType.Name + " " + kdProps[i].Name);
                }
            }

            // Pawn_StoryTracker 的 Childhood / Adulthood：属性能不能写、背后字段叫什么
            sb.AppendLine(TAG + "-- Pawn_StoryTracker 的 Childhood / Adulthood --");
            DumpOneBackstorySlot(sb, "Childhood");
            DumpOneBackstorySlot(sb, "Adulthood");

            Log.Message(sb.ToString());
        }

        private static void DumpOneBackstorySlot(StringBuilder sb, string name)
        {
            PropertyInfo p = typeof(Pawn_StoryTracker).GetProperty(
                name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            bool hasSetter = p != null && p.GetSetMethod(true) != null;
            bool hasGetter = p != null && p.GetGetMethod(true) != null;

            FieldInfo f = typeof(Pawn_StoryTracker).GetField(
                name.ToLowerInvariant(),
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            sb.AppendLine(TAG + "   " + name
                + "  可读=" + hasGetter
                + "  可写=" + hasSetter
                + "  私有字段=" + (f == null ? "无" : f.Name));
        }

        private static void DumpMethods(StringBuilder sb, Type t)
        {
            sb.AppendLine(TAG + "-- " + t.Name + " 自己声明的方法 --");

            // GetDeclaredMethods 只列这个类自己声明的，不含继承来的。
            // 注意：它返回的是 List<MethodInfo>，不是数组。
            List<MethodInfo> ms = AccessTools.GetDeclaredMethods(t);
            for (int i = 0; i < ms.Count; i++)
            {
                MethodInfo m = ms[i];

                // 编译器生成的 λ / 局部函数（名字带 <> 的）不关心
                if (m.Name.StartsWith("<")) continue;

                sb.Append(TAG).Append("   ").Append(m.IsStatic ? "static " : "");
                if (m.IsVirtual) sb.Append("virtual ");
                sb.Append(m.ReturnType.Name).Append(' ').Append(m.Name).Append('(');

                ParameterInfo[] ps = m.GetParameters();
                for (int j = 0; j < ps.Length; j++)
                {
                    if (j > 0) sb.Append(", ");
                    sb.Append(ps[j].ParameterType.Name);
                    if (!string.IsNullOrEmpty(ps[j].Name)) sb.Append(' ').Append(ps[j].Name);
                }
                sb.AppendLine(")");
            }
        }

        // ── ② 选人界面状态跟踪 ───────────────────────────────────────

        /// <summary>
        /// 把"待选小人列表"的当前内容打进日志 —— 只在内容变化时打。
        ///
        /// 【为什么要按"变化"打】
        ///   这个方法是每帧被调用的。如果每次都打，一秒 60 行，
        ///   日志会被淹掉，反而看不见真正有用的那一行。
        ///
        /// 【怎么读输出】
        ///   正常情况下应该一直看到：
        ///     [TianJiang_Hero / TianJiang_Hero_Childhood / TianJiang_Hero_Adulthood]
        ///   如果按了「随机」之后变成别的（比如 Colonist / 某个官方背景），
        ///   那就是问题现场 —— 把这一行发出来就能定位。
        /// </summary>
        /// <param name="where">标记调用来源，方便看出是哪一层先发现变化的。</param>
        public static void LogPageState(string where)
        {
            if (!DIAG_ENABLED) return;

            // 主菜单等阶段没有游戏实例，直接返回
            if (Current.Game == null) return;

            GameInitData init = Find.GameInitData;
            if (init == null) return;

            List<Pawn> pawns = init.startingAndOptionalPawns;
            if (pawns == null || pawns.Count == 0) return;

            StringBuilder sb = new StringBuilder();
            sb.Append(where).Append(" 待选小人 ").Append(pawns.Count).Append(" 个：");

            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null)
                {
                    sb.Append(" [空位]");
                    continue;
                }

                sb.Append(" [种族模板=").Append(p.kindDef == null ? "?" : p.kindDef.defName);

                if (p.story == null)
                {
                    sb.Append(" / 无story");
                }
                else
                {
                    sb.Append(" / 童年=").Append(p.story.Childhood == null ? "无" : p.story.Childhood.defName);
                    sb.Append(" / 成年=").Append(p.story.Adulthood == null ? "无" : p.story.Adulthood.defName);
                }

                sb.Append(']');
            }

            string fingerprint = sb.ToString();

            // 内容和上一次一模一样 → 不重复打
            if (string.Equals(fingerprint, lastFingerprint, StringComparison.Ordinal)) return;

            lastFingerprint = fingerprint;
            Log.Message(TAG + fingerprint);
        }

        /// <summary>
        /// 把上一次记录的指纹清掉，让下一次 LogPageState 一定会打出来。
        /// 离开选人界面时调一次，这样下一局开局不会因为"指纹没变"而漏打。
        /// </summary>
        public static void ResetFingerprint()
        {
            lastFingerprint = "";
        }
    }
}
