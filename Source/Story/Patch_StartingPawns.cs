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
    //  【这个文件解决什么问题】
    //
    //  剧本「天降之物」要求男主/女主的外貌、背景固定。XML 里已经写了
    //  <fixedChildBackstories> / <fixedAdultBackstories>，
    //  但玩家在选人界面点「随机」按钮时，那些固定值会被重新掷掉。
    //
    //  原因（三层，都验证过）：
    //    1. BackstoryDef 默认 requiresSpawnCategory = true，含义是
    //       "必须被某个 FactionDef 的 backstoryCategories 引用才会被收录"。
    //       我们的自定义分类没有任何派系引用 → 背景被 BackstoryDatabase 丢掉
    //       → fixed*Backstories 引用不到 → 回退全局随机池。
    //       【已修】Backstory_TianJiang.xml 里 4 个 Def 都加了
    //       <requiresSpawnCategory>false</requiresSpawnCategory>
    //    2. 「随机」按钮用的 PawnGenerationRequest 里 onlyUseForcedBackstories
    //       是 false，所以 fixed*Backstories 只被当"优先候选"，不是唯一答案。
    //       → 本文件用 Prefix 把它强行改成 true（见下面第一个补丁）
    //    3. GameComponentUpdate 只在 ProgramState.Playing（进了地图）时才被调用，
    //       选人界面是 ProgramState.Entry，那段时间我们的组件方法根本不跑。
    //       —— 查日志确认：日志里 "已把男主背景故事刷回" 一次都没出现过。
    //
    //  所以这里挂三个 Harmony 补丁，一层一层兜：
    //    A. Prefix  改 request —— 从源头上告诉游戏"只准用固定背景"
    //    B. Postfix 改结果   —— 生成完了再核对一遍
    //    C. 界面每帧兜底     —— 万一 A/B 都没赶上，画面刷新时补上
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 补丁 A（最根本的一道）：在游戏真正开始造小人之前，
    /// 把「只准用固定背景」这个开关打开。
    ///
    /// 【为什么这一道最有效】
    ///   RimWorld 决定"要不要尊重 fixedChildBackstories"的依据就是
    ///   PawnGenerationRequest.onlyUseForcedBackstories 这个布尔值。
    ///   它是 false 的时候，fixed*Backstories 只是"优先考虑"，随机数
    ///   一旦落到别处就会换掉；设成 true 之后，游戏**只**会从那几个
    ///   指定的背景里挑，随机怎么按都是同一个。
    ///
    /// 【为什么只对我们那两个 PawnKind 生效】
    ///   全局打开会影响到全世界所有小人的生成（包括敌人、商队、事件人物），
    ///   而那些 PawnKind 大多没有 fixed*Backstories，强制打开会导致
    ///   生成失败甚至红字。所以必须按 kindDef.defName 精确匹配。
    ///
    /// 【Harmony 入门注释 · 给接手的人】
    ///   Prefix  = 在原方法**执行之前**跑。
    ///   __0     = 原方法的第 1 个参数。加 ref 就能改它
    ///             （因为 PawnGenerationRequest 是 struct，不加 ref 改的是副本）。
    ///   用 __0 而不是写参数名，是为了不依赖原方法的参数叫什么 ——
    ///   RimWorld 版本更新改参数名时，写名字的补丁会静默失效，写 __0 不会。
    /// ══════════════════════════════════════════════════════════════════════
    [HarmonyPatch]
    public static class Patch_PawnGenerator_ForceBackstory
    {
        static MethodBase TargetMethod()
        {
            // 精确锁定 GeneratePawn(PawnGenerationRequest) —— 所有生成路径最终都汇到这里
            return AccessTools.Method(typeof(PawnGenerator), "GeneratePawn",
                                      new Type[] { typeof(PawnGenerationRequest) });
        }

        static bool Prepare()
        {
            return TargetMethod() != null;
        }

        static void Prefix(ref PawnGenerationRequest __0)
        {
            // 这个 request 是不是我们的两个模板？不是就什么都不做。
            // 【注】1.7 里这个字段叫 KindDef（不是 Kind、也不是 kindDef，
            //   名字写错会编译报 CS1061，逐个试过才确定）
            PawnKindDef kind = __0.KindDef;
            if (kind == null) return;

            string name = kind.defName;
            bool isHero = name == "TianJiang_Hero";
            bool isHeroine = name == "TianJiang_Heroine";
            if (!isHero && !isHeroine) return;

            // ★ 保险：只有那两个固定的背景 Def 真的加载出来了，才敢打开这个开关。
            //   否则游戏会发现"要求只用固定背景，但一个都没有"，直接生成失败。
            string childName = isHero ? "TianJiang_Hero_Childhood" : "TianJiang_Heroine_Childhood";
            string adultName = isHero ? "TianJiang_Hero_Adulthood" : "TianJiang_Heroine_Adulthood";
            if (DefDatabase<BackstoryDef>.GetNamedSilentFail(childName) == null) return;
            if (DefDatabase<BackstoryDef>.GetNamedSilentFail(adultName) == null) return;

            // ★ 核心的一行：让游戏只准用我们指定的背景
            __0.OnlyUseForcedBackstories = true;
        }
    }

    // ══════════════════════════════════════════════════════════════════════
    //  补丁 B：生成完了再核对一遍。
    //
    //  补丁 A 是"事前预防"，这个是"事后检查"。万一 A 没生效（比如某个
    //  路径绕过了 GeneratePawn(PawnGenerationRequest)，或者游戏改了内部流程），
    //  这里会把结果硬改回来。
    // ══════════════════════════════════════════════════════════════════════
    [HarmonyPatch]
    public static class Patch_PawnGenerator_GeneratePawn
    {
        static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(PawnGenerator), "GeneratePawn",
                                      new Type[] { typeof(PawnGenerationRequest) });
        }

        static bool Prepare()
        {
            return TargetMethod() != null;
        }

        // __result = 原方法的返回值（生成出来的 Pawn）
        static void Postfix(ref Pawn __result)
        {
            if (__result == null) return;
            if (__result.kindDef == null) return;
            if (__result.story == null) return;

            // 只认我们剧本里那两个模板，别的一律不碰
            string kind = __result.kindDef.defName;
            if (kind != "TianJiang_Hero" && kind != "TianJiang_Heroine") return;

            StoryProgress.EnforceBackstoryOnPawn(__result);
        }
    }

    // ══════════════════════════════════════════════════════════════════════
    //  补丁 C：选人界面每帧兜底。
    //
    //  【为什么需要它】前两个补丁只在"生成小人"那一刻生效。
    //  如果「随机」按钮走的是别的路（比如直接改已有 Pawn 的字段，
    //  而不重新生成），前两个就都赶不上。界面每帧刷一次，最笨但最稳。
    //
    //  【性能】每帧遍历 1~8 个小人做几次引用比较，开销可以忽略。
    // ══════════════════════════════════════════════════════════════════════
    [HarmonyPatch(typeof(Page_ConfigureStartingPawns), nameof(Page_ConfigureStartingPawns.DoWindowContents))]
    public static class Patch_Page_ConfigureStartingPawns_DoWindowContents
    {
        static bool Prepare()
        {
            return AccessTools.Method(typeof(Page_ConfigureStartingPawns), "DoWindowContents") != null;
        }

        static void Postfix(Window __instance)
        {
            // ★ 只有选人界面本体才干活。DoWindowContents 其实是基类 Window 的方法，
            //   不加这个判断的话**每个窗口**每帧都会白跑一次遍历。
            if (!(__instance is Page_ConfigureStartingPawns)) return;

            StoryProgress.EnforceHeroBackstoryDuringSetup();
        }
    }

    // ══════════════════════════════════════════════════════════════════════
    //  补丁 D：拦住"随机填背景"这个动作本身。
    //
    //  【为什么还需要它】补丁 A（改 request）和 B（改结果）实测都没管住
    //  选人界面的「随机」按钮 —— 说明它走的不是 GeneratePawn 那条路，
    //  而是直接调用 PawnBioAndNameGenerator 里的填充方法重掷背景。
    //  这里把那个方法本身挂上，重掷完立刻改回来。
    //
    //  【为什么要试多个签名】RimWorld 不同版本这个方法参数个数变过，
    //  写死一个签名万一不对，补丁会静默失效（Prepare 返回 false 就跳过）。
    //  所以下面逐个试，找到哪个能挂上就挂哪个，并在日志里报告结果 ——
    //  这样万一以后游戏又改了签名，日志里一眼能看到"没找到"。
    // ══════════════════════════════════════════════════════════════════════
    [HarmonyPatch]
    public static class Patch_FillBackstorySlot
    {
        private static MethodBase target;
        private static string targetDesc = "(未找到)";

        static MethodBase TargetMethod()
        {
            if (target != null) return target;

            // 候选方法名（RimWorld 1.6/1.7 用过的几个）
            string[] names = new string[]
            {
                "FillBackstorySlotShuffled",
                "FillBackstorySlotIfNeeded",
                "FillBackstorySlot",
            };

            // 候选签名：先试带 BackstorySlot 的（更精确），再试不带
            for (int i = 0; i < names.Length; i++)
            {
                MethodBase m = AccessTools.Method(
                    typeof(PawnBioAndNameGenerator), names[i],
                    new Type[] { typeof(Pawn), typeof(BackstorySlot) });
                if (m != null)
                {
                    target = m;
                    targetDesc = names[i] + "(Pawn, BackstorySlot)";
                    return target;
                }

                m = AccessTools.Method(
                    typeof(PawnBioAndNameGenerator), names[i],
                    new Type[] { typeof(Pawn) });
                if (m != null)
                {
                    target = m;
                    targetDesc = names[i] + "(Pawn)";
                    return target;
                }
            }

            return null;
        }

        static bool Prepare()
        {
            bool ok = TargetMethod() != null;
            if (ok)
            {
                Log.Message("[MiliraStory] 背景随机补丁已挂上：" + targetDesc);
            }
            else
            {
                // 不算致命错误：还有补丁 C / E 兜底，只是日志里留个记号
                Log.Warning("[MiliraStory] 没找到 PawnBioAndNameGenerator 的背景填充方法，"
                          + "补丁 D 未生效（补丁 C / E 仍会兜底）。");
            }
            return ok;
        }

        static void Postfix(Pawn __0)
        {
            if (__0 == null) return;
            StoryProgress.EnforceBackstoryOnPawn(__0);
        }
    }

    // ══════════════════════════════════════════════════════════════════════
    //  补丁 E：最终防线 —— 拦 background 字段的写入。
    //
    //  【思路】不管背景是被哪条代码路径改掉的（重新生成、随机重掷、
    //  别的 mod 动手），最终一定执行：
    //      pawn.story.Childhood = 某个BackstoryDef
    //      pawn.story.Adulthood = 某个BackstoryDef
    //  这是"所有改背景行为都必须经过"的唯一关口。
    //
    //  【属性 setter 的注入写法】
    //  Harmony 给属性 setter 注入时：
    //    · 原方法的参数固定命名为 value（C# 编译器生成的 set_XXX(XXX value)）
    //    · 必须加 ref 才能在写入前把它替换掉
    //    · __instance 是拥有该属性的对象（这里是 Pawn_StoryTracker）
    // ══════════════════════════════════════════════════════════════════════
    [HarmonyPatch]
    public static class Patch_StoryTracker_Childhood
    {
        static MethodBase TargetMethod()
        {
            return AccessTools.PropertySetter(typeof(Pawn_StoryTracker), "Childhood");
        }

        static bool Prepare()
        {
            bool ok = TargetMethod() != null;
            if (!ok)
            {
                Log.Warning("[MiliraStory] 找不到 Pawn_StoryTracker.Childhood 的 setter，"
                          + "补丁 E 的童年槽失效。");
            }
            return ok;
        }

        static void Prefix(Pawn_StoryTracker __instance, ref BackstoryDef value)
        {
            BackstoryGuard.InterceptSet(__instance, BackstorySlot.Childhood, ref value);
        }
    }

    [HarmonyPatch]
    public static class Patch_StoryTracker_Adulthood
    {
        static MethodBase TargetMethod()
        {
            return AccessTools.PropertySetter(typeof(Pawn_StoryTracker), "Adulthood");
        }

        static bool Prepare()
        {
            bool ok = TargetMethod() != null;
            if (!ok)
            {
                Log.Warning("[MiliraStory] 找不到 Pawn_StoryTracker.Adulthood 的 setter，"
                          + "补丁 E 的成年槽失效。");
            }
            return ok;
        }

        static void Prefix(Pawn_StoryTracker __instance, ref BackstoryDef value)
        {
            BackstoryGuard.InterceptSet(__instance, BackstorySlot.Adulthood, ref value);
        }
    }

    /// <summary>
    /// 补丁 E 的判断逻辑。抽成独立静态类，两个 setter 共用。
    /// </summary>
    public static class BackstoryGuard
    {
        /// <summary>
        /// 防重入标记。我们自己也会写 p.story.Childhood（补丁 B/C/D 都会写），
        /// 那次写入又会触发 setter、又进到拦截里 —— 不加这个标记会无限递归。
        /// </summary>
        [ThreadStatic] private static bool insideGuard;

        /// <summary>诊断日志只打一次，不然后面每帧打会把日志刷成几个 G。</summary>
        private static bool loggedHit = false;

        public static void InterceptSet(Pawn_StoryTracker tracker, BackstorySlot slot, ref BackstoryDef value)
        {
            if (insideGuard) return;
            if (tracker == null) return;

            Pawn owner = FindOwner(tracker);
            if (owner == null || owner.kindDef == null) return;

            // ★ 只在"还没被放进地图"的时候管 —— 也就是选人界面那段时间。
            //   进游戏之后小人已经 Spawned，那时玩家可能用 CharacterEditor
            //   之类的 mod 主动改角色，我们不该拦。
            //   （原先用 Current.ProgramState != ProgramState.Entry 判断，
            //   但万一某个版本选人阶段的状态值不是 Entry，整个补丁就静默失效了；
            //   用 Spawned 判断更贴本意，也不依赖枚举取值。）
            if (owner.Spawned) return;

            // 只认我们剧本里的模板，其它 PawnKind 一律不碰
            string wantName;
            switch (owner.kindDef.defName)
            {
                case "TianJiang_Hero":
                    wantName = (slot == BackstorySlot.Childhood)
                        ? "TianJiang_Hero_Childhood" : "TianJiang_Hero_Adulthood";
                    break;
                case "TianJiang_Heroine":
                    wantName = (slot == BackstorySlot.Childhood)
                        ? "TianJiang_Heroine_Childhood" : "TianJiang_Heroine_Adulthood";
                    break;
                default:
                    return;
            }

            BackstoryDef want = DefDatabase<BackstoryDef>.GetNamedSilentFail(wantName);
            if (want == null) return;      // Def 没加载出来就不动，避免把背景写成 null
            if (value == want) return;      // 已经是对的，放行

            if (!loggedHit)
            {
                loggedHit = true;
                Log.Message("[MiliraStory] 背景拦截生效：把 " + owner.kindDef.defName + " 的 "
                          + slot + " 从 '" + (value == null ? "null" : value.defName)
                          + "' 改回 '" + wantName + "'。");
            }

            insideGuard = true;
            try
            {
                value = want;               // ★ 核心：改掉即将写入的值
            }
            finally
            {
                insideGuard = false;
            }
        }

        /// <summary>
        /// 从 Pawn_StoryTracker 反查它属于哪个 Pawn。
        /// Pawn_StoryTracker 上没有 public 的 pawn 字段（试过 st.pawn 报 CS1061），
        /// 只能在候选列表里遍历比对引用。选人界面最多 8 个，开销可以忽略。
        /// </summary>
        private static Pawn FindOwner(Pawn_StoryTracker tracker)
        {
            GameInitData init = Find.GameInitData;
            if (init == null) return null;
            List<Pawn> pawns = init.startingAndOptionalPawns;
            if (pawns == null) return null;

            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p != null && p.story == tracker) return p;
            }
            return null;
        }
    }
}
