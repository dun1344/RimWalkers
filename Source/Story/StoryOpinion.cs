// ═══════════════════════════════════════════════════════════════════════
//  StoryOpinion.cs — galgame 式好感度（2026-11-03 新增）
// ───────────────────────────────────────────────────────────────────────
//  【这个文件解决什么问题】
//  原版 RimWorld 的好感是被"日常社交"慢慢刷上去的：
//  两个人放在一起干活，闲聊一次 +0.66，聊上几十次就成好朋友，
//  好感够高还会自己跑去"告白"变成恋人 —— 这会打乱剧情节奏。
//  剧情里她这会儿明明还很冷淡，关系面板却一片红心，观感就崩了。
//
//  所以这里提供三件事，全部由**剧本 JSON**声明，代码里绝不写死角色名：
//   ① 关掉自动告白     → JSON 顶层 "autoRomance": false
//   ② 受控两人之间不产生日常社交好感 → JSON 顶层 "socialPairs": [...]
//   ③ 剧情事件加好感   → 节点上写 "opinion": 12
//
//  【不写这些字段会怎样】
//  一句话都不写 = 完全原版行为，旧剧本一句代码都不用改。
//
//  【将来写新剧本的人需要知道的】
//  所有规则都从 StoryData 读，不存在"这局开了这个机制就影响了下一局"的问题
//  （一个存档同一时间只跑一个剧本，storyId 是单值）。
// ═══════════════════════════════════════════════════════════════════════

using System.Collections.Generic;
using Verse;
using RimWorld;

namespace MiliraStory.Story
{
    /// <summary>
    /// 剧情专用好感记忆 —— 就是"因为剧情发生了这件事，我对你的印象变了"。
    ///
    /// 【为什么不直接用原版记忆】
    ///  原版的社会记忆（闲聊、深谈）数值是写死在 ThoughtDef 里的，
    ///  我们想在剧情里想加多少就加多少，所以自己写一个能带参数的记忆类：
    ///  每条记忆自己存一个 customOffset，OpinionOffset() 直接返回它。
    ///
    /// 【它会显示在哪】
    ///  小人 → 社交 标签页里，和"闲聊""深谈"那些并排，
    ///  文案就是 MiliraStory_StoryOpinion 这个 ThoughtDef 的 label。
    /// </summary>
    public class StoryThought_MemorySocial : Thought_MemorySocial
    {
        /// <summary>
        /// 这条记忆给人加多少好感（可以负数）。
        /// 存进存档，读档后数值不变。
        /// </summary>
        public int customOffset = 0;

        /// <summary>
        /// 游戏问"这条记忆值多少好感"。
        /// 【注意】原版这里是方法不是属性，返回类型必须是 float，
        ///   写成属性会编译报 CS0544，写成 int 会报 CS0508。
        /// </summary>
        public override float OpinionOffset()
        {
            return (float)customOffset;
        }

        /// <summary>存档 —— 把 customOffset 一起写进去</summary>
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref customOffset, "msOpinion", 0);
        }
    }

    /// <summary>
    /// 好感度的运行时工具：身份别名解析、受控对判断、加好感。
    /// 全是静态方法，不需要实例化。
    /// </summary>
    public static class StoryOpinion
    {
        // ── 身份别名 ───────────────────────────────────────────────────
        //
        // 【为什么用"别名"而不是直接存 Pawn 或名字】
        //  剧本 JSON 是纯文本，写不了 Pawn 引用；
        //  写名字又会被玩家改名/换角色搞坏。
        //  所以剧本里写 "main"/"heroine" 这种**身份**，
        //  运行时再翻译成当前存档里的真实小人。
        //  这样同一个剧本换个角色也能跑，代码里也绝不出现具体人名。

        /// <summary>主角（剧本里的"你"）</summary>
        public const string ROLE_MAIN = "main";

        /// <summary>女主</summary>
        public const string ROLE_HEROINE = "heroine";

        /// <summary>
        /// 把身份别名翻译成真实小人。认不出来返回 null（调用方要能接受 null）。
        ///
        /// 【认人的依据】StoryProgress 里缓存的那两个引用：
        ///   main    → GetMainCharacterCached()（殖民地里 thingIDNumber 最小的人）
        ///   heroine → GetHeroineCached()（本 mod 生成的那个塞琳，还没生成时是 null）
        /// 这就是为什么**前传阶段加好感没有任何效果** ——
        /// 那时候她还没进存档，返回 null，我们直接跳过。
        /// </summary>
        public static Pawn ResolveRole(string role)
        {
            if (string.IsNullOrEmpty(role)) return null;

            // 大小写不敏感，"Main"/"MAIN" 都能认
            string key = role.Trim().ToLowerInvariant();

            if (key == ROLE_MAIN) return StoryProgress.GetMainCharacterCached();
            if (key == ROLE_HEROINE) return StoryProgress.GetHeroineCached();

            // 认不出来的别名：不报错，只是这一条不生效。
            // 这样剧本作者打错字也不会让整个游戏报错。
            return null;
        }

        /// <summary>取当前剧本的好感配置。剧本还没加载时返回 null。</summary>
        private static StoryData GetStory()
        {
            StoryProgress comp = Current.Game == null ? null : Current.Game.GetComponent<StoryProgress>();
            if (comp == null) return null;
            return comp.Story;
        }

        // ── ① 自动告白开关 ────────────────────────────────────────────

        /// <summary>
        /// 现在允许原版自动告白吗？
        ///
        /// 【谁会问】Patch_StorySocial 里的告白补丁。
        /// 【默认值】true —— 剧本没写 autoRomance 就是原版行为。
        /// </summary>
        public static bool AutoRomanceAllowed()
        {
            StoryData data = GetStory();
            if (data == null) return true;   // 剧本没加载：不干扰原版
            return data.autoRomance;
        }

        // ── ② 受控对：这两人之间不产生日常社交好感 ─────────────────────

        /// <summary>
        /// <paramref name="a"/> 和 <paramref name="b"/> 是不是剧本指定"好感只由剧情控制"的一对？
        ///
        /// 【判断顺序】
        ///   1. 剧本里没配 socialPairs → 直接 false（绝大多数情况，最快）
        ///   2. 两个人有任一为空 → false
        ///   3. 同一个人 → false（自己跟自己不构成社交）
        ///   4. 逐个比对 socialPairs，**两个方向都算**
        ///      （a→b 和 b→a 是同一对，不能只认一个方向）
        /// </summary>
        public static bool IsControlledPair(Pawn a, Pawn b)
        {
            if (a == null || b == null) return false;
            if (a == b) return false;

            StoryData data = GetStory();
            if (data == null) return false;
            if (data.socialPairs == null || data.socialPairs.Count == 0) return false;

            for (int i = 0; i < data.socialPairs.Count; i++)
            {
                StorySocialPair pair = data.socialPairs[i];
                if (pair == null) continue;

                Pawn pa = ResolveRole(pair.a);
                Pawn pb = ResolveRole(pair.b);
                if (pa == null || pb == null) continue;

                // 两个方向都算同一对
                if ((pa == a && pb == b) || (pa == b && pb == a)) return true;
            }
            return false;
        }

        /// <summary>
        /// 这条社交记忆该不该被拦下来？
        ///
        /// 【谁会问】Patch_StorySocial 拦截 MemoryThoughtHandler.TryGainMemory 时。
        /// <paramref name="owner"/> 是"记忆属于谁"，<paramref name="other"/> 是社交对象。
        ///
        /// 【为什么要看 ThoughtDef 的类型】
        ///   我们不能一刀切拦掉这两个人之间的**所有**记忆 ——
        ///   那样连"救命之恩 +15""恋人 +40"这种剧情相关的也拦了。
        ///   只拦 Thought_MemorySocial 家族（闲聊、深谈、挖苦这些日常社交），
        ///   其它（被打、被救、丧亲）照常。
        /// </summary>
        /// <summary>
        /// 把"和 <paramref name="owner"/> 配成受控对的那几个人"收集到 <paramref name="outPartners"/> 里。
        ///
        /// 【谁会用】Patch_StorySocial_ShowControlledPair —— 社交面板补人用。
        ///
        /// 【为什么需要这个】
        ///  严格模式（strictOpinion）把受控对之间的好感强行按"只算剧情"来返回，
        ///  于是他们之间的好感恒为 0。而原版社交面板列人时，
        ///  正是靠"好感不为 0"来决定这一行要不要出现的，
        ///  结果就是：人还在殖民地，社交面板里却整行消失，连 0 都看不到。
        ///  这不是原版设计，是我们接管好感带来的副作用。
        ///  所以这里把"剧本声明过的那一对"单独找出来，交给补丁补回列表。
        ///
        /// 【为什么不遍历所有人再判断】
        ///  遍历全部小人再逐对解析身份，没必要。
        ///  剧本里声明的受控对通常只有一两对，直接顺着 socialPairs 找 owner 的搭档最省。
        /// </summary>
        public static void CollectControlledPartners(Pawn owner, System.Collections.Generic.List<Pawn> outPartners)
        {
            if (owner == null || outPartners == null) return;

            StoryData data = GetStory();
            if (data == null) return;
            if (data.socialPairs == null || data.socialPairs.Count == 0) return;

            for (int i = 0; i < data.socialPairs.Count; i++)
            {
                StorySocialPair pair = data.socialPairs[i];
                if (pair == null) continue;

                Pawn pa = ResolveRole(pair.a);
                Pawn pb = ResolveRole(pair.b);
                if (pa == null || pb == null) continue;

                // 找出这一对里"不是 owner"的那个，就是搭档
                Pawn partner = null;
                if (pa == owner) partner = pb;
                else if (pb == owner) partner = pa;
                if (partner == null) continue;
                if (partner == owner) continue;

                // 同一搭档只加一次（剧本可能重复声明同一对）
                if (!outPartners.Contains(partner)) outPartners.Add(partner);
            }
        }

        /// <summary>
        /// 确保 <paramref name="owner"/> 心里有一条"针对 <paramref name="other"/> 的剧情社交记忆"。
        ///
        /// 【为什么需要这个 —— 这是社交面板看不见人的治本办法】
        ///  严格模式让两人之间的好感恒为 0。
        ///  原版判断"这两个人算不算认识 / 要不要列进社交面板"，
        ///  依据是 Pawn_RelationsTracker.PotentiallyRelatedPawns，
        ///  而它内部的条件是"有社交记忆"或"好感不为 0"。
        ///  我们两样都没有 → 判定为"陌生人" → 面板整行不显示。
        ///
        ///  所以这里主动给双方各塞一条**数值为 0 的剧情记忆**：
        ///   · 它让原版认定"这两个人确实有关系" → 面板正常列出；
        ///   · 它的 customOffset 是 0 → 好感数字仍然是剧情给的那个（通常是 0）；
        ///   · 它是我们自己实现的记忆类，不进心情、不影响别的系统。
        ///
        ///  这比在面板上打补丁稳：不依赖原版 UI 的内部结构，改版也不容易坏。
        ///
        /// 【幂等】已经有任意一条"针对 other 的剧情记忆"就什么都不做。
        /// </summary>
        public static void EnsureStoryMemory(Pawn owner, Pawn other)
        {
            if (owner == null || other == null) return;
            if (owner == other) return;
            if (owner.Dead) return;
            if (owner.needs == null || owner.needs.mood == null) return;
            if (owner.needs.mood.thoughts == null || owner.needs.mood.thoughts.memories == null) return;

            try
            {
                // 已经有一条了 → 什么都不用做
                List<Thought_Memory> mems = owner.needs.mood.thoughts.memories.Memories;
                if (mems != null)
                {
                    for (int i = 0; i < mems.Count; i++)
                    {
                        Thought_MemorySocial social = mems[i] as Thought_MemorySocial;
                        if (social == null) continue;
                        if (social.otherPawn != other) continue;
                        if (social.def != null && social.def.defName == GetOpinionThoughtDefName())
                        {
                            return;
                        }
                    }
                }

                // allowZero = true：这一步的目的就是"放一条数值为 0 的占位记忆"，
                // 让原版社交面板认定这两人有关系（0 分也照样列出来）。
                AddOneCore(owner, other, 0, true);
            }
            catch (System.Exception e)
            {
                if (Prefs.DevMode)
                {
                    Log.Warning("[MiliraStory] 补关系记忆失败：" + e.Message);
                }
            }
        }

        /// <summary>
        /// 把所有受控对都补上"数值为 0 的剧情记忆"（双向）。
        ///
        /// 【谁会用】StoryProgress 定时调用（每 0.5 秒一次，只有一两对人，开销可忽略）。
        /// 目的就是让原版社交面板永远认得这一对，
        /// 不会因为"好感是 0"就把他们当成陌生人从面板上抹掉。
        /// </summary>
        public static void EnsureControlledPairMemories()
        {
            StoryData data = GetStory();
            if (data == null) return;
            if (data.socialPairs == null || data.socialPairs.Count == 0) return;

            for (int i = 0; i < data.socialPairs.Count; i++)
            {
                StorySocialPair pair = data.socialPairs[i];
                if (pair == null) continue;

                Pawn pa = ResolveRole(pair.a);
                Pawn pb = ResolveRole(pair.b);
                if (pa == null || pb == null) continue;

                EnsureStoryMemory(pa, pb);
                EnsureStoryMemory(pb, pa);
            }
        }

        public static bool ShouldBlockSocialMemory(ThoughtDef thoughtDef, Pawn owner, Pawn other)
        {
            if (thoughtDef == null || owner == null || other == null) return false;

            // 必须是"社交类"记忆才拦。thoughtClass 为空的按非社交处理。
            if (thoughtDef.thoughtClass == null) return false;
            if (!typeof(Thought_MemorySocial).IsAssignableFrom(thoughtDef.thoughtClass)) return false;

            // ★★ 我们自己写的剧情记忆必须放行 ★★
            //   原因是本方法在判断"是不是社交记忆"时看的是继承关系，
            //   而 StoryThought_MemorySocial 就是从 Thought_MemorySocial 继承来的，
            //   如果不在这里先放行，那么"剧情真的要加好感"（Add / EnsureStoryMemory）
            //   也会被自己的补丁拦下来 —— 结果是剧情好感永远加不上去，机制等于失效。
            //
            //   拦的只应该是"原版日常社交"（闲聊、深谈、特质不合那些），
            //   剧情指定的记忆是我们要主动塞进去的东西。
            if (typeof(StoryThought_MemorySocial).IsAssignableFrom(thoughtDef.thoughtClass)) return false;
            if (thoughtDef.defName == GetOpinionThoughtDefName()) return false;

            return IsControlledPair(owner, other);
        }

        // ── ③ 剧情加好感 ──────────────────────────────────────────────

        /// <summary>
        /// 给 <paramref name="a"/> 和 <paramref name="b"/> **双方**各加一笔好感。
        ///
        /// 【为什么是双向】
        ///  原版好感天然是双向的（A 对 B、B 对 A 各存一份）。
        ///  剧情里发生一件好事，两个人的关系是同时变化的。
        ///
        /// <paramref name="amount"/> 是点数（闲聊一次 +0.66，深谈一次 +15），
        /// 可以为负。
        ///
        /// 【这里能不能被拦下来？】
        ///  不能。这个函数直接往 memories 里塞自定义记忆，
        ///  和 Patch_StorySocial 拦的"日常社交记忆生成"是两条路。
        ///  这正是设计意图：剧情说了要加就加，日常社交才被限制。
        /// </summary>
        public static void Add(Pawn a, Pawn b, int amount)
        {
            if (a == null || b == null) return;
            if (a == b) return;
            if (amount == 0) return;

            // 两个人各记一笔（互相的印象）
            AddOne(a, b, amount);
            AddOne(b, a, amount);
        }

        /// <summary>
        /// 只给单方加（<paramref name="owner"/> 对 <paramref name="other"/> 的印象）。
        /// 想做"她单方面讨厌你"这种剧情时用这个。
        /// </summary>
        public static void AddOne(Pawn owner, Pawn other, int amount)
        {
            AddOneCore(owner, other, amount, false);
        }

        /// <summary>
        /// 剧本里配置的"剧情好感记忆"叫什么名字。
        ///
        /// 剧本 JSON 顶层可以写 "opinionThoughtDef" 换成别的 Def；
        /// 不写就用本 mod 自带的 MiliraStory_StoryOpinion。
        /// 抽成一个方法，是为了让"加好感"和"补 0 值占位记忆"用的是同一个名字，
        /// 将来剧本改了 Def 名，两处一起跟着变，不会对不上。
        /// </summary>
        private static string GetOpinionThoughtDefName()
        {
            StoryData data = GetStory();
            if (data != null && !string.IsNullOrEmpty(data.opinionThoughtDef))
            {
                return data.opinionThoughtDef;
            }
            return "MiliraStory_StoryOpinion";
        }

        /// <summary>
        /// 真正干活的版本。
        ///
        /// <paramref name="allowZero"/> 是给"补一条数值为 0 的占位记忆"用的：
        ///   正常加好感时 amount == 0 没有意义（等于什么都没发生），直接返回；
        ///   但社交面板要靠"存在一条记忆"才肯把这一对列出来，
        ///   那种情况下我们必须塞一条 0 进去，于是传 allowZero = true。
        /// </summary>
        private static void AddOneCore(Pawn owner, Pawn other, int amount, bool allowZero)
        {
            if (owner == null || other == null) return;
            if (owner == other) return;
            if (amount == 0 && !allowZero) return;

            // 死人、没脑子的（动物）不处理 —— 没有情绪系统
            if (owner.Dead || owner.needs == null || owner.needs.mood == null) return;
            if (owner.needs.mood.thoughts == null || owner.needs.mood.thoughts.memories == null) return;

            try
            {
                // 取剧本指定的那个 ThoughtDef（默认是本 mod 自带的）
                string defName = GetOpinionThoughtDefName();

                ThoughtDef def = DefDatabase<ThoughtDef>.GetNamedSilentFail(defName);
                if (def == null)
                {
                    // 只在 DevMode 刷日志，避免正常游戏里刷屏
                    if (Prefs.DevMode)
                    {
                        Log.Warning("[MiliraStory] 找不到好感记忆 ThoughtDef '" + defName
                                  + "'，这一笔好感没有加。");
                    }
                    return;
                }

                // 造一条记忆，把数值塞进去，然后交给游戏。
                // ★ ThoughtMaker.MakeThought 的返回类型是基类 Thought，
                //   不是 Thought_Memory（只有带记忆的 ThoughtDef 才会产出子类），
                //   所以必须先转型，不能直接赋给 Thought_Memory 变量（会报 CS0266）。
                Thought_Memory memory = ThoughtMaker.MakeThought(def) as Thought_Memory;
                if (memory == null) return;

                // 如果这个 ThoughtDef 的 thoughtClass 指向我们的类（默认就是），
                // 这里能成功转型并把数值写进去。
                StoryThought_MemorySocial custom = memory as StoryThought_MemorySocial;
                if (custom != null)
                {
                    custom.customOffset = amount;
                }
                else
                {
                    // 剧本作者把 opinionThoughtDef 改成了别的（非本 mod 的）ThoughtDef，
                    // 那数值就由那个 Def 自己决定，我们只能"触发一下"。
                    if (Prefs.DevMode)
                    {
                        Log.Warning("[MiliraStory] 好感记忆 '" + defName
                                  + "' 不是 StoryThought_MemorySocial，数值 " + amount + " 无法写入。");
                    }
                }

                // 真正加进记忆列表（第二个参数会顺便设置 otherPawn，
                // 这样关系面板里能显示"因为和谁发生了这件事"）
                owner.needs.mood.thoughts.memories.TryGainMemory(memory, other);

                // 数值为 0 的占位记忆是给面板看的，不值得刷屏，所以不打这条日志
                if (Prefs.DevMode && !(allowZero && amount == 0))
                {
                    Log.Message("[MiliraStory] 好感事件：" + owner.LabelShort + " → "
                              + other.LabelShort + " " + (amount > 0 ? "+" : "") + amount);
                }
            }
            catch (System.Exception e)
            {
                Log.Warning("[MiliraStory] 加好感时出错（不影响游戏）：" + e.Message);
            }
        }

        /// <summary>
        /// 播到一个剧情节点时调用 —— 如果这个节点写了 opinion，就给两人加好感。
        ///
        /// 【谁会调】Window_Galgame.ResolveCurrentNode（每换一个节点调一次）。
        ///
        /// 【重复调用会不会重复加】
        ///   不会。扣分记录存在 StoryProgress 的 opinionAppliedNodes 里（进存档），
        ///   同一个节点 id 只结算一次，读档重播也不会加第二遍。
        /// </summary>
        public static void ApplyNodeOpinion(StoryNode node)
        {
            if (node == null) return;
            if (node.opinion == 0) return;              // 绝大多数节点走这条
            if (string.IsNullOrEmpty(node.id)) return;

            StoryProgress comp = Current.Game == null ? null : Current.Game.GetComponent<StoryProgress>();
            if (comp == null) return;

            // 已经结算过这个节点 → 跳过
            if (comp.HasOpinionApplied(node.id)) return;

            Pawn from = ResolveRole(node.opinionFrom);
            Pawn with = ResolveRole(node.opinionWith);

            // 任何一方还没登场（比如前传阶段她还没进存档）→ 记下"已处理"但不加分。
            // 记下的原因：避免玩家反复读档时这里被反复尝试。
            if (from == null || with == null)
            {
                if (Prefs.DevMode)
                {
                    Log.Message("[MiliraStory] 节点 " + node.id + " 的好感事件跳过："
                              + "（" + node.opinionFrom + " / " + node.opinionWith
                              + "）有一方还没登场。");
                }
                comp.MarkOpinionApplied(node.id);
                return;
            }

            Add(from, with, node.opinion);
            comp.MarkOpinionApplied(node.id);
        }

        // ── ④ 严格模式：好感数值只认剧情 ──────────────────────────────

        /// <summary>
        /// 现在要不要"彻底接管"受控对的好感数值？
        ///
        /// 【它和前面两个开关什么关系】
        ///   · autoRomance:false  → 只管"会不会自己跑来告白"；
        ///   · socialPairs        → 只管"日常社交会不会生成新的记忆"；
        ///   · 本开关（strictOpinion）→ 直接把**好感总数**换掉：
        ///     无论原版往记忆里塞了多少东西（含特质冲突、被侮辱、亲属加成、
        ///     恋人加成），只要这两人在 socialPairs 里，面板上显示的数字
        ///     就只由我们自己算。
        ///
        /// 【为什么要加这一层】
        ///   实测发现原版除了"社交记忆"，还有别的变量会影响好感：
        ///   特质互斥（工作狂 vs 懒惰）、亲属关系自带 offset、
        ///   以及一些 mod 直接改记忆列表的操作。
        ///   只拦记忆生成堵不住这些，所以要从唯一的数值出口 OpinionOf 上兜底。
        ///
        /// 【默认 true】
        ///   因为 socialPairs 的语义本来就是"这一对的好感只由剧情管"，
        ///   不接管等于没做到。若某个剧本只想关掉新记忆生成、仍要原版算总数，
        ///   在 JSON 顶层写 "strictOpinion": false 即可回到旧行为。
        /// </summary>
        public static bool StrictOpinionAllowed()
        {
            StoryData data = GetStory();
            if (data == null) return false;   // 剧本没加载：一律不接管
            return data.strictOpinion;
        }

        /// <summary>
        /// 只统计"剧情给的好感"，忽略原版一切来源。
        ///
        /// 【谁会调】Patch_StorySocial_StrictOpinion 里拦 OpinionOf 时。
        ///
        /// 【为什么自己遍历记忆而不是问原版要一个数】
        ///  原版没有"只算某一类 ThoughtDef"的接口，
        ///  ThoughtHandler 也查不到"这条记忆是谁给的"。
        ///  我们自己的记忆类 StoryThought_MemorySocial 带 customOffset 字段，
        ///  在内存里挨个看一遍最简单、也最准（几十条，开销可忽略）。
        ///
        /// 【算法】
        ///  拿出 owner 的所有情绪记忆 → 挑出其中的社交记忆 →
        ///  只看"对象是 other"的那些 → 把各自的 OpinionOffset() 加起来取整。
        ///
        /// 【为什么用基类 Thought_MemorySocial 而不是只认我们自己的类】
        ///  原版社交记忆（闲聊等）也是这个基类；
        ///  走基类可以顺手把它们算进去 —— 虽然正常流程下它们已经在
        ///  ShouldBlockSocialMemory 那里被拦掉了，但旧存档里可能还留着，
        ///  这里保证"算出 0"而不是"漏算成原版数值"。
        ///  注意：我们自己的类重写了 OpinionOffset()，
        ///  所以 customOffset 会自然参与求和，不需要单独判断。
        /// </summary>
        public static int ComputeStoryOnlyOpinion(Pawn owner, Pawn other)
        {
            if (owner == null || other == null) return 0;
            if (owner.Dead) return 0;

            // 情绪系统不全的人（动物、某些 mod 种族）没有记忆列表，直接 0
            if (owner.needs == null || owner.needs.mood == null) return 0;
            if (owner.needs.mood.thoughts == null) return 0;
            if (owner.needs.mood.thoughts.memories == null) return 0;

            // 用 float 累加、最后再取整。
            // 原因：原版社交记忆的单项权重是小数（闲聊 +0.66），
            // 如果每条都先取整再加，十条闲聊会全被截成 0；
            // 先累加再取整才和原版的算法一致。
            float total = 0f;

            try
            {
                System.Collections.Generic.List<Thought_Memory> mems =
                    owner.needs.mood.thoughts.memories.Memories;
                if (mems == null) return 0;

                for (int i = 0; i < mems.Count; i++)
                {
                    Thought_Memory mem = mems[i];
                    if (mem == null) continue;

                    // 必须是社交记忆，且对象正是 other
                    Thought_MemorySocial social = mem as Thought_MemorySocial;
                    if (social == null) continue;
                    if (social.otherPawn != other) continue;

                    // 逐条取它自己声明的权重（可能是负的）
                    total += social.OpinionOffset();
                }
            }
            catch (System.Exception e)
            {
                // 出错就当作"没有剧情好感"，绝不让它把游戏搞崩
                if (Prefs.DevMode)
                {
                    Log.Warning("[MiliraStory] 统计剧情好感时出错（按 0 处理）：" + e.Message);
                }
                return 0;
            }

            return (int)total;
        }
    }
}
