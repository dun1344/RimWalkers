// ═══════════════════════════════════════════════════════════════════════
//  StoryLoader.cs — 剧本加载器
// ───────────────────────────────────────────────────────────────────────
//  【这个类是干什么的】
//  从 mod 自己的文件夹里把 Story_Milira.json 读出来，解析成 StoryData。
//
//  【为什么要从磁盘读，而不是把剧情写死在代码里？】
//  · 这样**改剧情只需要改 JSON**，不用重新编译 dll。
//  · 你（或以后接手的人）想加一句台词，打开 JSON 改个字符串就行。
//  · 以后要支持别的种族，只要再放一个 Story_XXX.json，代码一行都不用动。
//
//  【文件放在哪】
//      <mod根目录>/Story/Story_Milira.json
//  这个路径是相对于 mod 的 ContentPack 根目录。
//
//  【怎么找到 mod 自己的目录】
//  用 LoadedModManager.RunningModsListForReading 找到 packageId 匹配的那个
//  ModContentPack，然后用它的 .RootDir 拿到绝对路径。
//  这比硬编码 "D:\Steam\..." 可靠 —— 玩家装在别的盘也能跑。
//
//  【给接手的人】
//  · 想加新剧本 → 在 Story/ 下建子目录放 JSON，在 LoadAllStories 里登记
//  · 想改文件名 → 改下面的 STORY_RELATIVE_PATH 常量
// ═══════════════════════════════════════════════════════════════════════

using System.Collections.Generic;
using System.IO;
using Verse;
using RimWorld;

namespace MiliraStory.Story
{
    /// <summary>
    /// 从磁盘加载剧本 JSON。
    /// 全部方法都是静态的，不需要实例化。
    /// </summary>
    public static class StoryLoader
    {
        /// <summary>本 mod 的 packageId，必须与 About/About.xml 里写的一致</summary>
        public const string PACKAGE_ID = "MiliraStory.Framework";

        /// <summary>主剧本相对于 mod 根目录的路径</summary>
        /// <summary>
        /// 剧本文件相对 mod 根目录的路径。
        /// 【改名说明】早期版本放在 Scenarios/ 下，和玩家自建的 .rsc 剧本目录同名，
        /// 容易混淆，现已改到 Story/。改这个常量时别忘了同时移动磁盘上的文件。
        /// </summary>
        public const string STORY_RELATIVE_PATH = "Story/Story_Milira.json";

        /// <summary>
        /// 加载失败的标记。一旦失败过，就不再重试 —— 否则 StoryProgress 每次
        /// 检查里程碑都会调用本方法，然后在日志里刷几百行同样的红字。
        /// 【给接手的人】改完 JSON 想让它重新读，重开一局游戏即可（或用开发者
        /// 工具的「重新加载 Def」后读档，但最简单还是重开）。
        /// </summary>
        private static bool loadFailedOnce = false;

        /// <summary>
        /// 加载主剧本。失败返回 null（而不是抛异常），
        /// 这样剧本文件缺失时游戏还能正常玩，只是剧情不触发。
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

        /// <summary>真正的加载逻辑。只在 LoadMainStory 第一次调用时跑一遍</summary>
        private static StoryData LoadMainStoryInternal()
        {
            string modRoot = GetModRootDir();
            if (string.IsNullOrEmpty(modRoot))
            {
                Log.Error("[MiliraStory] 找不到本 mod 的根目录。"
                        + "这通常意味着 About/About.xml 里的 packageId 写错了，"
                        + "当前找的是 '" + PACKAGE_ID + "'。");
                return null;
            }

            // 注意：RimWorld 在 Linux/Mac 上用 '/'，Windows 上两者都行。
            // 用 Path.Combine 让它在各平台都对。
            string fullPath = Path.Combine(modRoot, STORY_RELATIVE_PATH.Replace('/', Path.DirectorySeparatorChar));

            if (!File.Exists(fullPath))
            {
                Log.Error("[MiliraStory] 剧本文件不存在：" + fullPath);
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
                Log.Error("[MiliraStory] 读取剧本文件失败：" + ex.Message);
                return null;
            }

            string error;
            object parsed = MiniJson.Parse(json, out error);
            if (parsed == null)
            {
                Log.Error("[MiliraStory] 剧本 JSON 解析失败：" + error
                        + "\n文件：" + fullPath);
                return null;
            }

            StoryData data = StoryData.FromJson(JsonHelper.AsDict(parsed));
            if (data == null)
            {
                Log.Error("[MiliraStory] 剧本 JSON 结构不对（根节点应该是对象 {...}）");
                return null;
            }

            // 基本的完整性检查 —— 出错时给出人能看懂的提示
            if (string.IsNullOrEmpty(data.startNode))
            {
                Log.Warning("[MiliraStory] 剧本没有写 startNode，剧情将无法开始。");
            }
            if (data.nodes == null || data.nodes.Count == 0)
            {
                Log.Warning("[MiliraStory] 剧本里一个节点都没有（nodes 是空的）。");
            }

            if (Prefs.DevMode)
            {
                Log.Message("[MiliraStory] 剧本加载成功："
                    + data.title + "（" + data.nodes.Count + " 个节点，"
                    + data.milestones.Count + " 个里程碑）");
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
