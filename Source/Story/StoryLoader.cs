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
//  【旧路径还留着】
//  早期版本剧本写死在 Story/Story_Milira.json。
//  上面那条链路找不到剧本包时，会回退到旧路径，保证老存档/老安装不炸。
//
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

        /// <summary>
        /// 加载失败的标记。一旦失败过，就不再重试 —— 否则 StoryProgress 每次
        /// 检查里程碑都会调用本方法，然后在日志里刷几百行同样的红字。
        /// 【给接手的人】改完 JSON 想让它重新读，重开一局游戏即可（或用开发者
        /// 工具的「重新加载 Def」后读档，但最简单还是重开）。
        /// </summary>
        private static bool loadFailedOnce = false;

        /// <summary>上次解析出来的剧本被哪个来源满足过，仅用于日志</summary>
        private static string lastResolvedSource = "";

        /// <summary>
        /// 加载这一局该演的剧本。失败返回 null（而不是抛异常），
        /// 这样剧本文件缺失时游戏还能正常玩，只是剧情不触发。
        ///
        /// 查找顺序：
        ///   ① 按当前 ScenarioDef 找剧本包（正常路径）
        ///   ② 只有一个剧本包且它没声明 scenarioDefName → 就用它（方便测试）
        ///   ③ 回退到旧路径 Story/Story_Milira.json
        /// </summary>
        public static StoryData LoadMainStory()
        {
            // 之前已经失败过 → 直接返回 null，不再刷日志
            if (loadFailedOnce) return null;

            StoryData result = LoadMainStoryInternal();

            // 失败就打个标记，以后不再尝试
            if (result == null) loadFailedOnce = true;

            return result;
        }

        /// <summary>
        /// 按剧本包加载。供明确知道要读哪个包的场合使用（调试、预览）。
        /// </summary>
        public static StoryData LoadPack(StoryPack pack)
        {
            if (pack == null)
            {
                Log.Error("[RimWalkers] LoadPack 收到 null 剧本包");
                return null;
            }
            if (!pack.StoryFileExists)
            {
                Log.Error("[RimWalkers] 剧本包 '" + pack.id + "' 找不到正文文件："
                    + pack.StoryFullPath);
                return null;
            }
            lastResolvedSource = "pack:" + pack.id;
            return LoadFromFile(pack.StoryFullPath, pack.id);
        }

        /// <summary>
        /// 决定这一局演哪部剧本，并把它加载出来。
        /// 这个方法是 StoryProgress 唯一的入口，查找顺序见 LoadMainStory 注释。
        /// </summary>
        private static StoryData LoadMainStoryInternal()
        {
            // ── ① 按玩家选的 ScenarioDef 找 ──────────────────────────────
            string scenarioDefName = GetCurrentScenarioDefName();
            if (!string.IsNullOrEmpty(scenarioDefName))
            {
                StoryPack byScenario = StoryPackRegistry.GetByScenarioDef(scenarioDefName);
                if (byScenario != null)
                {
                    if (Prefs.DevMode)
                    {
                        Log.Message("[RimWalkers] 当前剧本由 ScenarioDef '" + scenarioDefName
                            + "' 指定 → 剧本包 '" + byScenario.id + "'");
                    }
                    return LoadPack(byScenario);
                }
            }

            // ── ② 只有一个包、且它没声明 scenarioDefName → 直接用它 ───────
            List<StoryPack> all = StoryPackRegistry.All;
            if (all != null && all.Count == 1 && string.IsNullOrEmpty(all[0].scenarioDefName))
            {
                if (Prefs.DevMode)
                {
                    Log.Message("[RimWalkers] 只有一个剧本包且未绑定 ScenarioDef，直接使用：'"
                        + all[0].id + "'");
                }
                return LoadPack(all[0]);
            }

            // ── ③ 回退到旧路径 ───────────────────────────────────────────
            string modRoot = GetModRootDir();
            if (string.IsNullOrEmpty(modRoot))
            {
                Log.Error("[RimWalkers] 找不到本 mod 的根目录。"
                        + "这通常意味着 About/About.xml 里的 packageId 写错了，"
                        + "当前找的是 '" + PACKAGE_ID + "'。");
                return null;
            }

            string fullPath = Path.Combine(modRoot,
                STORY_RELATIVE_PATH.Replace('/', Path.DirectorySeparatorChar));

            if (!File.Exists(fullPath))
            {
                // 如果 ScenarioDef 明确指定了剧本却没找到，这多半是装错了
                if (!string.IsNullOrEmpty(scenarioDefName) && all != null && all.Count > 0)
                {
                    Log.Error("[RimWalkers] 当前剧本 '" + scenarioDefName
                        + "' 没有对应的剧本包，旧路径也找不到：" + fullPath
                        + "\n已加载的剧本包：" + DescribeIds(all));
                }
                else
                {
                    Log.Error("[RimWalkers] 剧本文件不存在：" + fullPath);
                }
                return null;
            }

            lastResolvedSource = "legacy";
            return LoadFromFile(fullPath, "legacy");
        }

        /// <summary>
        /// 当前这一局的 ScenarioDef 名字。拿不到时返回空字符串。
        ///
        /// 【为什么不能写 Find.Scenario.def】
        /// RimWorld 的 RimWorld.Scenario 不是 Def 的子类，它是一个普通类
        /// （IExposable + WorkshopUploadable），里面只有 name/summary/description/
        /// parts/fileName 这些字段，压根没有 def。写成 .def 编译期就报 CS1061。
        ///
        /// 【为什么要遍历 DefDatabase】
        /// 两者是反过来的：ScenarioDef（Def 的子类）里持有 public Scenario scenario。
        /// 所以只能反过来找——遍历所有 ScenarioDef，看哪一个的 scenario 就是当前这个。
        /// 对于 Def 来源的剧本，游戏全程共用同一个 Scenario 实例，
        /// 因此用 ReferenceEquals 判断是可靠的。
        ///
        /// 【覆盖不到的两种情况】
        /// 1) 玩家自己捏的剧本（Category=CustomLocal）和工坊下载的剧本
        ///    不来自任何 ScenarioDef，遍历会全部不匹配，这里返回 ""。
        ///    这是对的：我们只认 Def 来源的剧本。
        /// 2) 主菜单阶段 Find.Scenario 可能为 null，直接返回 ""。
        ///
        /// 【为什么用 try/catch】进游戏前后调用时机不固定，
        /// DefDatabase 未初始化时取 AllDefs 会抛异常，这里不该让它炸到调用方。
        /// </summary>
        public static string GetCurrentScenarioDefName()
        {
            try
            {
                Scenario current = Find.Scenario;
                if (current == null) return "";

                // 不用 Linq（OfType/FirstOrDefault 在 -nostdlib 手工引用下会报
                // CS0121 二义性，这个工程里一直是手写循环）。
                List<ScenarioDef> defs = DefDatabase<ScenarioDef>.AllDefsListForReading;
                if (defs == null) return "";

                for (int i = 0; i < defs.Count; i++)
                {
                    ScenarioDef def = defs[i];
                    if (def == null || def.scenario == null) continue;
                    if (ReferenceEquals(def.scenario, current))
                    {
                        return def.defName ?? "";
                    }
                }

                return "";
            }
            catch (System.Exception)
            {
                return "";
            }
        }

        /// <summary>
        /// 把一个具体文件解析成 StoryData。所有来源最终都走这里。
        /// </summary>
        private static StoryData LoadFromFile(string fullPath, string sourceTag)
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

            StoryData data = StoryData.FromJson(JsonHelper.AsDict(parsed));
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

        private static string DescribeIds(List<StoryPack> list)
        {
            if (list == null || list.Count == 0) return "(无)";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append("、");
                sb.Append(list[i].id);
            }
            return sb.ToString();
        }
    }
}
