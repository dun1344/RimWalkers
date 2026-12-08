// ═══════════════════════════════════════════════════════════════════════
//  Patch_StorySocial.cs — 用好感机制"改造"原版社交行为（2026-11-03 新增）
// ───────────────────────────────────────────────────────────────────────
//  【这个文件只做三件事】
//   ① 让"自动告白"可以被剧本关掉。
//   ② 拦掉剧本指定那一对之间的**日常社交好感**（闲聊、深谈、挖苦…），
//      让他们之间的好感只能由剧情事件推进。
//   ③ 严格模式（strictOpinion）下，把受控对"补回"社交面板 ——
//      因为好感恒为 0 会让原版面板把整行藏掉（见补丁 5 的说明）。
//
//  【为什么用 Harmony 而不是改 XML】
//  原版这几个行为没有提供任何 XML 开关：
//   · 自动告白是 InteractionWorker_RomanceAttempt 里的代码逻辑，
//     InteractionDef 的 XML 里根本没有 "enabled"/"weight" 这种字段；
//   · 社交记忆的数值是写死在 ThoughtDef 里的常量，没法"只对某一对人屏蔽"。
//  所以只能从代码层面介入。这是工坊里同类 mod 的通用做法。
//
//  【会不会影响别的 mod / 原版玩法】
//   · 只有当前剧本 JSON 明确写了 autoRomance:false / socialPairs 才生效；
//   · 没写 → 补丁直接放行（return true），行为与未装本 mod 完全一致；
//   · 两个补丁都做了 try/catch + 空引用检查，出错最多是"这次没拦住"，
//     绝不会让游戏报错或崩掉。
// ═══════════════════════════════════════════════════════════════════════

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MiliraStory.Story
{
    /// <summary>
    /// 补丁 ①：控制"自动告白"是否会发生。
    ///
    /// 【拦的是哪个方法】
    ///  InteractionWorker_RomanceAttempt.RandomSelectionWeight(Pawn initiator, Pawn recipient)
    ///  这是原版决定"这次社交要不要挑告白来执行"的权重函数。
    ///  返回 0 就等于"永远不会被挑中"，也就是不会自动告白。
    ///
    /// 【为什么返回 0 而不是拦住整个互动】
    ///  返回 0 是原版自己的语义 —— 游戏本来就会在权重为 0 时跳过这个互动。
    ///  比强行抛异常/置空安全得多，也和原版"这个互动现在不适用"的处理路径一致。
    ///
    /// 【只影响告白吗】
    ///  是。结婚、亲热、分手、社交打架走的是别的 InteractionWorker，
    ///  本补丁完全没碰它们，所以那些照常。
    /// </summary>
    [HarmonyPatch]
    public static class Patch_StorySocial_RomanceAttempt
    {
        /// <summary>
        /// 告诉 Harmony 要挂哪个方法。
        /// 用反射查找而不是直接写签名，这样将来游戏改了小参数也不至于整个 mod 起不来。
        /// </summary>
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(
                typeof(InteractionWorker_RomanceAttempt),
                "RandomSelectionWeight",
                new Type[] { typeof(Pawn), typeof(Pawn) });
        }

        /// <summary>找不到目标方法就不打补丁（游戏版本变了也不崩）</summary>
        private static bool Prepare()
        {
            return TargetMethod() != null;
        }

        /// <summary>
        /// Prefix —— 在游戏自己算权重之前插一脚。
        /// 返回 false 表示"别执行原方法了，直接用我给的返回值"。
        /// </summary>
        private static bool Prefix(ref float __result)
        {
            // 剧本没配置 / 没加载 → 放行，按原版走
            if (StoryOpinion.AutoRomanceAllowed()) return true;

            // 剧本明确关了自动告白 → 权重 0，永不被选中
            __result = 0f;
            return false;
        }
    }

    /// <summary>
    /// 补丁 ②：拦掉剧本指定那一对之间的日常社交好感。
    ///
    /// 【拦的是哪个方法】
    ///  MemoryThoughtHandler.TryGainMemory(...) —— 所有"获得一条心情/记忆"的总入口。
    ///  原版的闲聊（Chitchat）、深谈（DeepTalk）、挖苦（Slight）等
    ///  都是往这里塞一条 Thought_MemorySocial。
    ///
    /// 【为什么要拦三个重载】
    ///  原版有好几种调用方式（带 ThoughtDef 的、带 Thought_Memory 实例的、
    ///  带 precept 的）。我们只拦最常用的两种（ThoughtDef / Thought_Memory），
    ///  已经覆盖了日常社交的全部路径；剩下带 precept 的那个是宗教相关，
    ///  不影响普通社交，先不碰（拦多了反而危险）。
    ///
    /// 【怎么判断"该不该拦"】
    ///  交给 StoryOpinion.ShouldBlockSocialMemory 统一判断：
    ///    · 必须是 Thought_MemorySocial 家族（闲聊/深谈这类日常社交）
    ///    · 且这两个人正是剧本 socialPairs 里列的那一对
    ///  其它情况一律放行 —— 被打、被救、亲人去世这些照常记录。
    /// </summary>
    [HarmonyPatch]
    public static class Patch_StorySocial_BlockMemory_Def
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(
                typeof(MemoryThoughtHandler),
                "TryGainMemory",
                new Type[] { typeof(ThoughtDef), typeof(Pawn) });
        }

        private static bool Prepare()
        {
            return TargetMethod() != null;
        }

        /// <summary>
        /// Prefix：返回 false = 不执行原方法 = 这条记忆不会生成。
        /// 参数用 __0/__1/__instance 而不是写名字，
        /// 这样游戏改参数名也不会让补丁失效。
        /// </summary>
        private static bool Prefix(MemoryThoughtHandler __instance, ThoughtDef __0, Pawn __1)
        {
            try
            {
                if (__instance == null || __0 == null || __1 == null) return true;

                // 记忆属于谁（owner），以及社交对象（other）
                Pawn owner = __instance.pawn;
                if (owner == null) return true;

                if (StoryOpinion.ShouldBlockSocialMemory(__0, owner, __1))
                {
                    return false;   // 拦下：这两人之间不产生日常社交好感
                }
            }
            catch (Exception e)
            {
                // 判断出错时"放行"是最安全的：最坏结果只是好感照原版涨，
                // 而不是让游戏在每次获得记忆时都报错。
                Log.Warning("[MiliraStory] 社交记忆判断出错（已放行）：" + e.Message);
            }

            return true;
        }
    }

    /// <summary>
    /// 补丁 ③：同上，但拦的是"传入 Thought_Memory 实例"的那个重载。
    ///
    /// 【为什么要分开写两个类】
    ///  Harmony 的 TargetMethod 只能返回一个方法，
    ///  而这两个重载签名不同，所以拆成两个补丁类各自挂一个。
    ///  （StoryHarmony 里的 PatchAll(Assembly) 会自动把它们都装上，不用注册。）
    /// </summary>
    [HarmonyPatch]
    public static class Patch_StorySocial_BlockMemory_Instance
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(
                typeof(MemoryThoughtHandler),
                "TryGainMemory",
                new Type[] { typeof(Thought_Memory), typeof(Pawn) });
        }

        private static bool Prepare()
        {
            return TargetMethod() != null;
        }

        private static bool Prefix(MemoryThoughtHandler __instance, Thought_Memory __0, Pawn __1)
        {
            try
            {
                if (__instance == null || __0 == null || __1 == null) return true;

                Pawn owner = __instance.pawn;
                if (owner == null) return true;

                // 从实例里取它的 ThoughtDef 来判断是不是日常社交类
                ThoughtDef def = __0.def;
                if (StoryOpinion.ShouldBlockSocialMemory(def, owner, __1))
                {
                    return false;
                }
            }
            catch (Exception e)
            {
                Log.Warning("[MiliraStory] 社交记忆判断出错（已放行）：" + e.Message);
            }

            return true;
        }
    }

    /// <summary>
    /// 补丁 ④：彻底接管受控对的好感数值（2026-11-04 新增）。
    ///
    /// 【为什么前面两个拦截还不够】
    ///  前面两个补丁只拦"社交记忆的生成"。
    ///  但原版里还有**不经过记忆**的好感来源：
    ///   · 特质互斥（工作狂 vs 懒惰之类）直接算进总数；
    ///   · 亲属、恋人这类关系 Def 自带 opinionOffset；
    ///   · 别的 mod 也可能直接往 memories 里塞东西。
    ///  只拦入口，堵不住这些。
    ///
    /// 【所以改从"唯一的出口"下手】
    ///  Pawn_RelationsTracker.OpinionOf(Pawn) —— 游戏里问"我对这家伙多少好感"
    ///  全都走它（社交面板、告白判定、招募判定……）。
    ///  实测它**不是 virtual**（子类 override 会编译报错 CS0506），
    ///  所以只要在这里拦住，就没有第二条路能绕过去；
    ///  也正因为不是 virtual，别人的子类改写不会让我们的补丁失效。
    ///
    /// 【拦了以后返回什么】
    ///  只把"剧情事件给的那部分"加起来交给游戏（StoryOpinion.ComputeStoryOnlyOpinion）。
    ///  即：受控对之间的好感只由剧情推进，任何变量都影响不了。
    ///
    /// 【影响范围】
    ///   · 只有 StoryOpinion.IsControlledPair 为真（剧本 socialPairs 里声明过）时才接管；
    ///   · 其他人、其他 MOD、动物全都原样放行（return true）；
    ///   · 剧本没写 / 没加载 → 直接放行，行为与未装本 mod 完全一致。
    ///
    /// 【安全性】
    ///  这是个纯查询函数（没有副作用），我们的 Prefix 也只是读一遍记忆列表。
    ///  任何异常都 catch 住并放行原版逻辑，最坏情况是"这次没接管成功"，
    ///  绝不会让游戏报错或崩档。
    /// </summary>
    [HarmonyPatch]
    public static class Patch_StorySocial_StrictOpinion
    {
        /// <summary>
        /// 缓存"tracker 里哪个字段指向它的小人"。
        /// 第一次用到时反射找一次，之后直接用，避免每次查询都遍历字段。
        /// 找不到就是 null，补丁永远放行（等于没装）。
        /// </summary>
        private static FieldInfo cachedOwnerField;
        private static bool ownerFieldSearched;

        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(
                typeof(Pawn_RelationsTracker),
                "OpinionOf",
                new Type[] { typeof(Pawn) });
        }

        private static bool Prepare()
        {
            return TargetMethod() != null;
        }

        /// <summary>
        /// 反射找出 tracker 内部指向小人的那个字段。
        ///
        /// 【为什么是 internal 而不是 private】
        ///  隔壁 Patch_StorySocial_ShowControlledPair 也要用同一个"从 tracker 拿小人"的能力，
        ///  共享一份比复制一段靠谱（反射缓存也就只有一份）。
        ///
        /// 【为什么不写死字段名 "pawn"】
        ///  这个字段不是 public，写死名字一旦游戏改版就会静默失效。
        ///  改成"找第一个类型是 Pawn 的实例字段"，抗改名。
        ///  同时顺着 BaseType 往上找，兼容被继承的情况（BloodRelationTracker 等）。
        /// </summary>
        internal static Pawn GetOwner(Pawn_RelationsTracker tracker)
        {
            if (tracker == null) return null;

            if (!ownerFieldSearched)
            {
                ownerFieldSearched = true;
                try
                {
                    Type t = typeof(Pawn_RelationsTracker);
                    while (t != null && cachedOwnerField == null)
                    {
                        FieldInfo[] fields = t.GetFields(
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        for (int i = 0; i < fields.Length; i++)
                        {
                            if (fields[i].FieldType == typeof(Pawn))
                            {
                                cachedOwnerField = fields[i];
                                break;
                            }
                        }
                        t = t.BaseType;
                    }

                    if (Prefs.DevMode)
                    {
                        Log.Message(cachedOwnerField != null
                            ? "[MiliraStory] 好感接管：已定位 owner 字段 " + cachedOwnerField.Name
                            : "[MiliraStory] 好感接管：没找到 owner 字段，本补丁将不生效。");
                    }
                }
                catch (Exception e)
                {
                    Log.Warning("[MiliraStory] 查找 tracker.owner 失败（好感接管不生效）：" + e.Message);
                    cachedOwnerField = null;
                }
            }

            if (cachedOwnerField == null) return null;

            try
            {
                return cachedOwnerField.GetValue(tracker) as Pawn;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Prefix —— 在原版算好感之前插一脚。
        /// 返回 false 表示"不用执行原方法了，直接用我给的结果"。
        /// </summary>
        private static bool Prefix(Pawn_RelationsTracker __instance, Pawn __0, ref int __result)
        {
            try
            {
                // 剧本没开严格模式 → 完全按原版走（绝大多数剧本走这条）
                if (!StoryOpinion.StrictOpinionAllowed()) return true;

                // 对方无效（原版允许传 null 表示"无特定对象"）
                if (__0 == null) return true;

                Pawn owner = GetOwner(__instance);
                if (owner == null) return true;

                // 不是剧本声明的那一对 → 原版照旧
                if (!StoryOpinion.IsControlledPair(owner, __0)) return true;

                // 是受控对 → 只返回剧情给的那部分
                __result = StoryOpinion.ComputeStoryOnlyOpinion(owner, __0);
                return false;
            }
            catch (Exception e)
            {
                // 出错就放行原版逻辑，绝不影响游戏
                Log.Warning("[MiliraStory] 好感接管出错（已放行原版）：" + e.Message);
                return true;
            }
        }
    }

    /// <summary>
    /// ★ 补丁 5：让"受控对"重新出现在社交面板里。
    ///
    /// 【为什么要这个补丁】
    ///  严格模式让受控对之间的好感恒等于"只算剧情"（通常就是 0）。
    ///  而原版社交面板（SocialCardUtility）列人时，是靠
    ///  Pawn_RelationsTracker.PotentiallyRelatedPawns 这个属性筛出来的，
    ///  它内部的筛选条件里包含"好感不为 0 / 有社交记忆"。
    ///  好感恒 0 之后，这一对就整行从面板上消失，连 0 都不显示。
    ///
    ///  这是我们接管好感带来的副作用，不是原版设计，所以这里补回来：
    ///  在原版算完列表之后（Postfix），把剧本声明过的搭档追加进去。
    ///
    /// 【为什么挂 get_PotentiallyRelatedPawns 而不是别的地方】
    ///  这个属性是社交面板的"数据源"：面板拿着它返回的列表逐行绘制。
    ///  在数据源上补，绘制逻辑一行都不用改，将来原版改绘制也不影响我们。
    ///
    /// 【实现要点】
    ///  · 原属性返回的是编译器生成的迭代器（IEnumerable&lt;Pawn&gt;），
    ///    直接 Add 是加不进去的，所以这里用"把原列表抄进临时 List，
    ///    补完搭档后再整体换给 __result"的办法。
    ///  · 只在"严格模式 + 剧本声明了受控对"时才动手，其余一律原样返回。
    ///  · 任何异常都吞掉并保留原结果，绝不让游戏报错。
    /// </summary>
    [HarmonyPatch]
    public static class Patch_StorySocial_ShowControlledPair
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(
                typeof(Pawn_RelationsTracker),
                "get_PotentiallyRelatedPawns",
                new Type[] { });
        }

        private static bool Prepare()
        {
            return TargetMethod() != null;
        }

        /// <summary>
        /// Postfix —— 原版算完列表之后补人。
        /// </summary>
        private static void Postfix(Pawn_RelationsTracker __instance, ref IEnumerable<Pawn> __result)
        {
            try
            {
                // 剧本没开严格模式 → 面板本来就正常，什么都不用做
                if (!StoryOpinion.StrictOpinionAllowed()) return;

                Pawn owner = Patch_StorySocial_StrictOpinion.GetOwner(__instance);
                if (owner == null) return;

                // 找出"和 owner 配成受控对"的那些人
                List<Pawn> partners = new List<Pawn>();
                StoryOpinion.CollectControlledPartners(owner, partners);
                if (partners.Count == 0) return;

                // 把原列表抄出来（原结果是迭代器，不能直接 Add）
                List<Pawn> merged = new List<Pawn>();
                if (__result != null)
                {
                    foreach (Pawn p in __result)
                    {
                        if (p == null) continue;
                        if (!merged.Contains(p)) merged.Add(p);
                    }
                }

                // 补进受控搭档
                int added = 0;
                for (int i = 0; i < partners.Count; i++)
                {
                    Pawn partner = partners[i];
                    if (partner == null) continue;
                    if (merged.Contains(partner)) continue;
                    merged.Add(partner);
                    added++;
                }

                // 一个都没补进去 → 保持原样，省得白造一个 List
                if (added == 0) return;

                __result = merged;
            }
            catch (Exception e)
            {
                // 出错就保留原结果，社交面板顶多少显示一行，绝不影响游戏
                Log.Warning("[MiliraStory] 社交面板补人出错（已保留原结果）：" + e.Message);
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════
    // 补丁 6：让社交面板"愿不愿意画这一行"
    // ═══════════════════════════════════════════════════════════════
    //
    // 【为什么需要它】
    //   诊断日志证明了：她的名字其实已经在关系数据源里了
    //   （PotentiallyRelatedPawns 有她、剧情记忆也有 1 条），
    //   但社交面板依然不画这一行 —— 说明卡在面板自己的筛选上。
    //
    //   原版 SocialCardUtility 里有这么一个方法：
    //       static bool ShouldShowPawnRelations(Pawn pawn, Pawn other)
    //   面板逐行问它"这两人值不值得占一行"，答 false 就跳过不画。
    //   而它的判据里包含"好感不等于 0" —— 我们开了严格模式后，
    //   受控对之间的好感恒为 0，于是它一路答 false，整行消失。
    //
    // 【这个补丁做什么】
    //   在原版答"不显示"之后插一脚：只要这两人是剧本声明的受控对，
    //   就强行改成"显示"。数值仍然是我们算出来的 0，只是这一行能画出来。
    //
    // 【兼容性】
    //   · 只对剧本 socialPairs 里声明的那一对生效，其他人一律走原版判断。
    //   · 剧本没写 socialPairs（或没开严格模式）→ 整个补丁等于不存在。
    //   · 方法签名是从本机 Assembly-CSharp.dll 反射 dump 出来的
    //     （[静态] Boolean ShouldShowPawnRelations(Pawn, Pawn)），
    //     万一以后版本改了，Prepare() 返回 false，补丁自动不装。
    // ═══════════════════════════════════════════════════════════════
    [HarmonyPatch]
    public static class Patch_StorySocial_ShouldShowRelation
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(
                typeof(SocialCardUtility),
                "ShouldShowPawnRelations",
                new Type[] { typeof(Pawn), typeof(Pawn) });
        }

        private static bool Prepare()
        {
            return TargetMethod() != null;
        }

        /// <summary>
        /// Postfix —— 原版已经算出 __result 之后改口。
        /// 只把 false 翻成 true，从不把 true 翻成 false（不会妨碍原版显示）。
        /// </summary>
        private static void Postfix(Pawn __0, Pawn __1, ref bool __result)
        {
            try
            {
                // 原版说显示 → 不用管
                if (__result) return;

                // 不是严格模式 → 面板本来就正常，不插手
                if (!StoryOpinion.StrictOpinionAllowed()) return;

                // 这两人不是剧本声明的受控对 → 尊重原版结论
                if (!StoryOpinion.IsControlledPair(__0, __1)) return;

                // 是受控对 → 这一行必须能画出来
                __result = true;
            }
            catch (Exception e)
            {
                // 出错就当没这个补丁，绝不影响游戏
                Log.Warning("[MiliraStory] 社交面板显示判断出错（已按原版处理）：" + e.Message);
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════
    // 补丁 7：把受控搭档塞进"待绘制名单"
    // ═══════════════════════════════════════════════════════════════
    //
    // 【为什么还需要它】
    //   补丁 6 管的是"这一行画不画"，但更前面还有一关：
    //       static List<Pawn> PawnsForSocialInfo(Pawn pawn)
    //   它负责先列出一份"候选名单"，面板只遍历这份名单。
    //   如果她压根不在名单里，补丁 6 连被问到的机会都没有。
    //
    //   诊断数据表明 PotentiallyRelatedPawns 有她，但 PawnsForSocialInfo
    //   内部还可能按别的条件再筛一遍（比如直接关系/记忆数量），
    //   所以这里直接把受控搭档补进最终名单，一步到位。
    //
    // 【安全性】
    //   返回的是 List<Pawn>（引用类型），Postfix 里直接 Add 即可，
    //   不像迭代器那样还得先抄一份。加之前先判重，绝不重复。
    // ═══════════════════════════════════════════════════════════════
    [HarmonyPatch]
    public static class Patch_StorySocial_PawnsForSocialInfo
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(
                typeof(SocialCardUtility),
                "PawnsForSocialInfo",
                new Type[] { typeof(Pawn) });
        }

        private static bool Prepare()
        {
            return TargetMethod() != null;
        }

        /// <summary>
        /// Postfix —— 原版名单算完之后补人。
        /// </summary>
        private static void Postfix(Pawn __0, ref List<Pawn> __result)
        {
            try
            {
                if (__0 == null) return;
                if (!StoryOpinion.StrictOpinionAllowed()) return;

                List<Pawn> partners = new List<Pawn>();
                StoryOpinion.CollectControlledPartners(__0, partners);
                if (partners.Count == 0) return;

                // 原版可能返回 null（没人在名单上），这时自己造一个
                if (__result == null) __result = new List<Pawn>();

                for (int i = 0; i < partners.Count; i++)
                {
                    Pawn partner = partners[i];
                    if (partner == null) continue;
                    if (partner == __0) continue;
                    if (partner.Dead) continue;
                    if (__result.Contains(partner)) continue;
                    __result.Add(partner);
                }
            }
            catch (Exception e)
            {
                Log.Warning("[MiliraStory] 社交面板名单补人出错（已保留原结果）：" + e.Message);
            }
        }
    }
}
