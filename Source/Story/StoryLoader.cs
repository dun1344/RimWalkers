// ═══════════════════════════════════════════════════════════════════════
//  StoryLoader.cs — 剧本加载器
// ───────────────────────────────────────────────────────────────────────
//  【这个类是干什么的】
//  从 mod 自己的文件夹里把剧本 JSON 读出来，解析成 StoryData。
//
//  【为什么要从磁盘读，而不是把剧情写死在代码里？】
//  · 这样**改剧情只需要改 JSON**，不用重新编译 dll。
//  · 你（或以后接手的人）想加一句台词，打开 JSON 改个字符串就行。
//
//  【剧本从哪来（多剧本架构，2026-12）】
//  现在剧本是「剧本包」形式：
//      Story/packs/<剧本id>/pack.json    ← 元数据（见 StoryPack.cs）
//      Story/packs/<剧本id>/story.json   ← 正文
//
//  这一局该演哪部剧本，由**玩家在新建殖民地时选的 ScenarioDef** 决定：
//      玩家在"选择剧本"里选「天降之物」
//        → 反查当前 Scenario 对应哪个 ScenarioDef，defName == "TianJiang"
//        → StoryPackRegistry.GetByScenarioDef("TianJiang")
//        → 找到 Story/packs/tianjiang/
//        → 读它的 story.json
//  整条链路完全复用游戏原生流程，我们没有自己画任何选择界面。
//
//  已绑定的存档只按包 id 查找。只有旧式安装（没有 packs 目录）
//  的《天降之物》才允许读取 Story_Milira.json。
//  【怎么找到 mod 自己的目录】
//  用 LoadedModManager.RunningModsListForReading 找到 packageId 匹配的那个
//  ModContentPack，然后用它的 .RootDir 拿到绝对路径。
//  这比硬编码 "D:\Steam\..." 可靠 —— 玩家装在别的盘也能跑。
// ═══════════════════════════════════════════════════════════════════════

using System.Collections.Generic;
using System.IO;
using Verse;
using RimWorld;

namespace RimWalkers.Story
{
    /// <summary>
    /// 从磁盘加载剧本 JSON。
    /// 全部方法都是静态的，不需要实例化。
    /// </summary>
    public static class StoryLoader
    {
        /// <summary>本 mod 的 packageId，必须与 About/About.xml 里写的一致</summary>
        public const string PACKAGE_ID = "RimWalkers.Framework";

        /// <summary>
        /// 旧版剧本文件的相对路径（多剧本架构之前的位置）。
        /// 【为什么还留着】老存档、老安装、以及没有 packs 目录的情况都要能跑。
        /// 新剧本一律走 Story/packs/，不要再往这里加文件。
        /// </summary>
        public const string STORY_RELATIVE_PATH = "Story/Story_Milira.json";

        // 新游戏从原生开局进入；已有绑定始终优先，禁止串到另一个包。
        public static StoryData LoadMainStory()
        {
            StoryProgress progress = Current.Game == null ? null : Current.Game.GetComponent<StoryProgress>();
            return progress == null ? null : progress.Story;
        }

        internal static StoryData Resolve(string savedId, bool legacySingleFile, out string error)
        {
            error = null;
            bool bound = !string.IsNullOrEmpty(savedId);
            string scenario = bound ? null : GetCurrentScenarioDefName();
            StoryPack pack = bound ? StoryPackRegistry.GetById(savedId)
                                   : StoryPackRegistry.GetByScenarioDef(scenario);
            if (pack != null) return LoadPack(pack, out error);

            // 旧版安装仅有单文件。现代安装就算所有包损坏，也不能悄悄播放旧稿。
            bool oldScenario = scenario == "TianJiang";
            if (!bound && !oldScenario) return null;
            string root = GetModRootDir();
            if ((!bound || (legacySingleFile && savedId == "tianjiang")) && !string.IsNullOrEmpty(root)
                && !Directory.Exists(Path.Combine(root, StoryPackRegistry.PACKS_RELATIVE_PATH))
                && StoryProgress.IsTianJiangScenario())
            {
                if (DefDatabase<PawnKindDef>.GetNamedSilentFail(CharacterSpawner.HEROINE_KIND) == null)
                {
                    error = "旧版《天降之物》缺少女主模板，请检查 Milira Race 前置。";
                    return null;
                }
                StoryData legacy = LoadChecked(Path.Combine(root, STORY_RELATIVE_PATH), "tianjiang");
                if (legacy != null) return legacy;
            }
            error = "找不到剧本包 " + (bound ? savedId : scenario) + "，请恢复原包后重新读档。";
            return null;
        }

        public static StoryData LoadPack(StoryPack pack)
        {
            if (pack == null) return null;
            string error;
            StoryData result = LoadPack(pack, out error);
            if (error != null) Log.Warning("[RimWalkers] " + error);
            return result;
        }

        private static StoryData LoadPack(StoryPack pack, out string error)
        {
            error = pack.UnavailableReason();
            if (error != null) return null;
            StoryData result = LoadChecked(pack.StoryFullPath, pack.id);
            if (result == null) error = "无法读取剧本包 " + pack.id + "，请检查正文和日志。";
            return result;
        }

        public static string GetCurrentScenarioDefName()
        {
            Scenario current = Find.Scenario;
            string name = ScenarioDefName(current);
            // 部分旧档里的 Scenario 为反序列化副本，只有旧开局保留角色标记兜底。
            if (name == null && StoryProgress.IsTianJiangScenario()) return "TianJiang";
            return name ?? "";
        }

        internal static string ScenarioDefName(Scenario current)
        {
            if (current == null) return null;
            foreach (ScenarioDef def in DefDatabase<ScenarioDef>.AllDefsListForReading)
            {
                if (def != null && ReferenceEquals(def.scenario, current)) return def.defName;
            }
            return null;
        }

        /// <summary>
        /// 把一个具体文件解析成 StoryData。所有来源最终都走这里。
        /// </summary>
        private static StoryData LoadChecked(string fullPath, string sourceTag)
        {
            if (!File.Exists(fullPath))
            {
                Log.Error("[RimWalkers] 剧本文件不存在：" + fullPath);
                return null;
            }

            string json;
            try
            {
                // 指定 UTF-8 —— 剧情文本里有中文，用默认编码在部分系统上会乱码
                json = File.ReadAllText(fullPath, System.Text.Encoding.UTF8);
            }
            catch (System.Exception ex)
            {
                Log.Error("[RimWalkers] 读取剧本文件失败：" + ex.Message);
                return null;
            }

            string error;
            object parsed = MiniJson.Parse(json, out error);
            if (parsed == null)
            {
                Log.Error("[RimWalkers] 剧本 JSON 解析失败：" + error
                        + "\n文件：" + fullPath);
                return null;
            }

            Dictionary<string, object> root = JsonHelper.AsDict(parsed);
            object rawId;
            if (root == null || !root.TryGetValue("id", out rawId)
                || !string.Equals(rawId as string, sourceTag, System.StringComparison.Ordinal))
            {
                Log.Error("[RimWalkers] 正文 id 必须与剧本包 id 完全一致：" + sourceTag + "，" + fullPath);
                return null;
            }
            StoryData data = StoryData.FromJson(root);
            if (data == null)
            {
                Log.Error("[RimWalkers] 剧本 JSON 结构不对（根节点应该是对象 {...}）");
                return null;
            }

            // 基本的完整性检查 —— 出错时给出人能看懂的提示
            if (string.IsNullOrEmpty(data.startNode))
            {
                Log.Warning("[RimWalkers] 剧本没有写 startNode，剧情将无法开始。");
            }
            if (data.nodes == null || data.nodes.Count == 0)
            {
                Log.Warning("[RimWalkers] 剧本里一个节点都没有（nodes 是空的）。");
            }

            if (Prefs.DevMode)
            {
                Log.Message("[RimWalkers] 剧本加载成功："
                    + data.title + "（" + data.nodes.Count + " 个节点，"
                    + data.milestones.Count + " 个里程碑，来源 " + sourceTag + "）");
            }

            return data;
        }

        /// <summary>
        /// 拿到本 mod 的根目录绝对路径。
        /// 找不到时返回 null。
        /// </summary>
        public static string GetModRootDir()
        {
            List<ModContentPack> mods = LoadedModManager.RunningModsListForReading;
            if (mods == null) return null;

            for (int i = 0; i < mods.Count; i++)
            {
                ModContentPack pack = mods[i];
                if (pack == null) continue;

                // PackageId 是 "作者.mod名" 的完整形式，和小写形式可能不同，
                // 所以用不区分大小写的比较。
                if (string.Equals(pack.PackageId, PACKAGE_ID,
                        System.StringComparison.OrdinalIgnoreCase))
                {
                    return pack.RootDir;
                }
            }

            return null;
        }
    }
}
