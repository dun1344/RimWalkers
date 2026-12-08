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
    //  【这个文件是干什么的 —— 诊断用的补丁，不改任何游戏行为】
    //
    //  目的：搞清楚"玩家按『随机』时，代码到底走了哪条路"。
    //
    //  做法：在几个候选入口上各挂一个"只观察、不修改"的补丁，
    //        谁被调用了就在日志里留一行。跑一次选人界面，
    //        看日志里出现了哪些行，就知道下一步该挂在哪里。
    //
    //  为什么挂三个而不是一个：
    //    前几轮我分别猜过"生成小人"和"写背景"两个层，都没抓住。
    //    与其继续猜，不如一次把三个候选入口都挂上，
    //    让游戏自己告诉我们答案。
    //
    //  怎么读日志：搜 [MiliraStory-DIAG] 前缀。
    // ══════════════════════════════════════════════════════════════════════

    // ── 入口 1：选人界面的绘制方法 ────────────────────────────────────
    // DoWindowContents 是 Window 的抽象方法，Page_ConfigureStartingPawns 实现了它。
    // 显式写死参数类型 new Type[]{ typeof(Rect) }，避免 Harmony 自己去找重载时找不到。
    [HarmonyPatch]
    public static class Diag_Page_DoWindowContents
    {
        static MethodBase TargetMethod()
        {
            MethodInfo m = AccessTools.Method(
                typeof(Page_ConfigureStartingPawns),
                "DoWindowContents",
                new Type[] { typeof(Rect) });

            if (m == null)
            {
                Log.Warning("[MiliraStory-DIAG] 入口1 未挂上：找不到 Page_ConfigureStartingPawns.DoWindowContents(Rect)");
            }
            return m;
        }

        static bool Prepare()
        {
            return TargetMethod() != null;
        }

        static void Postfix()
        {
            DiagDump.LogPageState("入口1-选人界面绘制");
        }
    }

    // ── 入口 2：窗口绘制的通用入口 ───────────────────────────────────
    // 比入口 1 更底层：所有 Window 都从这里过一遍。
    // 好处是即使 Page_ConfigureStartingPawns 的方法没被 Harmony 挂上，
    // 只要窗口在屏幕上画，这里就一定会被调用。
    [HarmonyPatch(typeof(Window), "WindowOnGUI")]
    public static class Diag_Window_OnGUI
    {
        static bool Prepare()
        {
            MethodInfo m = AccessTools.Method(typeof(Window), "WindowOnGUI");
            if (m == null)
            {
                Log.Warning("[MiliraStory-DIAG] 入口2 未挂上：找不到 Window.WindowOnGUI");
                return false;
            }
            return true;
        }

        static void Postfix(Window __instance)
        {
            if (!(__instance is Page_ConfigureStartingPawns)) return;
            DiagDump.LogPageState("入口2-窗口通用绘制");
        }
    }

    // ── 入口 3：随机函数本身 ─────────────────────────────────────────
    // StartingPawnUtility 上这几个方法名都是从 Assembly-CSharp.dll 里捞出来的。
    // 用 TargetMethod 逐个试签名（参数类型猜不中也没关系，试到哪个算哪个），
    // 并且把找到的那个签名打进日志 —— 这行日志本身就是重要情报。
    [HarmonyPatch]
    public static class Diag_Randomize
    {
        private static MethodBase target;
        private static string targetDesc = "(未找到)";

        static MethodBase TargetMethod()
        {
            // 候选方法名：按"最可能是随机按钮调用的"排序
            string[] names =
            {
                "RandomizeInPlace",
                "RandomizeCharacter",
                "RegenerateStartingPawnInPlace",
                "NewGeneratedStartingPawn"
            };

            // 候选签名：无参数 / (Pawn) / (Pawn, bool) / (Pawn, PawnGenerationRequest)
            Type[][] shapes = new Type[][]
            {
                new Type[0],
                new Type[] { typeof(Pawn) },
                new Type[] { typeof(Pawn), typeof(bool) },
                new Type[] { typeof(Pawn), typeof(PawnGenerationRequest) },
                new Type[] { typeof(Pawn), typeof(PawnGenerationContext) },
            };

            for (int i = 0; i < names.Length; i++)
            {
                for (int j = 0; j < shapes.Length; j++)
                {
                    MethodInfo m = AccessTools.Method(typeof(StartingPawnUtility), names[i], shapes[j]);
                    if (m == null) continue;

                    target = m;
                    targetDesc = "StartingPawnUtility." + names[i] + "(" + DescribeParams(shapes[j]) + ")";
                    Log.Message("[MiliraStory-DIAG] 入口3 已挂上：" + targetDesc);
                    return m;
                }
            }

            Log.Warning("[MiliraStory-DIAG] 入口3 未挂上：StartingPawnUtility 上没有匹配的随机方法（入口1/2 仍在观察）");
            return null;
        }

        static bool Prepare()
        {
            return TargetMethod() != null;
        }

        static void Prefix()
        {
            DiagDump.LogPageState("入口3-随机前 " + targetDesc);
        }

        static void Postfix()
        {
            DiagDump.LogPageState("入口3-随机后 " + targetDesc);
        }

        private static string DescribeParams(Type[] ts)
        {
            if (ts == null || ts.Length == 0) return "";
            string s = "";
            for (int i = 0; i < ts.Length; i++)
            {
                if (i > 0) s += ", ";
                s += ts[i].Name;
            }
            return s;
        }
    }
}
