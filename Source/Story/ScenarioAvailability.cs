using HarmonyLib;
using RimWorld;
using Verse;

namespace RimWalkers.Story
{
    /// <summary>只标记已注册且缺前置的剧本，玩家仍能点开查看缺少的内容。</summary>
    internal static class ScenarioAvailability
    {
        internal static void Install(Harmony harmony)
        {
            // 在原生入口检查实际选中的 Scenario，此时 Find.Scenario 可能还是上一局。
            // 真实签名是 BeginScenarioConfiguration(Scenario, Page)：
            // 按完整签名取方法，避免将来出现重载时取到别的那一个。
            var page = AccessTools.TypeByName("RimWorld.Page_SelectScenario");
            var begin = page == null ? null
                : AccessTools.Method(page, "BeginScenarioConfiguration",
                    new[] { typeof(Scenario), typeof(Page) });
            if (begin == null)
            {
                Log.Error("[RimWalkers] 未找到剧本配置入口，缺前置时仅在载入剧情时拦截。");
                return;
            }
            harmony.Patch(begin, new HarmonyMethod(typeof(ScenarioAvailability), nameof(BeforeBegin)));

            // 原生列表使用 Scenario 名称。只改显示文本，匹配一律用 defName 与对象引用。
            var nameField = AccessTools.Field(typeof(Scenario), "name");
            foreach (ScenarioDef def in DefDatabase<ScenarioDef>.AllDefsListForReading)
            {
                if (def == null || def.scenario == null) continue;
                StoryPack pack = StoryPackRegistry.GetByScenarioDef(def.defName);
                if (pack == null) continue;
                string reason = pack.UnavailableReason();
                if (reason == null) continue;
                string label = "<color=#999999>" + pack.name + "（不可用）</color>";
                def.label = label;
                def.description = reason + "\n\n" + def.description;
                if (nameField != null && nameField.FieldType == typeof(string))
                    nameField.SetValue(def.scenario, label);
            }
        }

        private static bool BeforeBegin(Scenario __0)
        {
            string scenario = StoryLoader.ScenarioDefName(__0);
            StoryPack pack = StoryPackRegistry.GetByScenarioDef(scenario);
            if (pack == null) return true;
            string reason = pack.UnavailableReason();
            if (reason == null) return true;
            Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
            return false;
        }
    }
}
