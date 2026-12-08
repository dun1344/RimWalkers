// ═══════════════════════════════════════════════════════════════════════
//  Diag_SocialPanel.cs — 社交面板"到底谁说了算"的诊断工具（临时）
// ───────────────────────────────────────────────────────────────────────
//  【为什么要这个文件】
//  现在的现象是：
//    · 小人的「需求 → 记忆」列表里，已经能看到「命运的交集  塞琳  0」；
//    · 可是点开「社交」标签页，那一栏里根本看不到她。
//  说明"有关系"这一条我们补对了，但社交面板**另有一套自己的筛选条件**，
//  我们补进去的东西在那一套里不成立。
//
//  原版这套 UI（SocialCardUtility）的内部方法名没有任何官方文档，
//  凭猜去挂补丁只会浪费一晚上。所以这里直接写一段反射代码，
//  把**真实的方法名**和**真实的判断结果**打印到 Player.log，
//  看到日志就知道该拦哪个函数了。
//
//  【什么时候打】
//    游戏里检测到"主角和女主都在场"之后，打一次，之后就再也不打（不刷屏）。
//    所以每次重启游戏最多多出一段日志，不影响正常游玩。
//
//  【看哪里】
//    C:\Users\<你>\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log
//    搜 [MiliraStory][诊断] 就能找到这一段。
//
//  【用完就删】
//    这是临时排查用的，问题定位之后整个文件可以删掉，不影响任何功能。
// ═══════════════════════════════════════════════════════════════════════

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse;
using RimWorld;

namespace MiliraStory.Story
{
    public static class Diag_SocialPanel
    {
        /// <summary>
        /// 已经打印过就不再打印（静态字段不进存档，重启游戏会重置）。
        /// </summary>
        private static bool dumpedTypes = false;
        private static bool dumpedPair = false;

        /// <summary>
        /// 【第二步：调用追踪】记录"社交面板到底调了哪些方法"。
        ///
        /// 为什么需要这个：光有方法名单还不够 —— 名单里二十个函数，
        /// 不知道原版实际走的是哪一条路，就没法决定该拦哪个。
        /// 所以这里给 SocialCardUtility 的每个方法都挂一个"只做记录"的前置补丁，
        /// 玩家点开社交面板时，被调到的方法名就会出现在日志里。
        ///
        /// 用 List 不用 HashSet：手工 csc 编译时 HashSet 会撞 CS0433 二义性错误。
        /// </summary>
        private static readonly List<string> traceLog = new List<string>();

        /// <summary>
        /// 记录上限，防止万一有高频方法把内存刷爆。
        /// </summary>
        private const int TRACE_LIMIT = 200;

        private static bool tracingInstalled = false;

        /// <summary>
        /// 调用清单是否已经打过了。打过就不再打，
        /// 免得面板开着的时候每半秒往日志里灌一大段。
        /// </summary>
        private static bool flushedOnce = false;

        /// <summary>
        /// 【第三步】给社交面板挂"调用追踪"。
        ///
        /// 做法：反射拿到 SocialCardUtility 的全部方法，
        /// 逐个用 Harmony 挂上同一个通用前缀（这个前缀只记名字、永远放行）。
        ///
        /// 通用前缀为什么可行：Harmony 支持几个特殊参数，
        ///   __originalMethod（被调用的方法本身）、
        ///   __args（全部实参打成的 object[]），
        /// 用它们就能写一个"什么方法都能挂"的前缀。
        /// 这样就完全不需要预先知道真实签名。
        /// </summary>
        public static void InstallTrace()
        {
            if (tracingInstalled) return;
            tracingInstalled = true;

            try
            {
                Type target = typeof(SocialCardUtility);
                if (target == null) return;

                Harmony harmony = StoryHarmony.GetHarmony();
                if (harmony == null) return;

                MethodInfo prefixMethod = typeof(Diag_SocialPanel).GetMethod(
                    "UniversalTracePrefix",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

                if (prefixMethod == null)
                {
                    Log.Warning("[MiliraStory][诊断] 找不到追踪前缀方法，跳过。");
                    return;
                }

                MethodInfo[] methods = target.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance | BindingFlags.Static |
                    BindingFlags.DeclaredOnly);

                int patched = 0;
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo m = methods[i];
                    if (m == null) continue;

                    // 抽象方法、泛型方法挂不上，直接跳过
                    if (m.IsAbstract) continue;
                    if (m.ContainsGenericParameters) continue;

                    // 编译器生成的名字（形如 <xxx>b__1）挂上去也看不懂，跳过
                    if (m.Name.IndexOf('<') >= 0) continue;

                    try
                    {
                        harmony.Patch(m, new HarmonyMethod(prefixMethod), null);
                        patched++;
                    }
                    catch
                    {
                        // 单个方法挂不上不影响别的，静默跳过
                    }
                }

                Log.Message("[MiliraStory][诊断] 社交面板调用追踪已安装：挂了 "
                          + patched + " 个方法。打开一次社交面板即可。");
            }
            catch (Exception e)
            {
                Log.Warning("[MiliraStory][诊断] 安装调用追踪失败：" + e.Message);
            }
        }

        /// <summary>
        /// 通用前缀：只记录"这个方法被调了"，然后一律放行（return true）。
        /// 绝不能返回 false，否则社交面板就不画了。
        /// </summary>
        private static bool UniversalTracePrefix(MethodBase __originalMethod)
        {
            try
            {
                if (__originalMethod != null)
                {
                    string name = __originalMethod.Name;
                    // 去重 + 封顶：同一个方法只记一次，总数不超过 TRACE_LIMIT，
                    // 万一某个绘制方法被疯狂调用也不会把内存刷爆。
                    if (traceLog.Count < TRACE_LIMIT && !traceLog.Contains(name))
                    {
                        traceLog.Add(name);
                    }
                }
            }
            catch
            {
                // 记录失败绝不影响游戏
            }
            return true;
        }

        /// <summary>
        /// 把累积的调用记录打到日志里，然后清空。
        /// 由 StoryProgress 的定时检查调用（每 0.5 秒一次）。
        /// 有记录才打，所以平时一条日志都不会多。
        /// </summary>
        public static void FlushTrace()
        {
            // 只打一次：完整的调用清单打出来一遍就够了，
            // 面板开着的时候每半秒刷一大段会把日志淹掉。
            if (flushedOnce) return;
            if (traceLog.Count == 0) return;
            flushedOnce = true;

            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("[MiliraStory][诊断] ===== 社交面板实际调用到的方法 =====");
                for (int i = 0; i < traceLog.Count; i++)
                {
                    sb.AppendLine("  " + traceLog[i]);
                }
                sb.AppendLine("[MiliraStory][诊断] ===== 共 " + traceLog.Count + " 个 =====");
                Log.Message(sb.ToString());
            }
            catch
            {
                // 打日志失败无所谓
            }
            finally
            {
                traceLog.Clear();
            }
        }

        /// <summary>
        /// 【第一步】把社交面板相关类型的**所有成员**列出来。
        ///
        /// 反射能看到的方法名，就是 Harmony 能挂的目标；
        /// 有了名单，就不用再猜 AccessTools.Method 里该填什么字符串。
        /// </summary>
        public static void DumpTypesOnce()
        {
            if (dumpedTypes) return;
            dumpedTypes = true;

            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("[MiliraStory][诊断] ===== 社交面板相关类型成员清单 =====");

                // ① 社交面板本体：到底哪个函数在决定"这一行画不画"
                DumpOneType(sb, typeof(SocialCardUtility));

                // ② 关系数据源：PotentiallyRelatedPawns / RelatedPawns 都在这里
                DumpOneType(sb, typeof(Pawn_RelationsTracker));

                // ③ 记忆容器：面板可能拿它判断"这人跟我有没有故事"
                DumpOneType(sb, typeof(MemoryThoughtHandler));

                sb.AppendLine("[MiliraStory][诊断] ===== 清单结束 =====");
                Log.Message(sb.ToString());
            }
            catch (Exception e)
            {
                Log.Warning("[MiliraStory][诊断] 列清单时出错：" + e.Message);
            }
        }

        /// <summary>
        /// 把一个类型的方法 / 字段 / 属性名全打印出来。
        ///
        /// 只打印 DeclaredOnly（本类自己声明的），
        /// 因为继承来的那些是 object 的，跟我们要找的东西无关。
        /// </summary>
        private static void DumpOneType(StringBuilder sb, Type t)
        {
            if (t == null) return;

            sb.AppendLine("── 类型 " + t.FullName + " ──");

            // 方法：名字后面带上"是静态还是实例"，方便判断能不能挂 Postfix
            MethodInfo[] methods = t.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.DeclaredOnly);

            sb.AppendLine("  【方法】共 " + methods.Length + " 个");
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (m == null) continue;

                // 参数类型列表，挂补丁时要用它来精确指定重载
                StringBuilder args = new StringBuilder();
                ParameterInfo[] ps = m.GetParameters();
                for (int k = 0; k < ps.Length; k++)
                {
                    if (k > 0) args.Append(", ");
                    args.Append(ps[k].ParameterType.Name);
                }

                sb.AppendLine("    "
                    + (m.IsStatic ? "[静态] " : "[实例] ")
                    + m.ReturnType.Name + " " + m.Name
                    + "(" + args + ")");
            }

            // 属性：PotentiallyRelatedPawns 这类都是属性，背后是 get_ 方法
            PropertyInfo[] props = t.GetProperties(
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.DeclaredOnly);

            sb.AppendLine("  【属性】共 " + props.Length + " 个");
            for (int i = 0; i < props.Length; i++)
            {
                PropertyInfo p = props[i];
                if (p == null) continue;
                sb.AppendLine("    " + p.PropertyType.Name + " " + p.Name);
            }

            // 字段：缓存、计数器之类的，看得懂就能反推逻辑
            FieldInfo[] fields = t.GetFields(
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.DeclaredOnly);

            sb.AppendLine("  【字段】共 " + fields.Length + " 个");
            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo f = fields[i];
                if (f == null) continue;
                sb.AppendLine("    " + (f.IsStatic ? "[静态] " : "[实例] ")
                    + f.FieldType.Name + " " + f.Name);
            }
        }

        /// <summary>
        /// 【第二步】把"主角 对 女主"这一对的实际判断值打出来。
        ///
        /// 这一步才是关键：能直接看出是哪个条件不成立。
        /// 打个比方，如果日志显示
        ///   OpinionOf = 0、HasAnySocialMemoryWith = True、PotentiallyRelatedPawns 里没有她
        /// 那就说明"面板要的是关系（恋人/亲属），不看记忆"，
        /// 我们再补记忆也没用，得换别的办法。
        /// </summary>
        public static void DumpPairOnce()
        {
            if (dumpedPair) return;

            Pawn main = StoryProgress.GetMainCharacterCached();
            Pawn heroine = StoryProgress.GetHeroineCached();

            // 两个人还没同时在场（女主还没登场）→ 下次再试
            if (main == null || heroine == null) return;
            if (main.relations == null || heroine.relations == null) return;

            dumpedPair = true;

            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("[MiliraStory][诊断] ===== 主角↔女主 关系实测值 =====");
                sb.AppendLine("  " + main.LabelShort + " 看 " + heroine.LabelShort);
                sb.AppendLine("  OpinionOf            = " + main.relations.OpinionOf(heroine));
                sb.AppendLine("  反向 OpinionOf       = " + heroine.relations.OpinionOf(main));

                // HasAnySocialMemoryWith 不是 public，用反射调，免得编译不过
                sb.AppendLine("  HasAnySocialMemoryWith = " + CallBool(main.relations, "HasAnySocialMemoryWith", heroine));

                // 有没有"正式关系"（恋人/配偶/亲属）—— 面板可能只认这个
                sb.AppendLine("  有直接关系(Lover)    = " + main.relations.DirectRelationExists(PawnRelationDefOf.Lover, heroine));
                sb.AppendLine("  DirectRelations 条数 = " + CountDirectRelations(main, heroine));

                // 关系列表里到底有没有她（这是面板真正的数据源）
                sb.AppendLine("  PotentiallyRelatedPawns 里有她 = " + ListContains(main.relations.PotentiallyRelatedPawns, heroine));
                sb.AppendLine("  PotentiallyRelatedPawns 总人数 = " + CountOf(main.relations.PotentiallyRelatedPawns));

                // 我们的剧情记忆在不在
                sb.AppendLine("  剧情记忆条数（对女主） = " + CountStoryMemory(main, heroine));

                // 顺便把社交面板"当前应该显示的人"打出来，对照截图看差在哪
                sb.AppendLine("[MiliraStory][诊断] ===== 结束 =====");
                Log.Message(sb.ToString());
            }
            catch (Exception e)
            {
                Log.Warning("[MiliraStory][诊断] 实测关系时出错：" + e.Message);
            }
        }

        /// <summary>
        /// 反射调用一个"返回 bool、参数是一个 Pawn"的方法。
        /// 找不到方法就返回 -1（表示"查不了"），而不是 false，
        /// 免得把"没这个方法"误读成"结果是假"。
        /// </summary>
        private static string CallBool(object target, string methodName, Pawn arg)
        {
            try
            {
                MethodInfo m = target.GetType().GetMethod(
                    methodName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                    null,
                    new Type[] { typeof(Pawn) },
                    null);

                if (m == null) return "（没有这个方法）";
                object r = m.Invoke(target, new object[] { arg });
                return r == null ? "（返回空）" : r.ToString();
            }
            catch (Exception e)
            {
                return "（调用失败：" + e.GetType().Name + "）";
            }
        }

        /// <summary>
        /// 数一下 owner 和 other 之间有几条"直接关系"（恋人、亲属……）。
        /// 用公开的遍历接口，不碰内部字段。
        /// </summary>
        private static int CountDirectRelations(Pawn owner, Pawn other)
        {
            try
            {
                int count = 0;
                List<DirectPawnRelation> list = owner.relations.DirectRelations;
                if (list == null) return 0;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != null && list[i].otherPawn == other) count++;
                }
                return count;
            }
            catch
            {
                return -1;
            }
        }

        /// <summary>
        /// 遍历一个 Pawn 集合，看里面有没有目标。
        /// 注意不能直接对 IEnumerable 用 foreach 之后又 Count()，
        /// 原版这里返回的是迭代器，枚举两次会重算，所以一次遍历同时数人数和查存在。
        /// </summary>
        private static bool listHasCache;
        private static bool listHasValue;
        private static int listCountValue;

        private static void ScanList(IEnumerable<Pawn> source, Pawn target)
        {
            listHasCache = true;
            listHasValue = false;
            listCountValue = 0;

            if (source == null) return;

            foreach (Pawn p in source)
            {
                if (p == null) continue;
                listCountValue++;
                if (p == target) listHasValue = true;
            }
        }

        private static bool ListContains(IEnumerable<Pawn> source, Pawn target)
        {
            ScanList(source, target);
            return listHasValue;
        }

        private static int CountOf(IEnumerable<Pawn> source)
        {
            // 上一个函数已经扫过一遍了，这里直接用缓存，避免二次枚举
            if (listHasCache) return listCountValue;
            ScanList(source, null);
            return listCountValue;
        }

        /// <summary>
        /// 数一下 owner 记忆列表里"针对 other 的剧情记忆"有几条。
        /// 用来确认我们塞的那条占位记忆确实进去了。
        /// </summary>
        private static int CountStoryMemory(Pawn owner, Pawn other)
        {
            try
            {
                if (owner.needs == null || owner.needs.mood == null) return -1;
                if (owner.needs.mood.thoughts == null || owner.needs.mood.thoughts.memories == null) return -1;

                List<Thought_Memory> mems = owner.needs.mood.thoughts.memories.Memories;
                if (mems == null) return -1;

                int count = 0;
                for (int i = 0; i < mems.Count; i++)
                {
                    StoryThought_MemorySocial sm = mems[i] as StoryThought_MemorySocial;
                    if (sm == null) continue;
                    if (sm.otherPawn == other) count++;
                }
                return count;
            }
            catch
            {
                return -1;
            }
        }
    }
}
