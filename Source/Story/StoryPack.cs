// ═══════════════════════════════════════════════════════════════════════
//  StoryPack.cs — 剧本包（一个剧本 = 一个文件夹）
// ───────────────────────────────────────────────────────────────────────
//  【这是什么】
//  以前一个 mod 只有一部剧本，路径写死在 StoryLoader.STORY_RELATIVE_PATH 里。
//  现在改成「剧本包」：每部剧本放在
//      Story/packs/<剧本id>/pack.json      ← 元数据（本文件负责解析）
//      Story/packs/<剧本id>/story.json     ← 正文（就是原来那份 Story_Milira.json）
//  加一部剧本 = 加一个文件夹，代码一行都不用改。
//
//  【pack.json 长什么样】
//  {
//    "id": "tianjiang",                 ← 唯一 id，**一旦发布就不能改**，存档里存的是它
//    "name": "天降之物",                 ← 剧本列表里显示的名字
//    "subtitle": "一个人与米莉拉……",       ← 一句话简介
//    "description": "……",               ← 详细描述
//    "scenarioDefName": "TianJiang",    ← ★ 对应的原生 ScenarioDef
//    "story": "story.json",             ← 正文文件名（相对本包目录）
//    "requiredMods": ["Ancot.MiliraRace"],
//    "requiredRaces": ["Milira_Race"],
//    "author": "dun1344",
//    "version": "0.1.0"
//  }
//
//  【scenarioDefName 是干什么的】
//  玩家在「新殖民地 → 选择剧本」里选的就是这个原生 ScenarioDef。
//  游戏开局后 StoryProgress 反过来读 Find.Scenario.def.defName，
//  就知道这一局该演哪部剧本 —— **选择入口完全复用游戏原生流程**，
//  我们自己不画任何界面。这就是"入口"问题的答案。
//
//  【解析失败怎么办】
//  返回 null，由 StoryPackRegistry 跳过这个包并写日志。
//  绝不抛异常 —— 一个坏包不能让整个 mod 起不来。
// ═══════════════════════════════════════════════════════════════════════

using System.Collections.Generic;
using System.IO;
using Verse;

namespace RimWalkers.Story
{
    /// <summary>
    /// 一部剧本的元数据。对应 Story/packs/&lt;id&gt;/pack.json。
    /// </summary>
    public class StoryPack
    {
        /// <summary>唯一 id。存档里用它区分剧本，**发布后不可更改**</summary>
        public string id;

        /// <summary>显示名，例如「天降之物」</summary>
        public string name;

        /// <summary>一句话简介</summary>
        public string subtitle;

        /// <summary>详细描述</summary>
        public string description;

        /// <summary>对应的原生 ScenarioDef 的 defName。空 = 没有专属剧本，不参与开局选择</summary>
        public string scenarioDefName;

        /// <summary>正文文件名，相对本包目录。默认 story.json</summary>
        public string storyFile = "story.json";

        /// <summary>这个包所在目录的绝对路径</summary>
        public string dir;

        /// <summary>依赖的 mod packageId（缺失时该剧本在列表里应当被标记为不可用）</summary>
        public List<string> requiredMods = new List<string>();

        /// <summary>依赖的种族 defName</summary>
        public List<string> requiredRaces = new List<string>();

        public string author;

        public string version;

        /// <summary>正文文件的绝对路径</summary>
        public string StoryFullPath
        {
            get
            {
                if (string.IsNullOrEmpty(dir)) return null;
                string file = string.IsNullOrEmpty(storyFile) ? "story.json" : storyFile;
                return Path.Combine(dir, file.Replace('/', Path.DirectorySeparatorChar));
            }
        }

        /// <summary>正文文件是否存在</summary>
        public bool StoryFileExists
        {
            get
            {
                string p = StoryFullPath;
                return !string.IsNullOrEmpty(p) && File.Exists(p);
            }
        }

        // 开局选择和载入旧档共用检查。只读已启用的 Mod 和完成加载的种族 Def。
        public string UnavailableReason()
        {
            if (!StoryFileExists) return "《" + name + "》缺少剧本正文：" + storyFile;
            List<string> missing = new List<string>();
            foreach (string required in requiredMods)
            {
                bool found = false;
                foreach (ModContentPack mod in LoadedModManager.RunningModsListForReading)
                {
                    if (mod != null && string.Equals(mod.PackageId, required, System.StringComparison.OrdinalIgnoreCase))
                    {
                        found = true;
                        break;
                    }
                }
                if (!found) missing.Add(required);
            }
            foreach (string race in requiredRaces)
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(race);
                if (def == null || def.race == null) missing.Add(race);
            }
            if (missing.Count == 0) return null;
            return "《" + name + "》缺少前置 Mod 或种族：" + string.Join("、", missing.ToArray());
        }

        /// <summary>
        /// 从解析好的 JSON 字典构造。缺 id 或 name 时返回 null（这个包作废）。
        /// </summary>
        public static StoryPack FromJson(Dictionary<string, object> root, string dir)
        {
            if (root == null) return null;

            string id = JsonHelper.GetString(root, "id", null);
            if (string.IsNullOrWhiteSpace(id))
            {
                Log.Warning("[RimWalkers] 剧本包缺少 id，已跳过：" + dir);
                return null;
            }

            StoryPack pack = new StoryPack();
            pack.id = id.Trim();
            pack.dir = dir;
            pack.name = JsonHelper.GetString(root, "name", pack.id);
            pack.subtitle = JsonHelper.GetString(root, "subtitle", "");
            pack.description = JsonHelper.GetString(root, "description", "");
            pack.scenarioDefName = JsonHelper.GetString(root, "scenarioDefName", "").Trim();
            pack.author = JsonHelper.GetString(root, "author", "");
            pack.version = JsonHelper.GetString(root, "version", "");

            string storyFile = JsonHelper.GetString(root, "story", "story.json");
            if (!string.IsNullOrEmpty(storyFile)) pack.storyFile = storyFile.Trim();

            List<object> mods = JsonHelper.GetList(root, "requiredMods");
            if (mods != null)
            {
                for (int i = 0; i < mods.Count; i++)
                {
                    string s = mods[i] as string;
                    if (!string.IsNullOrEmpty(s)) pack.requiredMods.Add(s.Trim());
                }
            }

            List<object> races = JsonHelper.GetList(root, "requiredRaces");
            if (races != null)
            {
                for (int i = 0; i < races.Count; i++)
                {
                    string s = races[i] as string;
                    if (!string.IsNullOrEmpty(s)) pack.requiredRaces.Add(s.Trim());
                }
            }

            return pack;
        }
    }
}
