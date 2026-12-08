using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;
using UnityEngine;

namespace MiliraStory.Story
{
    // ══════════════════════════════════════════════════════════════════════
    //  【这个文件解决什么问题 —— 选人界面按「随机」会把男主整个换掉】
    //
    //  ═══ 真正的根因（2026-11-01 用诊断日志实测确认，不是猜的）═══
    //
    //  玩家在选人界面按「随机」时，游戏做的**不是**"重掷背景"，而是：
    //
    //      StartingPawnUtility.RandomizeInPlace(Pawn p)  →  返回一个【全新小人】
    //
    //  它的返回值类型是 Pawn —— 丢掉原来的小人，重新生成一个，再顶替列表里的位置。
    //  诊断日志抓到的现场（一字未改）：
    //
    //      随机前：[种族模板=TianJiang_Hero / 童年=TianJiang_Hero_Childhood / ...]
    //      随机后：[种族模板=Colonist     / 童年=DisplacedNoble67        / ...]
    //
    //  种族模板（PawnKindDef）整个从 TianJiang_Hero 变成了 Colonist。
    //  这就是为什么之前几轮全部失败 —— 我们一直在给"旧小人"做修正，
    //  而旧小人随后被整个丢弃：
    //
    //    · 拦 PawnGenerator.GeneratePawn 的 Postfix → 改完又被换掉
    //    · 拦 Pawn_StoryTracker.Childhood 的 setter → 改的是旧小人的背景
    //    · 每帧在界面上兜底                        → 只找 kindDef==TianJiang_Hero 的
    //                                                 才动手，可那时它已经是 Colonist 了
    //
    //  ═══ 修法：拦返回值，把身份按回去 ═══
    //
    //  ═══ 判据为什么用「随机前是不是我们的角色」，而不是「当前是不是天降剧本」═══
    //
    //  最初写的是 if (!StoryProgress.IsTianJiangScenario()) return;
    //  但那条路依赖 Find.Scenario 在选人界面阶段已经就绪，有不确定性。
    //  现在改成：**Prefix 记下"这次随机之前，这个人是不是 TianJiang_Hero"**，
    //  Postfix 里"是"就改回来。逻辑上更直接 ——
    //  随机按钮作用在某个小人身上，随机前是我们的人，随机后就该还是我们的人。
    //  这样完全不需要判断剧本，也就不会误伤别的剧本（别人那儿本来就没有 TianJiang_Hero）。
    //
    //  ═══ 为什么不干脆禁止随机 ═══
    //
    //  玩家按「随机」是想换长相和技能，这功能本身没毛病，不该拿走。
    //  我们只钉身份（模板 / 背景 / 年龄 / 性别 / 体型），长相与技能照旧随机。
    // ══════════════════════════════════════════════════════════════════════

    // ── 入口 1：RandomizeInPlace(Pawn) —— 诊断日志确认「随机」走的就是这条 ──

    /// <summary>
    /// 拦住「随机」按钮：它生成的新小人出门前被改回剧本指定的身份。
    ///
    /// 【为什么用 TargetMethod 而不是 [HarmonyPatch(type, "name")]】
    /// 后者要求写对参数类型；而方法签名在版本之间常有变动。
    /// 写 TargetMethod 可以精确按签名查找，找不到就返回 null，
    /// 让 Prepare 返回 false 安静跳过 —— 而不是让整个 PatchAll 抛异常，
    /// 连带把本 mod 其它补丁一起搞坏。
    /// </summary>
    [HarmonyPatch]
    public static class Patch_FixRandomize_RandomizeInPlace
    {
        static MethodBase TargetMethod()
        {
            MethodInfo m = AccessTools.Method(
                typeof(StartingPawnUtility),
                "RandomizeInPlace",
                new Type[] { typeof(Pawn) });

            if (m == null)
            {
                Log.Warning("[MiliraStory] 找不到 StartingPawnUtility.RandomizeInPlace(Pawn)，"
                          + "「随机」按钮的身份保护可能未生效。");
            }
            return m;
        }

        static bool Prepare()
        {
            return TargetMethod() != null;
        }

        // Prefix 在方法执行前跑，能拿到传入的那个 Pawn（原方法参数名就叫 p）。
        // 这里只做一件事：记下"这个人现在是不是 TianJiang_Hero"。
        static void Prefix(Pawn p, out bool __state)
        {
            __state = IsOurHero(p);
        }

        // ref Pawn __result —— Postfix 想改返回值，__result 必须加 ref 修饰，
        // 类型要和被拦方法的返回类型一致（这里都是 Pawn）。
        // __state 是 Prefix 通过 out 传过来、Postfix 接收的中间状态（Harmony 约定）。
        static void Postfix(ref Pawn __result, bool __state)
        {
            if (!__state) return;          // 随机前就不是我们的人 → 不管
            RandomizeFixer.Fix(__result);  // 随机前是 → 改回来
        }

        internal static bool IsOurHero(Pawn p)
        {
            return p != null && p.kindDef != null && p.kindDef.defName == RandomizeFixer.HERO_KIND;
        }
    }

    // ── 入口 2：RegenerateStartingPawnInPlace(Int32) —— 按索引换人 ──

    [HarmonyPatch]
    public static class Patch_FixRandomize_RegenerateInPlace
    {
        static MethodBase TargetMethod()
        {
            MethodInfo m = AccessTools.Method(
                typeof(StartingPawnUtility),
                "RegenerateStartingPawnInPlace",
                new Type[] { typeof(int) });

            if (m == null)
            {
                Log.Warning("[MiliraStory] 找不到 StartingPawnUtility.RegenerateStartingPawnInPlace(Int32)。");
            }
            return m;
        }

        static bool Prepare()
        {
            return TargetMethod() != null;
        }

        static void Prefix(int index, out bool __state)
        {
            __state = IsOurHeroAt(index);
        }

        static void Postfix(ref Pawn __result, bool __state)
        {
            if (!__state) return;
            RandomizeFixer.Fix(__result);
        }

        internal static bool IsOurHeroAt(int index)
        {
            Pawn p = RandomizeFixer.PawnAt(index);
            return Patch_FixRandomize_RandomizeInPlace.IsOurHero(p);
        }
    }

    // ── 入口 3：RandomizePawn(Int32) —— 无返回值，只能事后按索引捞出小人 ──

    [HarmonyPatch]
    public static class Patch_FixRandomize_RandomizePawn
    {
        static MethodBase TargetMethod()
        {
            MethodInfo m = AccessTools.Method(
                typeof(StartingPawnUtility),
                "RandomizePawn",
                new Type[] { typeof(int) });

            if (m == null)
            {
                Log.Warning("[MiliraStory] 找不到 StartingPawnUtility.RandomizePawn(Int32)。");
            }
            return m;
        }

        static bool Prepare()
        {
            return TargetMethod() != null;
        }

        // 参数名必须和原方法一致（诊断日志确认原名是 pawnIndex），
        // Harmony 才能把实参注入进来。
        static void Prefix(int pawnIndex, out bool __state)
        {
            __state = Patch_FixRandomize_RegenerateInPlace.IsOurHeroAt(pawnIndex);
        }

        static void Postfix(int pawnIndex, bool __state)
        {
            if (!__state) return;
            RandomizeFixer.Fix(RandomizeFixer.PawnAt(pawnIndex));
        }
    }

    // ══════════════════════════════════════════════════════════════════════
    //  核心修正逻辑
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 把被「随机」重掷出来的小人改回剧本指定的角色身份。
    ///
    /// 【设计原则】
    ///   · 只钉"开局条件"相关的字段：模板、背景、年龄、性别、体型。
    ///   · 长相（头发/脸/肤色）与技能**故意不碰** —— 那正是玩家按随机想换的东西。
    /// </summary>
    public static class RandomizeFixer
    {
        /// <summary>剧本指定的男主模板名。改剧本时同步改这里。</summary>
        public const string HERO_KIND = "TianJiang_Hero";

        /// <summary>剧本要求的年龄（男主 PawnKindDef 允许 24~32，取中间值）。</summary>
        public const float HERO_AGE = 28f;

        /// <summary>只在第一次生效时打日志，避免玩家点十次随机刷十行。</summary>
        private static bool loggedOnce = false;

        /// <summary>
        /// 从待选列表按索引取小人。取不到返回 null。
        /// 三道判空缺一不可 —— 主菜单阶段 Current.Game 是 null。
        /// </summary>
        public static Pawn PawnAt(int index)
        {
            if (Current.Game == null) return null;

            GameInitData init = Find.GameInitData;
            if (init == null) return null;

            List<Pawn> pawns = init.startingAndOptionalPawns;
            if (pawns == null) return null;
            if (index < 0 || index >= pawns.Count) return null;

            return pawns[index];
        }

        public static void Fix(Pawn p)
        {
            if (p == null) return;

            PawnKindDef targetKind = DefDatabase<PawnKindDef>.GetNamedSilentFail(HERO_KIND);
            if (targetKind == null)
            {
                Log.Warning("[MiliraStory] 找不到 PawnKindDef 'TianJiang_Hero'，随机保护无从下手。");
                return;
            }

            // 已经是我们的模板 → 只把背景按回去（背景可能被单独重掷过）
            if (p.kindDef != null && p.kindDef.defName == HERO_KIND)
            {
                StoryProgress.EnforceBackstoryOnPawn(p);
                return;
            }

            string wasKind = p.kindDef == null ? "(无)" : p.kindDef.defName;

            // ── 逐项修正。每项单独 try/catch：某一项失败不该拖累其它项 ──

            // ① 种族模板。
            //    p.kindDef 是可写字段（探针验证：p.kindDef = X 编译通过）。
            //    安全前提：Colonist 与 TianJiang_Hero 都是 Human 种族
            //    （两者都 ParentName 自 BasePlayerPawnKind，其 <race>Human</race>），
            //    所以换模板不会造成"人种和模板不匹配"。
            TryDo(delegate { p.kindDef = targetKind; }, "换回种族模板");

            // ② 背景故事（童年 + 成年两段）
            TryDo(delegate { StoryProgress.EnforceBackstoryOnPawn(p); }, "按回背景故事");

            // ③ 年龄。
            //    随机出来的 Colonist 通常只有 20 上下，而剧本模板要求 24~32。
            //    注意 AgeBiologicalYears 是**只读属性**（赋值报 CS0200），
            //    能写的是以 Tick 为单位的这两个。
            long targetTicks = (long)(HERO_AGE * GenDate.TicksPerYear);
            TryDo(delegate
            {
                p.ageTracker.AgeBiologicalTicks = targetTicks;
                p.ageTracker.AgeChronologicalTicks = targetTicks;
            }, "钉年龄");

            // ④ 性别。剧本要求男性（PawnKindDef 里 fixedGender=Male），
            //    但换 kindDef 不会自动改已生成小人的性别，得手动钉。
            TryDo(delegate { p.gender = Gender.Male; }, "钉性别");

            // ⑤ 体型。随机出来的可能是 Female 体型，性别改成男性后会显得很怪。
            TryDo(delegate
            {
                if (p.story != null && p.story.bodyType != null
                    && p.story.bodyType.defName == "Female")
                {
                    BodyTypeDef male = DefDatabase<BodyTypeDef>.GetNamedSilentFail("Male");
                    if (male != null) p.story.bodyType = male;
                }
            }, "修体型");

            // ⑥ 让游戏重画这个小人，不然界面贴图还是旧性别/旧体型。
            TryDo(delegate
            {
                if (p.Drawer != null && p.Drawer.renderer != null)
                {
                    p.Drawer.renderer.SetAllGraphicsDirty();
                }
            }, "刷新贴图");

            if (!loggedOnce)
            {
                loggedOnce = true;
                Log.Message("[MiliraStory] 「随机」身份保护已生效：把 " + wasKind
                          + " 改回了 " + HERO_KIND + "（背景 / 年龄 / 性别 / 体型一并钉死）。"
                          + "随机现在只会重掷长相与技能。");
            }
        }

        /// <summary>
        /// 执行一小段改动，失败只记一行警告，不影响后续步骤。
        /// 用匿名委托是为了让上面那串步骤读起来像清单。
        /// </summary>
        private static void TryDo(Action action, string what)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Log.Warning("[MiliraStory] 随机后修正「" + what + "」失败（已跳过，不影响开局）：" + e.Message);
            }
        }

        /// <summary>
        /// 离开选人界面时调一次，让下一次开局能重新打那行日志。
        /// 只影响日志，不影响功能。
        /// </summary>
        public static void ResetLogFlag()
        {
            loggedOnce = false;
        }
    }
}
