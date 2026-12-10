// ═══════════════════════════════════════════════════════════════════════
//  StoryData.cs — 剧本的数据结构
// ───────────────────────────────────────────────────────────────────────
//  【这一层做什么】
//  把 JSON 里写的剧情，翻译成 C# 能理解的对象。JSON 是给"写剧情的人"看的，
//  这里的类是给"跑剧情的代码"看的。
//
//  【剧情文件长什么样】（完整示例见 Story/Story_Milira.json）
//  {
//    "id": "milira_main",
//    "title": "银翼之下",
//    "raceDefName": "Milira_Race",          ← 目标种族，用来判断"这一局是不是该演这出戏"
//    "startNode": "prologue",                ← 从哪个节点开始
//    "nodes": {                              ← 所有节点，用 id 索引
//      "prologue": {
//        "speaker": "旁白",
//        "text": "……",
//        "background": "Story/bg_night",     ← Textures/ 下的相对路径，没有就纯黑
//        "portrait": "Story/heroine_sailin",  ← 立绘（角色底图），同上
//        "expression": "shy",                 ← 表情差分：实际读 heroine_sailin_shy
//                                                不写 = 底图；缺图自动回退底图
//        "next": "node2"                     ← 下一句；没有就是本节点结束
//      },
//      "node2": {
//        "speaker": "米莉拉",
//        "text": "你要选择……",
//        "choices": [                        ← 有 choices 就不看 next
//          { "text": "接受", "next": "good_path" },
//          { "text": "拒绝", "next": "bad_path" }
//        ]
//      }
//    },
//    "milestones": [                         ← 里程碑：达成条件就弹信封
//      {
//        "id": "day3",
//        "letterTitle": "银翼之下",
//        "letterText": "已经第三天了……",
//        "condition": { "type": "daysPassed", "value": 3 },
//        "node": "chapter1"                  ← 点「继续」后进入哪个节点
//      }
//    ]
//  }
//
//  【里程碑条件类型】（condition.type 可选值）
//    daysPassed      游戏内过了多少天        value = 天数
//    colonists       殖民地人口至少多少       value = 人数
//    killCount       累计击杀至少多少         value = 数量
//    itemCount       地图上某物至少多少个     value = 数量, defName = 物的 defName
//    hasMiliraPawn   殖民地里有米莉拉        value 忽略
//    always         无条件（开局立刻触发）
//
//  【给接手的人】
//  要加新的条件类型 → 见 MilestoneCondition.cs 的 Evaluate()，加一个 case 即可。
// ═══════════════════════════════════════════════════════════════════════

using System.Collections.Generic;
using Verse;
using RimWorld;

namespace RimWalkers.Story
{
    /// <summary>
    /// 一句对话 / 一个界面。
    /// 有 choices 时显示按钮让人选；没有时点任意处继续（或按 next 自动走）。
    /// </summary>
    public class StoryNode
    {
        /// <summary>节点 id，在 nodes 字典里的键</summary>
        public string id;

        /// <summary>说话的人。留空则当旁白处理（不显示名字栏）</summary>
        public string speaker;

        /// <summary>正文。支持 \n 换行</summary>
        public string text;

        /// <summary>背景贴图路径（相对 Textures/，不带扩展名）。空 = 纯黑</summary>
        public string background;

        /// <summary>
        /// 立绘贴图路径 —— 这里写的是**角色底图**，不含表情。
        /// 如 "Story/heroine_sailin"。空 = 不显示立绘。
        ///
        /// 【为什么不把表情直接写进这个路径】
        ///   那样每个节点都要写全 "Story/heroine_sailin_shy"，
        ///   角色一多就是复制粘贴灾难，写错一个字黑屏。
        ///   表情单独放 <see cref="expression"/>，由 StoryPortrait 拼路径。
        /// </summary>
        public string portrait;

        /// <summary>
        /// 立绘的表情差分（2026-12-10 新增）。
        ///
        /// 【写法】只写一个词，如 "smile" / "shy" / "sad"，
        ///   实际读的图是 portrait + "_" + expression。
        ///
        /// 【不写 / 写 normal】= 读底图本身（老剧情一行不用改）。
        ///
        /// 【找不到差分】自动退回底图，不会崩、不会紫粉方格。
        ///   所以美术可以先把底图交上来，表情一张张补。
        ///
        /// 【推荐清单】见 StoryPortrait.KNOWN_EXPRESSIONS。
        ///   那是建议不是限制，写清单外的词也能跑。
        /// </summary>
        public string expression;

        /// <summary>下一句的节点 id。没有则为剧情本段结束</summary>
        public string next;

        /// <summary>选项列表。非空时忽略 next</summary>
        public List<StoryChoice> choices = new List<StoryChoice>();

        /// <summary>是否走打字机效果（默认 true）</summary>
        public bool typewriter = true;

        /// <summary>本节点是否应该在显示时暂停游戏（默认 true）</summary>
        public bool pauseGame = true;

        // ── 好感度（2026-11-03 新增，做 galgame 式好感用）──────────────

        /// <summary>
        /// 播到这一句时，给两个人各加多少好感。0 / 不写 = 什么都不加。
        ///
        /// 【为什么是"两个人各加"而不是单向】
        ///   RimWorld 的好感本来就是个双向数（A 对 B 的印象、B 对 A 的印象），
        ///   剧情里发生一件好事，两个人的关系是同时加深的。
        ///   如果将来剧情需要单向（比如她单方面讨厌你），
        ///   用 opinionFrom / opinionWith 指成同一对人、然后靠负分表达即可。
        ///
        /// 【这个数值是"点数"，不是百分比】
        ///   原版闲聊一次 +0.66、深谈一次 +15。
        ///   所以剧情事件写 10 就相当于一次深谈，写 30 就是"这件大事记住了"。
        /// </summary>
        public int opinion = 0;

        /// <summary>
        /// 好感的"发起方"用哪个身份。默认 "main"（主角）。
        /// 这个 key 不是角色名字，是剧本里的**身份别名** ——
        /// 换角色、改名、开新剧本都不影响，详见 StoryOpinion.ResolveRole。
        /// </summary>
        public string opinionFrom = StoryOpinion.ROLE_MAIN;

        /// <summary>
        /// 好感的"接受方"用哪个身份。默认 "heroine"（女主）。
        /// </summary>
        public string opinionWith = StoryOpinion.ROLE_HEROINE;
    }

    /// <summary>
    /// 一对"受剧情控制"的角色 —— 他们之间不产生日常社交好感（2026-11-03 新增）。
    ///
    /// 【为什么要用"身份别名"而不是直接写小人】
    ///   剧本 JSON 是纯文本，不可能写死某个 Pawn 的引用；
    ///   而且玩家可能给角色改名、换种族、换剧本。
    ///   所以这里写的是**身份别名**（"main" = 主角、"heroine" = 女主），
    ///   运行时再由 StoryOpinion.ResolveRole 翻译成真实的 Pawn。
    ///   这样同一个剧本换个角色也能跑，代码里也绝不出现具体人名。
    /// </summary>
    public class StorySocialPair
    {
        /// <summary>发起方身份别名，默认 "main"</summary>
        public string a = StoryOpinion.ROLE_MAIN;

        /// <summary>接受方身份别名，默认 "heroine"</summary>
        public string b = StoryOpinion.ROLE_HEROINE;
    }

    /// <summary>
    /// 一个选项按钮
    /// </summary>
    public class StoryChoice
    {
        /// <summary>按钮上显示的文字</summary>
        public string text;

        /// <summary>选了之后跳到哪个节点</summary>
        public string next;
    }

    /// <summary>
    /// 里程碑 —— "根据游戏内达成的里程弹出信封" 就是由它驱动的。
    /// 每个里程碑只触发一次（已触发的记录在存档里，见 StoryProgress）。
    /// </summary>
    public class StoryMilestone
    {
        /// <summary>唯一 id，用于记住"这个已经触发过了"</summary>
        public string id;

        /// <summary>信封标题</summary>
        public string letterTitle;

        /// <summary>信封正文</summary>
        public string letterText;

        /// <summary>触发条件</summary>
        public MilestoneCondition condition;

        /// <summary>点「继续」后进入的剧情节点 id</summary>
        public string node;

        /// <summary>
        /// 点「继续」时要顺便执行的"动作"。留空 = 什么都不做，只放剧情。
        ///
        /// 为什么要这个字段？
        ///   "女主在剧情里出场" 这件事光靠 JSON 画不出来 —— 得真的生成一个小人。
        ///   与其把里程碑 id 硬编码进 C#（那样改剧情就得改代码），
        ///   不如让 JSON 自己声明"这一幕要干什么"。
        ///
        /// 目前支持的动作（不认识的动作会打日志跳过，不会崩）：
        ///   "spawnHeroine" → 生成女主（塞琳），换好外观和装备，加入殖民地
        ///   "" 或省略     → 什么都不做
        /// </summary>
        public string action;

        /// <summary>触发前必须先走过的剧情节点 id（章节前置约束，防止跳章）。空 = 不检查。</summary>
        public string requireNode;
    }

    /// <summary>
    /// 里程碑的触发条件。确定性条件 —— 不看随机数，保证剧情按顺序推进。
    /// </summary>
    public class MilestoneCondition
    {
        /// <summary>条件类型，见文件头注释的列表</summary>
        public string type;

        /// <summary>阈值（天数 / 人数 / 数量）</summary>
        public int value;

        /// <summary>针对哪个 Def（itemCount 用）</summary>
        public string defName;

        /// <summary>
        /// 判断条件是否已满足。
        /// 【给接手的人】加新条件类型就在这里加一个 case。
        /// </summary>
        public bool Evaluate()
        {
            if (string.IsNullOrEmpty(type)) return false;

            switch (type)
            {
                case "always":
                    // 无条件，开局立刻触发
                    return true;

                case "daysPassed":
                {
                    // TicksGame 是"本局游戏进行过的 tick 数"
                    int days = Find.TickManager.TicksGame / GenDate.TicksPerDay;
                    return days >= value;
                }

                case "colonists":
                {
                    // 所有玩家殖民地里的人口总和
                    int count = 0;
                    List<Map> maps = Find.Maps;
                    if (maps != null)
                    {
                        for (int i = 0; i < maps.Count; i++)
                        {
                            Map map = maps[i];
                            if (map == null || map.mapPawns == null) continue;
                            count += map.mapPawns.FreeColonistsCount;
                        }
                    }
                    return count >= value;
                }

                case "killCount":
                {
                    // 击杀统计：RimWorld 没有全局击杀计数，
                    // 但每个殖民者身上都有 records（个人战绩面板里的那个），
                    // 累加所有殖民者的 Kills 就得到"殖民地累计击杀"。
                    // 注意：这是"活着的人"的击杀数，死掉的人不会计入 —— 
                    //       对剧情里程碑来说这个语义是合理的（我们要的是当前殖民地的战绩）。
                    int killed = 0;
                    List<Map> maps = Find.Maps;
                    if (maps != null)
                    {
                        for (int i = 0; i < maps.Count; i++)
                        {
                            Map map = maps[i];
                            if (map == null || map.mapPawns == null) continue;

                            List<Pawn> colonists = map.mapPawns.FreeColonists;
                            if (colonists == null) continue;
                            for (int j = 0; j < colonists.Count; j++)
                            {
                                Pawn p = colonists[j];
                                if (p == null || p.records == null) continue;
                                killed += p.records.GetAsInt(RecordDefOf.Kills);
                            }
                        }
                    }
                    return killed >= value;
                }

                case "itemCount":
                {
                    if (string.IsNullOrEmpty(defName)) return false;
                    // Def 只需要查一次，提到循环外面（原来写在 for 里，每张地图都重查一遍）
                    ThingDef thingDef = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                    if (thingDef == null) return false;

                    int total = 0;
                    List<Map> maps = Find.Maps;
                    if (maps != null)
                    {
                        for (int i = 0; i < maps.Count; i++)
                        {
                            Map map = maps[i];
                            if (map == null) continue;
                            total += map.resourceCounter.GetCount(thingDef);
                        }
                    }
                    return total >= value;
                }

                case "hasMiliraPawn":
                {
                    // 任意一张地图上存在指定种族的活人
                    string race = defName; // 复用一个字段；hasMiliraPawn 时可写具体 race defName
                    if (string.IsNullOrEmpty(race)) race = "Milira_Race";

                    List<Map> maps = Find.Maps;
                    if (maps != null)
                    {
                        for (int i = 0; i < maps.Count; i++)
                        {
                            Map map = maps[i];
                            if (map == null || map.mapPawns == null) continue;

                            List<Pawn> pawns = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer);
                            if (pawns == null) continue;
                            for (int j = 0; j < pawns.Count; j++)
                            {
                                Pawn p = pawns[j];
                                if (p == null || p.Dead || p.def == null) continue;
                                if (p.def.defName == race) return true;
                            }
                        }
                    }
                    return false;
                }

                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// 一整部剧本
    /// </summary>
    public class StoryData
    {
        /// <summary>剧本唯一 id，存档里用它区分不同剧本</summary>
        public string id;

        /// <summary>剧本名（调试用）</summary>
        public string title;

        /// <summary>目标种族 defName。用来判断这局该不该演这出戏</summary>
        public string raceDefName;

        /// <summary>
        /// 是否要求"殖民地里有目标种族"才触发剧情。
        /// true  = 只有殖民地里有米莉拉时剧情才推进（正式发布时应该用这个）
        /// false = 任何开局都触发（**骨架/测试阶段的默认值**）
        /// 在 JSON 顶层写 "requireRace": true 即可打开。
        /// </summary>
        public bool requireRace = false;

        /// <summary>起始节点 id</summary>
        public string startNode;

        /// <summary>
        /// 「前传」的起始节点 id —— 也就是游戏刚开局、玩家还没做任何事时，
        /// **自动**弹出来的那一大段 galgame 式开场。
        ///
        /// 【和 startNode 的区别，别搞混】
        ///   startNode      = 信封里点「继续」之后演的那一幕（相遇剧情）
        ///   prologueStart  = 开局直接弹、不经过任何信封的那一幕（就是这一段）
        /// 两者是两段独立的剧情，各有各的节点，互不干扰。
        ///
        /// 【留空会怎样】留空 = 这一局不播前传，行为和以前完全一样。
        ///   所以老存档、别的剧本、想跳过前传的测试都能安全共用这套代码。
        ///
        /// 【为什么放在 JSON 里而不是写死在 C#】因为这段台词会反复改，
        ///   写死在代码里改一句就得重新编译 dll；放 JSON 里改完重启游戏就行。
        /// </summary>
        public string prologueStart;

        /// <summary>
        /// 「折跃入场之前的那个弹窗」里要显示的文字。
        ///
        /// 【它在整条开局流程里的位置】
        ///   开幕前传（galgame）→ **这个弹窗** → 女主折跃入场（实时演出）→ 信封
        /// 前传演的是十年前在小镇的那段往事，折跃演出演的是"她重新出现"，
        /// 中间缺一个"十年过去了，故事从这里开始"的过渡，就是这个弹窗。
        ///
        /// 【表现形式】用的是原版那种黑底白字的对话框（Dialog_MessageBox），
        ///   不是 galgame 界面 —— 故意做个体裁上的切换，
        ///   让玩家感觉到"前情回顾结束了，正片开始"。
        ///
        /// 【留空会怎样】留空 = 这一步跳过，前传演完直接进入折跃演出。
        ///   所以不想用弹窗的剧本、或者老存档，都完全安全。
        ///
        /// 【能不能写占位符】可以，{主角}/{女主} 会在显示前替换成真名。
        /// </summary>
        public string preCutsceneDialog;

        /// <summary>
        /// 上面那个弹窗的标题（对话框最上面那行小字）。
        /// 留空则不显示标题，只有一个正文块。
        /// </summary>
        public string preCutsceneDialogTitle;

        // ── 好感度规则（2026-11-03 新增）──────────────────────────────
        //
        // 【整套设计的目的】
        //   原版 RimWorld 里，两个小人待在一起闲聊就会慢慢涨好感，
        //   好感够高就会自己表白、然后变成恋人 —— 这会打乱剧本节奏。
        //   这里给剧本作者三个开关，全部**写在剧本 JSON 里**，
        //   代码里不出现任何具体角色名，所以将来写新剧本不会互相影响。
        //
        // 【不写这些字段会怎样】
        //   全部保持原版行为（闲聊照涨好感、照自动告白），
        //   旧剧本、不想用这套机制的剧本一句代码都不用改。

        /// <summary>
        /// 是否允许原版"自动告白"。
        ///
        /// 【false 表示】两个人好感再高也不会自己跑去表白。
        ///   【重要】它只关掉"告白"这一个互动，
        ///   结婚、离婚、亲热、社交打架等等**完全不受影响** ——
        ///   因为那些走的是别的互动类，我们没碰。
        ///
        /// 【默认 true】即"我不管，按原版来"。
        /// 所以想用 galgame 式好感，请在 JSON 顶层写 "autoRomance": false。
        /// </summary>
        public bool autoRomance = true;

        /// <summary>
        /// 哪些"角色对"之间**不产生任何日常社交好感**。
        ///
        /// 【为什么需要这个】
        ///   只关掉告白还不够 —— 玩家若天天把她和主角放一起干活，
        ///   闲聊还是能把好感刷到 100，关系面板上一片红心，
        ///   剧情里她这时候明明还很冷淡，观感就崩了。
        ///   这里列出来的两个人之间，闲聊/深谈/挖苦等等社交记忆
        ///   一律不生成，好感只能由剧本事件（节点的 opinion 字段）推进。
        ///
        /// 【写法】每个元素是两个身份别名，见 StoryOpinion.ROLE_MAIN 等：
        ///   "socialPairs": [ { "a": "main", "b": "heroine" } ]
        ///   阵营里其余所有人（村民、其他殖民者）之间的社交完全正常。
        ///
        /// 【留空】= 不限制，原版行为。
        /// </summary>
        public List<StorySocialPair> socialPairs = new List<StorySocialPair>();

        /// <summary>
        /// 彻底接管受控对的好感数值（2026-11-04 新增）。
        ///
        /// 【它解决什么问题】
        ///   只拦"社交记忆生成"是不够的 —— 原版还会因为
        ///   特质互斥（工作狂 vs 懒惰）、亲属关系、恋人关系等
        ///   给好感加固定的 offset，这些都不经过记忆系统。
        ///   打开这个开关后，受控对的好感总数改由我们自己算：
        ///   只统计剧情事件给的那些，其余一律不计。
        ///
        /// 【默认 true】
        ///   socialPairs 的语义本来就是"这一对的好感只由剧情管"，
        ///   不接管就等于没做到。想回到"只拦新记忆、总数仍按原版"，
        ///   在 JSON 顶层写 "strictOpinion": false。
        ///
        /// 【注意副作用（已与作者确认）】
        ///   因为是"从零自己算"，原版关系类型自带的加成（恋人/配偶/亲属）
        ///   也一起归零 —— 将来她和主角成为恋人，好感不会因此变多，
        ///   只能靠剧情给。这正是"除指定事件外没有任何变量"的代价。
        /// </summary>
        public bool strictOpinion = true;

        /// <summary>
        /// 剧本专用好感记忆的 defName。
        /// 默认就是本 mod 自带的 RimWalkers_StoryOpinion；
        /// 只有当你想让不同剧本用不同图标/文案时才需要改。
        /// </summary>
        public string opinionThoughtDef = "RimWalkers_StoryOpinion";

        /// <summary>
        /// 剧情好感事件的显示名 —— 会出现在小人的「社交」记忆条目上。
        /// 留空则用 thoughtDef 自己的 label。
        /// </summary>
        public string opinionThoughtLabel = "";

        /// <summary>所有节点，key = 节点 id</summary>
        public Dictionary<string, StoryNode> nodes = new Dictionary<string, StoryNode>();

        /// <summary>所有里程碑</summary>
        public List<StoryMilestone> milestones = new List<StoryMilestone>();

        // ── 从 JSON 加载 ───────────────────────────────────────────────

        /// <summary>
        /// 把 MiniJson 解析出来的字典转成 StoryData。
        /// 任何字段缺失都用安全默认值，不会抛异常。
        /// </summary>
        public static StoryData FromJson(Dictionary<string, object> root)
        {
            if (root == null) return null;

            var data = new StoryData();
            data.id = JsonHelper.GetString(root, "id", "unnamed_story");
            data.title = JsonHelper.GetString(root, "title", "");
            data.raceDefName = JsonHelper.GetString(root, "raceDefName", "Milira_Race");
            data.startNode = JsonHelper.GetString(root, "startNode", "");

            // ★ 前传起始节点：JSON 顶层写 "prologueStart": "pro_01" 即可启用开局自动播放。
            //   没写 = 空串 = 不播前传（老存档/别的剧本都安全）。
            data.prologueStart = JsonHelper.GetString(root, "prologueStart", "");

            // ★ 折跃演出之前的过渡弹窗（2026-11-04）。
            //   写了 preCutsceneDialog 才弹；不写 = 这一步跳过。
            data.preCutsceneDialog = JsonHelper.GetString(root, "preCutsceneDialog", "");
            data.preCutsceneDialogTitle = JsonHelper.GetString(root, "preCutsceneDialogTitle", "");

            // ★ 好感度规则（2026-11-03）——三个字段都不写 = 完全原版行为。
            //   autoRomance 默认 true（照常自动告白），剧本要 galgame 式就写 false。
            data.autoRomance = JsonHelper.GetBool(root, "autoRomance", true);
            data.opinionThoughtDef = JsonHelper.GetString(root, "opinionThoughtDef",
                "RimWalkers_StoryOpinion");
            data.opinionThoughtLabel = JsonHelper.GetString(root, "opinionThoughtLabel", "");

            // ★ strictOpinion（2026-11-04）：是否彻底接管受控对的好感数值。
            //   默认 true —— 只要 socialPairs 里列了这一对，就按剧情算好感。
            //   写 false 则回到旧行为（只拦新记忆，总数仍按原版）。
            data.strictOpinion = JsonHelper.GetBool(root, "strictOpinion", true);

            // socialPairs：[ { "a": "main", "b": "heroine" } ]
            // 写法很宽松：只写 "main"/"heroine" 两个字符串也行，
            // 少写一个就补默认值，格式写错就跳过那一条（不炸）。
            List<object> pairArr = JsonHelper.GetList(root, "socialPairs");
            for (int i = 0; i < pairArr.Count; i++)
            {
                Dictionary<string, object> pd = JsonHelper.AsDict(pairArr[i]);
                if (pd == null) continue;
                var pair = new StorySocialPair();
                pair.a = JsonHelper.GetString(pd, "a", StoryOpinion.ROLE_MAIN);
                pair.b = JsonHelper.GetString(pd, "b", StoryOpinion.ROLE_HEROINE);
                data.socialPairs.Add(pair);
            }
            // 测试阶段默认不强制要求种族，正式剧本里写 "requireRace": true 打开
            data.requireRace = JsonHelper.GetBool(root, "requireRace", false);

            // ── 解析 nodes ──
            Dictionary<string, object> nodesDict = JsonHelper.GetDict(root, "nodes");
            if (nodesDict != null)
            {
                foreach (KeyValuePair<string, object> kv in nodesDict)
                {
                    Dictionary<string, object> nd = JsonHelper.AsDict(kv.Value);
                    if (nd == null) continue;

                    var node = new StoryNode();
                    node.id = kv.Key; // 字典的键就是节点 id
                    node.speaker = JsonHelper.GetString(nd, "speaker", "");
                    node.text = JsonHelper.GetString(nd, "text", "");
                    node.background = JsonHelper.GetString(nd, "background", null);
                    node.portrait = JsonHelper.GetString(nd, "portrait", null);
                    // ★ 表情差分（2026-12-10）：只写一个词，实际读 <portrait>_<expression>。
                    //   找图与回退逻辑全在 StoryPortrait.Load，这里只做搬运。
                    node.expression = JsonHelper.GetString(nd, "expression", null);
                    node.next = JsonHelper.GetString(nd, "next", null);
                    node.typewriter = JsonHelper.GetBool(nd, "typewriter", true);
                    node.pauseGame = JsonHelper.GetBool(nd, "pauseGame", true);

                    // ★ 好感度（2026-11-03）：这一句播出来时给两人各加多少好感。
                    //   不写 = 0 = 不加（绝大多数节点都应该是 0）。
                    node.opinion = JsonHelper.GetInt(nd, "opinion", 0);
                    node.opinionFrom = JsonHelper.GetString(nd, "opinionFrom",
                        StoryOpinion.ROLE_MAIN);
                    node.opinionWith = JsonHelper.GetString(nd, "opinionWith",
                        StoryOpinion.ROLE_HEROINE);

                    List<object> choiceArr = JsonHelper.GetList(nd, "choices");
                    for (int i = 0; i < choiceArr.Count; i++)
                    {
                        Dictionary<string, object> cd = JsonHelper.AsDict(choiceArr[i]);
                        if (cd == null) continue;
                        var choice = new StoryChoice();
                        choice.text = JsonHelper.GetString(cd, "text", "（未命名选项）");
                        choice.next = JsonHelper.GetString(cd, "next", null);
                        node.choices.Add(choice);
                    }

                    data.nodes[node.id] = node;
                }
            }

            // ── 解析 milestones ──
            List<object> mileArr = JsonHelper.GetList(root, "milestones");
            for (int i = 0; i < mileArr.Count; i++)
            {
                Dictionary<string, object> md = JsonHelper.AsDict(mileArr[i]);
                if (md == null) continue;

                var mile = new StoryMilestone();
                mile.id = JsonHelper.GetString(md, "id", "mile_" + i);
                mile.letterTitle = JsonHelper.GetString(md, "letterTitle", "信件");
                mile.letterText = JsonHelper.GetString(md, "letterText", "");
                mile.node = JsonHelper.GetString(md, "node", null);
                // 可选：点「继续」时要顺便执行的动作，见 StoryMilestone.action 的注释
                mile.action = JsonHelper.GetString(md, "action", null);
                // 可选：触发前必须先走过的剧情节点，防止跳章（见 StoryMilestone.requireNode）
                mile.requireNode = JsonHelper.GetString(md, "requireNode", null);

                Dictionary<string, object> cd = JsonHelper.GetDict(md, "condition");
                if (cd != null)
                {
                    var cond = new MilestoneCondition();
                    cond.type = JsonHelper.GetString(cd, "type", "always");
                    cond.value = JsonHelper.GetInt(cd, "value", 0);
                    cond.defName = JsonHelper.GetString(cd, "defName", null);
                    mile.condition = cond;
                }

                data.milestones.Add(mile);
            }

            return data;
        }
    }
}
