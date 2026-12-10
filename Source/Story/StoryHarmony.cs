using System;
using HarmonyLib;
using Verse;

namespace RimWalkers.Story
{
    /// <summary>
    /// Harmony 补丁的启动入口。
    ///
    /// 【为什么需要这个类】
    ///   Harmony 的补丁类（上面那个 [HarmonyPatch] 标记的）本身只是"说明书"，
    ///   游戏不会自动去读。必须有人在启动时主动调一次
    ///   Harmony.PatchAll(程序集)，Harmony 才会扫描整个 DLL、
    ///   把所有带 [HarmonyPatch] 的类真正挂到目标方法上。
    ///
    /// 【[StaticConstructorOnStartup] 是什么】
    ///   RimWorld 的标记。任何带这个标记的类，它的静态构造函数
    ///   会在"所有 Def 加载完、游戏刚起来"的那一刻被调用一次。
    ///   这是 mod 里做全局初始化的标准时机 —— 因为这时候
    ///   DefDatabase 已经填满了，不会出现"改半天 Def 还没加载"的问题。
    ///
    ///   ⚠️ 静态构造函数里**不能**抛异常：那会让整个启动卡住。
    ///   所以这里包了 try/catch，出错只打日志、让游戏照常跑。
    /// </summary>
    [StaticConstructorOnStartup]
    public static class StoryHarmony
    {
        /// <summary>Harmony 实例的唯一标识。约定用 mod 的 packageId，避免和别的 mod 撞车。</summary>
        public const string HARMONY_ID = "RimWalkers.Framework";

        /// <summary>
        /// 启动时创建的那个 Harmony 实例。
        ///
        /// 【为什么要留着它】
        ///  Harmony 规定"同一个 id 只能有一个实例，重复 new 会抛异常"，
        ///  所以我们不能在别处再 new 一个。
        ///  但有些补丁需要"运行中才决定挂不挂"（比如诊断工具、
        ///  或者以后想做"剧本里写了才启用"的功能），
        ///  那时候得有个现成的实例用 —— 于是这里把创建好的存起来，对外提供 GetHarmony()。
        /// </summary>
        private static Harmony harmonyInstance;

        static StoryHarmony()
        {
            try
            {
                // 1. 建一个 Harmony 实例。同一个 id 只能有一个实例 ——
                //    重复 new 同一个 id 会直接抛异常，所以写死成常量。
                Harmony harmony = new Harmony(HARMONY_ID);
                harmonyInstance = harmony;

                // 2. 扫描我们这个程序集里所有 [HarmonyPatch] 类，全部应用。
                //    typeof(StoryHarmony).Assembly 就是 RimWalkers.dll 本身。
                harmony.PatchAll(typeof(StoryHarmony).Assembly);

                Log.Message("[RimWalkers] Harmony 补丁已应用（固定背景保护）。");
            }
            catch (Exception e)
            {
                // 补丁失败不该拖垮游戏，只是"随机按钮可能又改背景了"。
                Log.Error("[RimWalkers] Harmony 补丁应用失败，选人界面的背景保护将失效：" + e);
            }

            // 与原有补丁隔离。即使游戏更新改了选择页，读档和运行时仍会校验依赖。
            try
            {
                ScenarioAvailability.Install(harmonyInstance);
            }
            catch (Exception e)
            {
                Log.Error("[RimWalkers] 剧本选择页检查安装失败：" + e);
            }
        }

        /// <summary>
        /// 拿到启动时创建的那个 Harmony 实例；启动失败时返回 null。
        /// 调用方自己判空，不要在这里抛异常。
        /// </summary>
        public static Harmony GetHarmony()
        {
            return harmonyInstance;
        }
    }
}
