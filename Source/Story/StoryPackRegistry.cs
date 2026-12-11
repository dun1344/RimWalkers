// ═══════════════════════════════════════════════════════════════════════
//  StoryPackRegistry.cs — 剧本包注册表
// ───────────────────────────────────────────────────────────────────────
//  【这是干什么的】
//  扫 Story/packs/ 下的所有子目录，每个子目录读一个 pack.json，
//  变成一个 StoryPack 对象，放在列表里给别处查。
//
//  加一部剧本 = 加一个文件夹，**不用改这里的代码**。
//
//  【为什么是静态的】
//  剧本包是 mod 内容的一部分，跟"这一局游戏"无关，全局共享一份就够。
//  缓存起来避免每次查都要扫磁盘。
//
//  【坏包怎么处理】
//  任何一个包出问题（缺 pack.json、JSON 语法错、缺 id）
//  都只跳过它自己并写一条警告，其它包照常加载。
//  一个坏包绝对不能把整个 mod 拖崩 —— 玩家会看到全屏红字。
//
//  【和旧路径的关系】
//  早期版本把剧本写死在 Story/Story_Milira.json。
//  只有没有 packs 目录的旧安装才使用旧路径。
// ═══════════════════════════════════════════════════════════════════════

using System.Collections.Generic;
using System.IO;
using Verse;

namespace RimWalkers.Story
{
    public static class StoryPackRegistry
    {
        /// <summary>剧本包根目录，相对 mod 根目录</summary>
        public const string PACKS_RELATIVE_PATH = "Story/packs";

        /// <summary>已加载的剧本包（按名称排序）</summary>
        private static List<StoryPack> packs;

        /// <summary>是否已经扫过磁盘。避免每次访问都扫一遍</summary>
        private static bool scanned;

        /// <summary>正在扫描中。用来挡住扫描期间的重入（否则会无限递归）</summary>
        private static bool scanning;

        /// <summary>
        /// 全部剧本包。第一次访问时自动扫描。
        /// 返回的列表只读使用，不要就地修改。
        /// </summary>
        public static List<StoryPack> All
        {
            get
            {
                if (!scanned) Scan();
                return packs;
            }
        }

        /// <summary>
        /// 按 id 找剧本包。找不到返回 null。
        /// </summary>
        public static StoryPack GetById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            List<StoryPack> list = All;
            if (list == null) return null;

            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].id, id, System.StringComparison.OrdinalIgnoreCase))
                    return list[i];
            }
            return null;
        }

        /// <summary>
        /// 按原生 ScenarioDef 的 defName 找剧本包。找不到返回 null。
        /// 这是"玩家在新建殖民地界面选了哪个剧本"的对应关系。
        /// </summary>
        public static StoryPack GetByScenarioDef(string scenarioDefName)
        {
            if (string.IsNullOrEmpty(scenarioDefName)) return null;
            List<StoryPack> list = All;
            if (list == null) return null;

            for (int i = 0; i < list.Count; i++)
            {
                StoryPack p = list[i];
                if (!string.IsNullOrEmpty(p.scenarioDefName) &&
                    string.Equals(p.scenarioDefName, scenarioDefName,
                        System.StringComparison.OrdinalIgnoreCase))
                    return p;
            }
            return null;
        }

        /// <summary>
        /// 强制重新扫描磁盘。改完 pack.json 后可用开发者工具调用。
        /// </summary>
        public static void Rescan()
        {
            scanned = false;
            Scan();
        }

        /// <summary>
        /// 扫描入口：只有整轮扫描正常走完才标记「已扫描」。
        /// 中途抛异常时 scanned 保持 false，下次访问会重试，避免列表永久停在半截。
        ///
        /// ⚠️ 必须有 scanning 这个重入闸。扫描过程中如果调用了会走 All 的查找方法
        /// （比如按 scenarioDefName 查冲突），scanned 还是 false，就会再次进入 Scan，
        /// 无限递归 → 栈溢出 → 进程直接消失且日志一个字都不写。这是真机踩过的坑。
        /// </summary>
        private static void Scan()
        {
            if (scanning) return;
            scanning = true;
            try
            {
                ScanCore();
                scanned = true;
            }
            catch (System.Exception ex)
            {
                Log.Error("[RimWalkers] 扫描剧本包时出错，本次结果不缓存：\n" + ex);
            }
            finally
            {
                scanning = false;
            }
        }

        /// <summary>真正的扫描逻辑</summary>
        private static void ScanCore()
        {
            packs = new List<StoryPack>();

            string modRoot = StoryLoader.GetModRootDir();
            if (string.IsNullOrEmpty(modRoot))
            {
                // StoryLoader 那边会打更详细的错误，这里安静返回
                return;
            }

            string packsDir = Path.Combine(modRoot,
                PACKS_RELATIVE_PATH.Replace('/', Path.DirectorySeparatorChar));

            if (!Directory.Exists(packsDir))
            {
                // 没有 packs 目录是正常的：可能是旧版本安装，或者只有回退剧本。
                // 用 Message 而不是 Warning，避免玩家看到吓人的红字。
                if (Prefs.DevMode)
                {
                    Log.Message("[RimWalkers] 没有剧本包目录（回退到旧路径）：" + packsDir);
                }
                return;
            }

            string[] subDirs;
            try
            {
                subDirs = Directory.GetDirectories(packsDir);
            }
            catch (System.Exception ex)
            {
                Log.Warning("[RimWalkers] 扫描剧本包目录失败：" + ex.Message);
                return;
            }

            // 排序，保证加载顺序稳定（不依赖文件系统的返回顺序）
            System.Array.Sort(subDirs, System.StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < subDirs.Length; i++)
            {
                StoryPack pack;
                try
                {
                    pack = LoadOne(subDirs[i]);
                }
                catch (System.Exception ex)
                {
                    // 一个坏包不该让后面的包全部消失
                    Log.Error("[RimWalkers] 剧本包读取异常，已跳过：" + subDirs[i]
                        + "\n" + ex);
                    continue;
                }
                if (pack == null) continue;

                // id 重复时保留先扫到的那个，后面的跳过并警告
                if (GetByIdInList(packs, pack.id) != null)
                {
                    Log.Warning("[RimWalkers] 剧本包 id 重复，已跳过：'"
                        + pack.id + "'（" + pack.dir + "）");
                    continue;
                }

                // 按稳定的目录顺序裁决，不能让本地化后的显示名决定开局绑定。
                StoryPack existing = GetByScenarioDef(pack.scenarioDefName);
                if (existing != null)
                {
                    Log.Error("[RimWalkers] 开局 " + pack.scenarioDefName + " 已绑定 "
                        + existing.id + "，跳过冲突包 " + pack.id);
                    continue;
                }
                packs.Add(pack);
            }

            // 按显示名排序，让剧本列表看起来有顺序
            packs.Sort(delegate (StoryPack a, StoryPack b)
            {
                return string.Compare(a.name, b.name, System.StringComparison.CurrentCulture);
            });

            if (Prefs.DevMode)
            {
                Log.Message("[RimWalkers] 已加载剧本包 " + packs.Count + " 个："
                    + DescribeAll());
            }
        }

        /// <summary>读一个目录下的 pack.json</summary>
        private static StoryPack LoadOne(string dir)
        {
            string packFile = Path.Combine(dir, "pack.json");
            if (!File.Exists(packFile))
            {
                // 不是每个子目录都必须是剧本包（可能有 README 之类的目录）
                // 没有 pack.json 就静默跳过
                return null;
            }

            string json;
            try
            {
                json = File.ReadAllText(packFile, System.Text.Encoding.UTF8);
            }
            catch (System.Exception ex)
            {
                Log.Warning("[RimWalkers] 读取 pack.json 失败：" + packFile
                    + "\n" + ex.Message);
                return null;
            }

            string error;
            object parsed = MiniJson.Parse(json, out error);
            if (parsed == null)
            {
                Log.Warning("[RimWalkers] pack.json 语法错误，已跳过：" + packFile
                    + "\n" + error);
                return null;
            }

            Dictionary<string, object> dict = JsonHelper.AsDict(parsed);
            if (dict == null)
            {
                Log.Warning("[RimWalkers] pack.json 根节点必须是对象 {...}，已跳过：" + packFile);
                return null;
            }

            // 保留缺正文的绑定，选择页才能解释不可用原因，避免误选其它包。
            return StoryPack.FromJson(dict, dir);
        }

        private static StoryPack GetByIdInList(List<StoryPack> list, string id)
        {
            if (list == null) return null;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].id, id, System.StringComparison.OrdinalIgnoreCase))
                    return list[i];
            }
            return null;
        }

        private static string DescribeAll()
        {
            if (packs == null || packs.Count == 0) return "(无)";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < packs.Count; i++)
            {
                if (i > 0) sb.Append("、");
                sb.Append(packs[i].id);
                if (!string.IsNullOrEmpty(packs[i].scenarioDefName))
                    sb.Append("[").Append(packs[i].scenarioDefName).Append("]");
            }
            return sb.ToString();
        }
    }
}
