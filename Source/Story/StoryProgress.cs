// ═══════════════════════════════════════════════════════════════════════
//  StoryProgress.cs — 剧情进度（存档级）
// ───────────────────────────────────────────────────────────────────────
//  【这个类是干什么的】
//  · 记住剧情走到哪一步了（当前节点 id）
//  · 记住哪些里程碑已经触发过（避免同一封信弹两次）
//  · 每一 tick 检查里程碑条件，够了就弹信封
//  · 把进度写进存档（ExposeData），读档后接着走
//
//  【为什么用 GameComponent 而不是自写存档系统？】
//  RimWorld 会自动把 GameComponent 写进存档，且 **它每 tick 都会跑，
//  哪怕游戏暂停（CurTimeSpeed == Paused）也会跑** —— 这点对本 mod 至关重要：
//  玩家点开 galgame 界面时游戏是暂停的，但我们仍需要计时/推进剧情。
//  （注：暂停时 GameComponentUpdate 依然被调用，只是游戏世界不推进）
//
//  【GameComponent 怎么被注册？】
//  不需要任何注册代码。RimWorld 在创建游戏时会用反射扫遍所有继承
//  GameComponent 的非抽象类，凡是有一个 (Game) 构造函数的，就自动实例化。
//  所以只要本类存在、且构造函数签名是 StoryProgress(Game game)，就会生效。
//
//  【给接手的人】
//  · 想改"多久检查一次" → 见 CHECK_INTERVAL_SECONDS 常量（单位是秒）
//  · 想加新的条件类型 → 去 MilestoneCondition.Evaluate()
//  · 想加新的存档字段 → 在 ExposeData() 里加一行 Scribe_Value.Look(...)，
//    注意第三个参数是"旧存档里没有这个字段时用的默认值"
// ═══════════════════════════════════════════════════════════════════════

using System.Collections.Generic;
using Verse;
using RimWorld;
using RimWalkers.UI;

namespace RimWalkers.Story
{
    /// <summary>
    /// 剧情进度。挂在 Game 上，随存档一起保存。
    /// </summary>
    public class StoryProgress : GameComponent
    {
        // ── 存档数据（v2 分桶结构，2026-12）────────────────────────────
        //
        // 【为什么进度要按剧本分桶，而不是直接摊在类上】
        //   游戏内一个存档只能演一部剧本（新建殖民地时选定，中途不能换），
        //   所以正常情况下永远只有一个桶。分桶不是为了"随时换剧本"，而是为了：
        //     · 剧本包改名 / 临时移除时，旧进度原样留在桶里，不会被新剧本覆盖；
        //     · 以后要做「二周目」「同一 mod 内双剧本」时，不用再动一次存档结构。
        //
        // 【v1 → v2 迁移】
        //   旧存档把 storyId / currentNode / triggeredMilestones … 直接摊在本类
        //   根节点上。读档时这些字段先读进 legacy* 临时字段，再由 MigrateFromV1()
        //   整体塞进 packs["tianjiang"]，玩家完全无感。
        //
        // 【⚠ 不可逆】
        //   一旦有玩家用这个版本存过档，结构就不能再改。以后要加字段只能加在
        //   PackProgress 里并给默认值，不能动已有字段的名字。

        /// <summary>存档结构版本。0/1 = 旧单剧本存档，2 = 分桶存档</summary>
        private int saveVersion = 0;

        /// <summary>这一局固定使用哪个剧本包 id。写入后不再变（游戏内不能换剧本）</summary>
        private string currentPackId = "";

        // 仅真正从旧单文件进入的存档可继续使用旧稿。一旦成功加载包就清除。
        private bool legacySingleFile;

        /// <summary>各剧本的进度。正常只有一个元素，见上面的分桶说明</summary>
        private List<PackProgress> packs = new List<PackProgress>();

        /// <summary>当前存档结构版本号（写档时用）</summary>
        private const int SAVE_VERSION_CURRENT = 2;

        /// <summary>
        /// 剧本 id 兜底值。旧存档里没有 storyId（组件挂上去后玩家没进过剧情）
        /// 时，按首发剧本处理。
        /// </summary>
        private const string DEFAULT_PACK_ID = "tianjiang";

        // ── v1 旧字段的临时落脚点（只在读旧档时用，绝不写回）────────────

        private string legacyStoryId = "";
        private string legacyCurrentNode = "";
        private List<string> legacyTriggeredMilestones;
        private List<string> legacyVisitedNodes;
        private List<string> legacyPendingLetterMilestones;
        private List<string> legacyOpinionAppliedNodes;
        private int legacyLastCheckTick = -99999;

        /// <summary>
        /// 一部剧本的进度。所有「这段剧情演到哪了」的数据都在这里。
        ///
        /// 【什么该放这里】当前节点、已触发里程碑、已访问节点、待处理信件、
        /// 已结算好感节点 —— 它们都是"相对某一段剧本"的状态。
        ///
        /// 【什么不该放这里】主角/女主引用、前传是否播过 —— 它们描述的是
        /// "这个存档"，跟演哪部剧本无关，所以留在 StoryProgress 根上。
        ///
        /// 【为什么是 public 而不是 private】Scribe 的 LookMode.Deep 会通过
        /// 反射 `Activator.CreateInstance` 造空对象；类型若是 internal/private，
        /// 从游戏主程序集（Assembly-CSharp）反射进来会抛 MethodAccessException。
        /// </summary>
        public sealed class PackProgress : IExposable
        {
            public string packId = "";
            public string currentNode = "";
            public List<string> triggeredMilestones = new List<string>();
            public List<string> pendingLetterMilestones = new List<string>();
            public List<string> visitedNodes = new List<string>();
            public int lastCheckTick = -99999;
            public List<string> opinionAppliedNodes = new List<string>();

            public void ExposeData()
            {
                Scribe_Values.Look(ref packId, "packId", "");
                Scribe_Values.Look(ref currentNode, "currentNode", "");
                Scribe_Collections.Look(ref triggeredMilestones, "triggeredMilestones", LookMode.Value);
                Scribe_Collections.Look(ref pendingLetterMilestones, "pendingLetterMilestones", LookMode.Value);
                Scribe_Collections.Look(ref visitedNodes, "visitedNodes", LookMode.Value);
                Scribe_Values.Look(ref lastCheckTick, "lastCheckTick", -99999);
                Scribe_Collections.Look(ref opinionAppliedNodes, "opinionAppliedNodes", LookMode.Value);

                if (triggeredMilestones == null) triggeredMilestones = new List<string>();
                if (pendingLetterMilestones == null) pendingLetterMilestones = new List<string>();
                if (visitedNodes == null) visitedNodes = new List<string>();
                if (opinionAppliedNodes == null) opinionAppliedNodes = new List<string>();
            }
        }

        /// <summary>
        /// 当前剧本的进度桶。**永远不为 null** —— 缺了就当场建一个，
        /// 这样所有读写旧字段的地方都不用判空。
        ///
        /// 【为什么不叫 Current】`Current` 是 RimWorld 自己的静态类
        /// （`Current.Game` / `Current.ProgramState`），同名会把本类里所有
        /// `Current.xxx` 解析到实例属性上，编译直接炸。
        /// </summary>
        private PackProgress ActivePack
        {
            get
            {
                if (packs == null) packs = new List<PackProgress>();

                for (int i = 0; i < packs.Count; i++)
                {
                    PackProgress p = packs[i];
                    if (p == null) continue;
                    if (string.Equals(p.packId ?? "", currentPackId ?? "",
                            System.StringComparison.OrdinalIgnoreCase))
                    {
                        return p;
                    }
                }

                PackProgress created = new PackProgress();
                created.packId = currentPackId ?? "";
                packs.Add(created);
                return created;
            }
        }

        /// <summary>剧情当前停留在哪个节点。空 = 还没开始</summary>
        private string currentNode
        {
            get { return ActivePack.currentNode; }
            set { ActivePack.currentNode = value ?? ""; }
        }

        /// <summary>已经触发过的里程碑 id 列表。防止同一封信弹两次</summary>
        private List<string> triggeredMilestones
        {
            get { return ActivePack.triggeredMilestones; }
            set { ActivePack.triggeredMilestones = value ?? new List<string>(); }
        }

        /// <summary>
        /// 已经弹过信封、但玩家还没点「继续」的里程碑 id。
        /// 用来避免"信还挂在屏幕右边，却又弹了一封一模一样的"。
        /// </summary>
        private List<string> pendingLetterMilestones
        {
            get { return ActivePack.pendingLetterMilestones; }
            set { ActivePack.pendingLetterMilestones = value ?? new List<string>(); }
        }

        /// <summary>
        /// 已经走过的剧情节点 id 列表。里程碑的 requireNode 用它判断
        /// 「上一章是否已经读完」，防止拖到后面某天连跳好几章。
        /// </summary>
        private List<string> visitedNodes
        {
            get { return ActivePack.visitedNodes; }
            set { ActivePack.visitedNodes = value ?? new List<string>(); }
        }

        /// <summary>上次检查里程碑时的 tick（历史字段，已不参与判断，仅兼容旧档）</summary>
        private int lastCheckTick
        {
            get { return ActivePack.lastCheckTick; }
            set { ActivePack.lastCheckTick = value; }
        }

        /// <summary>已经结算过好感事件的节点 id 列表（进存档，按剧本分桶）</summary>
        private List<string> opinionAppliedNodes
        {
            get { return ActivePack.opinionAppliedNodes; }
            set { ActivePack.opinionAppliedNodes = value ?? new List<string>(); }
        }

        /// <summary>
        /// 上次检查里程碑的时刻，单位是**秒**。真正在用的频率控制就是这个。
        ///
        /// 【为什么不用上面的 lastCheckTick】踩过坑：tick 只在游戏运行时增长，
        /// 而开局那一刻游戏是**暂停**的。用 tick 比较的话
        /// "现在 - 上次 &lt; 250" 永远成立，于是一路 return，
        /// 「天降之物」那封信在玩家点继续之前永远弹不出来。
        /// 秒用的是 Unity 实时时钟，暂停时照样走，所以换成了它。
        ///
        /// 【lastCheckTick 为什么还留着】它是旧版本存档里的字段，
        /// 为了不破坏读档兼容性而保留读入（ExposeData 里还在 Scribe），
        /// 但已经不再参与任何判断。将来彻底不要这份兼容时可以删掉。
        ///
        /// 只在内存里，不进存档 —— 读档后重新计时无所谓。
        /// </summary>
        private float lastCheckSeconds = -999f;

        /// <summary>
        /// 男主（也就是玩家操控的主角）的引用。
        ///
        /// 【为什么必须存引用而不是存名字】
        ///   男性主角的名字是随机生成的，玩家还能随时改名。
        ///   如果存字符串，玩家改名后剧情还在念旧名字。
        ///   存 Pawn 引用，每次要用的时候现取 Name，永远是最新的。
        ///
        /// 【为什么不能跨存档】
        ///   这是 GameComponent 的字段，属于**这一局游戏**。
        ///   开新一局是全新的 StoryProgress 实例，读到的是新主角；
        ///   读回旧存档又变回旧主角。绝不会串档。
        ///
        /// 【为什么不用 static 字段】
        ///   static 在整个游戏进程里共享，开第二局会拿到第一局的角色 ——
        ///   这是致命 bug。所有涉及"人"的数据一律放实例字段。
        /// </summary>
        private Pawn mainCharacter;

        /// <summary>
        /// 女主（塞琳）的引用。她不是开局就有的，是剧情推进到某一步才生成，
        /// 生成后把引用存在这里，这样：
        ///   · 文本里的 {女主} 能念出她的名字
        ///   · 不会因为重复触发里程碑而生成两个她
        /// </summary>
        private Pawn heroine;

        // ── 开局前传的状态 ─────────────────────────────────────────────

        /// <summary>
        /// 开局前传（那一大段 galgame 式开场白）是否已经播过。
        ///
        /// 【为什么要存进存档】如果不存，玩家每次读档都会把开场白重播一遍，
        /// 玩到中后期读个档还要被强制看十分钟前情提要 —— 会被骂的。
        /// 存进存档就是"这一局已经看过一次了，不再打扰"。
        ///
        /// 【为什么默认 true】见下面的 prologueInited。
        /// </summary>
        private bool prologuePlayed = true;

        /// <summary>
        /// 本存档里"前传状态"是否已经按剧本初始化过。
        ///
        /// 【为什么需要这个标记】存档字段 prologuePlayed 默认值怎么取都有问题：
        ///   · 默认 false → 老存档（这个字段还不存在）读进来就是"没播过"，
        ///                  玩家一读老档就被塞一段开场白，很突兀。
        ///   · 默认 true  → 新开一局也是 true，前传永远不播。
        /// 所以真正决定"要不要播"的不是 prologuePlayed 本身，而是这个
        /// prologueInited：**只有全新的一局（这个字段第一次被写进存档）才播**。
        /// 老存档读进来时本字段是默认 false，我们在 InitPrologueState() 里
        /// 直接把它判成"不播"，然后标记 inited = true 写回存档。
        ///
        /// 【怎么判断"全新的一局"】用 triggeredMilestones 是否为空 ——
        /// 全新开局那一刻还没触发过任何里程碑。这个判断在 InitPrologueState 里。
        /// </summary>
        private bool prologueInited = false;

        /// <summary>
        /// 开始等待前传的那个时刻，单位是**秒**（Unity 的实时时钟）。
        ///
        /// 【为什么是"秒"而不是"tick"】这是一个踩过的坑，很值得记住：
        /// 一开始我用 Find.TickManager.TicksGame 计时，结果前传永远弹不出来。
        /// 因为游戏刚开局的那一刻通常是**暂停**的（剧本弹窗、信件都会强制暂停），
        /// 而 tick 只有在游戏运行时才增长 —— 暂停时它一直是同一个数字，
        /// "等够 120 tick"就永远等不到。
        /// 秒用的是 UnityEngine.Time.realtimeSinceStartup，跟游戏暂停无关，
        /// 一秒钟就是一秒钟，稳。
        ///
        /// -1 表示"还没开始等"。
        /// 只在内存里，不进存档 —— 读档后重新等一次无所谓。
        /// </summary>
        private float prologueWaitStart = -1f;

        /// <summary>前传的窗口是否已经弹过（运行时，不进存档）</summary>
        private bool prologueStarted = false;

        /// <summary>
        /// 前传播完的那一刻（秒，Unity 实时时钟）。
        ///
        /// 【用途】前传刚演完时用来挡住「天降之物」那封信，让玩家喘口气
        /// （见 PROLOGUE_AFTER_SECONDS）。-1 表示"这一局还没演过前传"。
        ///
        /// 【为什么不进存档】这是个纯粹的"刚刚发生"标记，读档后距离上一次
        /// 播放早就过去很久了，不需要延续；而且读档时把 -1 当成"没演过"
        /// 正好不会误挡。
        /// </summary>
        private float prologueFinishedAt = -1f;

        // ── 折跃演出之前的过渡弹窗状态 ─────────────────────────────────

        /// <summary>
        /// 那个过渡弹窗（"距离你离开小镇已经十年了……"）这一局是否已经弹过。
        ///
        /// 【为什么默认 true】和 prologuePlayed 是同一个道理：老存档里根本
        /// 没有这个字段，读进来就是默认值。默认 false 的话玩家读个老档
        /// 会被莫名其妙塞一个"十年后出发"的弹窗。默认 true = 老存档不弹。
        /// 真正决定弹不弹的是下面的 preCutsceneInited。
        /// </summary>
        private bool preCutsceneDialogShown = true;

        /// <summary>
        /// 本存档里"弹窗状态"是否已经初始化过（决定新局 vs 老存档）。
        /// 判断依据和 InitPrologueState 完全一样：triggeredMilestones 是否为空。
        /// 必须存进存档，否则"刚看完弹窗还没触发里程碑时存档"读档会重弹。
        /// </summary>
        private bool preCutsceneInited = false;

        /// <summary>弹窗此刻是否已经弹出来、还没被关掉（运行时，不进存档）</summary>
        private bool preCutsceneDialogStarted = false;

        /// <summary>
        /// 弹窗被关掉的那一刻（秒，Unity 实时时钟）。
        /// 用途：关掉后留一小段缓冲再开始折跃运镜，别让镜头在玩家还没
        /// 反应过来的时候就飞走。运行时，不进存档（读档时 -1 = 没有缓冲期）。
        /// </summary>
        private float preCutsceneDialogFinishedAt = -1f;

        /// <summary>
        /// 弹窗关掉后等多少**秒**再开始折跃演出。
        /// 0.5 秒 ≈ 玩家眼睛刚好从对话框移到屏幕上，运镜开始不会显得突兀。
        /// </summary>
        private const float PRE_CUTSCENE_AFTER_SECONDS = 0.5f;

        /// <summary>
        /// 当前弹出的那个 Dialog_MessageBox 实例（运行时，不进存档）。
        ///
        /// 【为什么要存这个引用】原版对话框被关掉的方式不止一种：
        /// 点按钮、点右上角 X、按 ESC。靠回调只覆盖到"点按钮"那一种。
        /// 所以这里存下引用，每帧去窗口栈里查它还在不在 —— 不管用什么方式
        /// 关掉的都能被捕捉到，剧情绝不会卡死在"等一个再也不出现的弹窗"。
        /// </summary>
        private Dialog_MessageBox preCutsceneDialogWindow;

        /// <summary>
        /// 开局等多少**秒**再弹前传窗口。
        /// 用户的要求是"开局一秒后弹"，所以这里就是 1 秒。
        /// 等这一秒的意义：让地图、窗口系统、剧本自带的开场白对话框
        /// 先完成第一帧初始化，别在还没准备好的时候硬塞一个全屏窗口上去。
        /// </summary>
        private const float PROLOGUE_WAIT_SECONDS = 1f;

        /// <summary>
        /// 前传播完之后，再隔多少**秒**才允许弹「天降之物」那封信。
        ///
        /// 【为什么要有这个】前传是很长的一段开场白，玩家刚看完、情绪还没落下来，
        /// 右上角立刻"叮"一声塞一封信过来会很突兀。留 2 秒的呼吸时间，
        /// 也让玩家有机会先看一眼自己的小人长什么样。
        ///
        /// 同样用真实秒而不是 tick：玩家很可能看完前传后游戏还是暂停的，
        /// 用 tick 计时的话这个冷却永远走不完，信封也就永远不弹了。
        /// </summary>
        private const float PROLOGUE_AFTER_SECONDS = 2f;

        /// <summary>
        /// 里程碑检查间隔，单位是**秒**。0.5 秒 ≈ 30 tick。
        ///
        /// 【为什么用秒】原因同 lastCheckSeconds 的注释：游戏暂停时 tick 不增长，
        /// 用 tick 计时会让"开局那封信"在玩家点继续之前一直弹不出来。
        /// 0.5 秒足够快（玩家感觉不到延迟），又不会每帧都遍历里程碑。
        /// </summary>
        private const float CHECK_INTERVAL_SECONDS = 0.5f;

        // ── 运行时缓存（不进存档）──────────────────────────────────────

        /// <summary>解析好的剧本。只在内存里，读档后重新加载</summary>
        private StoryData story;

        /// <summary>
        /// 开发者只读预览是否正在进行（纯内存，不进存档，2026-11-11 小补丁）。
        /// 为 true 时主循环跳过一切自动剧情（前传/过渡弹窗/折跃演出/里程碑），
        /// 防止预览窗口打开期间实时时钟触发抢播。预览窗口关闭时恢复 false，
        /// 不永久改任何存档旗标。
        /// </summary>
        private bool previewActive = false;

        // ── 构造函数（RimWorld 要求这个签名，才会自动注册）──────────────

        public StoryProgress(Game game)
        {
        }

        // ── 对外接口 ───────────────────────────────────────────────────

        // 每个 GameComponent 只尝试一次。读另一份存档会得到独立缓存。
        private bool storyResolved;
        private string loadError;

        public StoryData Story
        {
            get
            {
                if (previewActive) return StoryReadOnly;
                if (storyResolved) return story;
                // 社交补丁在创角、读档中也会查询 Story，不能提前锁定空结果。
                if (Current.ProgramState != ProgramState.Playing || Scribe.mode != LoadSaveMode.Inactive)
                    return null;
                if (string.IsNullOrEmpty(currentPackId) && Find.Scenario == null) return null;

                storyResolved = true;
                if (IsUnusedLegacyBinding()) return null;

                story = StoryLoader.Resolve(currentPackId, legacySingleFile, out loadError);
                if (story != null)
                {
                    if (string.IsNullOrEmpty(currentPackId)) currentPackId = story.id;
                    legacySingleFile = StoryPackRegistry.GetById(currentPackId) == null;
                }
                if (loadError != null) Log.Warning("[RimWalkers] " + loadError);
                return story;
            }
        }

        // 旧版社交查询可能在普通开局留下只有 id 的空桶。保留数据，避免补播前传。
        private bool IsUnusedLegacyBinding()
        {
            if (currentPackId != DEFAULT_PACK_ID || prologueInited || preCutsceneInited
                || packs.Count != 1) return false;
            PackProgress saved = packs[0];
            if (saved == null || saved.packId != DEFAULT_PACK_ID) return false;
            bool hasProgress = !string.IsNullOrEmpty(saved.currentNode) || saved.visitedNodes.Count > 0
                || saved.triggeredMilestones.Count > 0 || saved.pendingLetterMilestones.Count > 0
                || saved.opinionAppliedNodes.Count > 0;
            return !hasProgress && StoryLoader.GetCurrentScenarioDefName() != "TianJiang";
        }

        // 开发者在普通开局也可预览《天降之物》。预览不绑定存档或改变正式加载结果。
        private StoryData previewStory;

        public StoryData StoryReadOnly
        {
            get
            {
                if (story != null) return story;
                if (previewStory != null) return previewStory;
                string error;
                previewStory = StoryLoader.Resolve(currentPackId, legacySingleFile, out error);
                if (previewStory == null && error == null)
                {
                    previewStory = StoryLoader.LoadPack(StoryPackRegistry.GetById(DEFAULT_PACK_ID));
                }
                return previewStory;
            }
        }

        /// <summary>当前节点 id</summary>
        public string CurrentNode
        {
            get { return currentNode; }
        }

        // ── 好感度：已结算过的剧情节点（2026-11-03 新增）─────────────────
        //
        // 【为什么需要它】
        //   Window_Galgame 每换一个节点就会调一次 ApplyNodeOpinion。
        //   如果同一个节点被结算两次（比如玩家读档、或者窗口重开），
        //   好感就会翻倍涨，剧情数值就乱了。
        //   所以这里记下"哪些节点已经给过好感了"，一个节点只给一次。
        //
        // 【为什么进存档】
        //   玩家完全可能在一个好感节点之后存档、读档、再看一遍那段剧情。
        //   如果只存在内存里，读档后 list 是空的，又会再加一遍。
        //   所以它必须跟 triggeredMilestones 一样存进存档。

        // 注：opinionAppliedNodes 的声明已经上移到存档数据区，
        //     它现在是「当前剧本进度桶」上的属性，不再是本类的独立字段。

        /// <summary>这个节点是不是已经给过好感了？</summary>
        public bool HasOpinionApplied(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId)) return false;
            if (opinionAppliedNodes == null) return false;
            return opinionAppliedNodes.Contains(nodeId);
        }

        /// <summary>记下"这个节点的好感已经结算过了"。已记过则什么都不做。</summary>
        public void MarkOpinionApplied(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId)) return;
            if (opinionAppliedNodes == null) opinionAppliedNodes = new List<string>();
            if (opinionAppliedNodes.Contains(nodeId)) return;
            opinionAppliedNodes.Add(nodeId);
        }

        /// <summary>开始/继续剧情：把当前节点设为指定 id 并存档</summary>
        public void SetNode(string nodeId)
        {
            currentNode = nodeId ?? "";
            if (string.IsNullOrEmpty(currentNode)) return;
            if (visitedNodes == null) visitedNodes = new List<string>();
            if (!visitedNodes.Contains(currentNode)) visitedNodes.Add(currentNode);
        }

        /// <summary>是否已经走过某节点（里程碑 requireNode 的前置判断）。没写 requireNode 视为不约束。</summary>
        public bool HasVisited(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId)) return true;
            return visitedNodes != null && visitedNodes.Contains(nodeId);
        }

        /// <summary>开发者只读预览是否正在进行（供预览入口查询，避免叠开）。</summary>
        public bool IsPreviewActive
        {
            get { return previewActive; }
        }

        /// <summary>
        /// 折跃演出之前的过渡弹窗（Dialog_MessageBox）此刻是否还开着。
        /// 供开发者预览入口做防叠开判断：开着时拒绝预览，只查询、不关闭它。
        /// </summary>
        public bool IsPreCutsceneDialogOpen
        {
            get { return preCutsceneDialogStarted && IsWindowStillOpen(preCutsceneDialogWindow); }
        }

        /// <summary>
        /// 开启开发者只读预览。纯内存标记，不写存档。
        /// 预览期间主循环跳过一切自动剧情，防止抢播。
        /// </summary>
        public void BeginPreview()
        {
            previewActive = true;
        }

        /// <summary>结束开发者只读预览。恢复主循环的自动剧情检查，不永久改旗标。</summary>
        public void EndPreview()
        {
            previewActive = false;
        }

        /// <summary>某个里程碑是否已经触发过</summary>
        public bool IsMilestoneTriggered(string milestoneId)
        {
            if (string.IsNullOrEmpty(milestoneId)) return false;
            return triggeredMilestones.Contains(milestoneId);
        }

        /// <summary>记录"这个里程碑触发了"</summary>
        public void MarkMilestoneTriggered(string milestoneId)
        {
            if (string.IsNullOrEmpty(milestoneId)) return;
            if (!triggeredMilestones.Contains(milestoneId))
            {
                triggeredMilestones.Add(milestoneId);
            }
        }

        /// <summary>记录"这个里程碑的信封已经弹出来了"</summary>
        public void MarkLetterPending(string milestoneId)
        {
            if (string.IsNullOrEmpty(milestoneId)) return;
            if (!pendingLetterMilestones.Contains(milestoneId))
            {
                pendingLetterMilestones.Add(milestoneId);
            }
        }

        /// <summary>玩家点了「继续」或信件被关闭时调用，移除"待处理"标记</summary>
        public void ClearLetterPending(string milestoneId)
        {
            if (string.IsNullOrEmpty(milestoneId)) return;
            pendingLetterMilestones.Remove(milestoneId);
        }

        // ── 每 tick 调用 ───────────────────────────────────────────────

        /// <summary>
        /// GameComponent 的主循环。注意：**游戏暂停时这个方法照样会被调用**，
        /// 所以我们在这里不能假设游戏世界在推进 —— 只做"检查条件"这种幂等的事。
        /// </summary>
        public override void GameComponentUpdate()
        {
            // ══════════════════════════════════════════════════════════
            // 【这一串 early return 是踩坑换来的，少一行就会红字刷屏】
            // ══════════════════════════════════════════════════════════

            // ① 必须最先判这个。
            //    GameComponentUpdate 在**主菜单、选剧本界面、生成地图**这些
            //    非游戏状态下照样会被调用。那时 Find.FactionManager 还没建好，
            //    下面任何一句 Find.AnyPlayerHomeMap 都会抛：
            //      NullReferenceException
            //        at Verse.Find.get_FactionManager()
            //        at Verse.Game.get_AnyPlayerHomeMap()
            //    日志里几百条红字全是这一句引起的。
            if (Current.ProgramState != ProgramState.Playing)
            {
                // ★ 选人界面顺手做一件事：把男主被「随机」按钮改掉的
                //   背景故事刷回来。这件事必须在这里做，不能等到进了游戏 ——
                //   因为玩家在界面上看到的就是错的。
                //   （不判断具体是哪个非 Playing 状态：只要还处在
                //     "还没进地图"的初始化阶段就都该护着，主菜单时
                //     Current.Game 为 null，方法内部自己会退出。）
                EnforceHeroBackstoryDuringSetup();
                return;
            }

            // ② 没有游戏实例 → 什么都不做
            if (Current.Game == null) return;

            // ③ 玩家还没有殖民地地图 → 等地图生成完再说。
            //    否则第一封信会在生成地图的过程中弹出来，
            //    那时窗口系统和地图都没准备好。
            if (Find.AnyPlayerHomeMap == null) return;
            if (Find.TickManager == null) return;

            if (previewActive) return;
            // 未绑定的普通开局保持静默。缺包时只暂停剧情，保留原进度并提示一次。
            if (Story == null)
            {
                if (loadError != null)
                {
                    Messages.Message("[RimWalkers] 剧情已暂停。" + loadError, MessageTypeDefOf.RejectInput, false);
                    loadError = null;
                }
                return;
            }

            // ★★★ 开局前传：游戏一开始就自动弹 galgame 界面，不经过任何信封。
            //
            // 【为什么这一句必须放在下面的"频率控制"之前】
            //   这里踩过一个坑：GameComponentUpdate 虽然暂停时也会被调用，
            //   但下面的频率控制以前用的是 Find.TickManager.TicksGame —— 那玩意
            //   游戏一暂停就不增长了。而开局那一刻恰好是暂停的（选完剧本、
            //   地图刚生成完，游戏是暂停状态等玩家点继续）。
            //   于是 "now - lastCheckTick &lt; CHECK_INTERVAL" 永远成立，
            //   每次都直接 return，前传根本没机会执行。
            //   现在频率控制已经换成真实秒数，但前传这项检查仍然故意放在最前面：
            //   它自带 1 秒的起播延迟，不该被任何别的节流逻辑拖慢。
            if (TryPlayPrologue()) return;

            // ★★★ 折跃演出之前的过渡弹窗（2026-11-04 新增）。
            //
            // 【整条开局流程长这样】
            //   ① 开幕前传（galgame 界面，长篇）
            //   ② 过渡弹窗（原版风格的对话框，"十年过去了，出发吧"）
            //   ③ 女主折跃入场（实时演出，镜头飞过去 + 特效 + 她落地）
            //   ④ 信封（「天降之物」那封信，点「继续」进入相遇剧情）
            //
            // 【为什么它必须夹在 TryPlayPrologue 和 StoryCutscene.Update 之间】
            //   · 放在 TryPlayPrologue 之后：前传没演完就别弹这个，
            //     否则玩家会一边看十年前的小镇往事，一边被"十年后出发"打断。
            //   · 放在 StoryCutscene.Update 之前：演出是由里程碑触发的
            //     （见下面的 TriggerMilestone → StoryCutscene.TryStart），
            //     弹窗没关就不能让里程碑检查跑，否则镜头会在弹窗底下偷偷飞走。
            if (TryPlayPreCutsceneDialog()) return;

            // ★ 折跃入场的实时演出（见 StoryCutscene.cs 的说明）。
            //   Update() 返回 true = 镜头还在飞 / 她刚落地 / 镜头正停在她身上，
            //   这时必须立刻 return：
            //   · 不能再去检查别的里程碑，否则镜头还在飞信就弹出来了；
            //   · 不能走下面的 CleanupLostPendingLetters —— 演出期间那封
            //     「天降之物」的信还没进信栈（要等演出结束才弹），清理逻辑
            //     会把它当成"玩家把信丢了"，虽然会重新塞回信栈不致死档，
            //     但会白白多弹一条"信已放回"的提示。
            if (StoryCutscene.Update()) return;

            // 控制检查频率（单位：秒，暂停时照样走）
            float nowSeconds = UnityEngine.Time.realtimeSinceStartup;
            if (nowSeconds - lastCheckSeconds < CHECK_INTERVAL_SECONDS) return;
            lastCheckSeconds = nowSeconds;

            // ★ 先清掉"玩家已经把信扔掉"的待处理标记（见方法注释）
            CleanupLostPendingLetters();

            // ★ 再检查一次"旧版本 bug 造成的死档"：某封带动作的信被当成
            //   "玩家想跳过"处理掉了，可那个动作（生成女主）其实从没执行过。
            //   这里做一次补救（见方法注释）。
            RecoverSkippedHeroineSpawn();

            // ★ 保持"剧情指定的那一对"在社交面板上始终可见（见 StoryOpinion 的方法注释）。
            //   原理：原版面板要靠"两人之间存在社交记忆"才肯画出这一行；
            //   严格模式把所有日常社交记忆都拦掉了，这一行就会整个消失（连 0 都不显示）。
            //   所以这里每半秒兜底塞一条数值为 0 的剧情记忆：面板认得人，数字依然是 0。
            //   幂等：已经有那条记忆时什么都不做，重复调用没有副作用。
            StoryOpinion.EnsureControlledPairMemories();

            // ★ 临时诊断（问题定位后连同 Diag_SocialPanel.cs 一起删掉）：
            //   把社交面板相关类型的成员名单、以及"主角↔女主"这一对的实际判断值
            //   打到 Player.log，用来查清社交面板为什么不画这一行。
            //   内部自带"只打一次"的开关，不会刷屏。
            Diag_SocialPanel.DumpTypesOnce();
            Diag_SocialPanel.DumpPairOnce();
            Diag_SocialPanel.InstallTrace();
            Diag_SocialPanel.FlushTrace();

            StoryData data = Story;
            if (data == null || data.milestones == null || data.milestones.Count == 0) return;

            // 如果剧本要求"殖民地必须有目标种族"，就先检查。
            // 骨架阶段默认关掉（requireRace = false），方便任何开局都能测试。
            if (data.requireRace && !ColonyHasRace(data.raceDefName)) return;

            // 遍历所有里程碑，找第一个"条件满足且还没触发过"的
            for (int i = 0; i < data.milestones.Count; i++)
            {
                StoryMilestone mile = data.milestones[i];
                if (mile == null) continue;

                // 已经触发过 → 跳过
                if (IsMilestoneTriggered(mile.id)) continue;

                // 信已经弹出来还没点 → 跳过（避免刷屏）
                if (pendingLetterMilestones.Contains(mile.id)) continue;

                // ★ 章节前置：必须已经走过 requireNode 指定的节点，否则不触发（防止跳章）
                if (!HasVisited(mile.requireNode)) continue;

                // 条件不满足 → 跳过
                if (mile.condition == null) continue;
                if (!mile.condition.Evaluate()) continue;

                // ★ 条件达成：弹信封
                TriggerMilestone(mile);
                break; // 一次只弹一封，等玩家处理完再弹下一封
            }
        }

        /// <summary>
        /// 触发一个里程碑：弹出一封原生画风的带选项信件。
        /// 「信封画风不变」—— 这里用的是 RimWorld 自己的 ChoiceLetter，
        /// 样式完全由 LetterDef 决定，和官方信件一模一样。
        /// </summary>
        private void TriggerMilestone(StoryMilestone mile)
        {
            // ★ 只有「让女主登场」这一个动作有专属演出。
            //   其他动作（以后可能有的纯剧情信）直接弹信。
            //
            //   为什么标记"已触发"要推迟到演出结束（TriggerMilestoneLetter 里）：
            //   如果现在就标记，而演出中途因为读档 / 换地图被 Abort 了，
            //   这封信就永远不会弹 —— 又是一次死档。
            //   推迟标记之后，中途失败最多是"重演一遍演出"，绝不会丢剧情。
            if (mile.action == "spawnHeroine")
            {
                bool started = StoryCutscene.TryStart(mile, delegate { TriggerMilestoneLetter(mile); });

                if (started)
                {
                    if (Prefs.DevMode)
                    {
                        Log.Message("[RimWalkers] 里程碑「" + mile.id + "」改为折跃演出入场，"
                                  + "演出结束后再弹信。");
                    }
                    return;
                }

                // 演不出来（没有地图 / 找不到空地 / 镜头没准备好）
                // → 安静地走下面的老流程，直接弹信。
            }

            TriggerMilestoneLetter(mile);
        }

        /// <summary>
        /// 真正"把这个里程碑的信弹出来"的那一步。
        ///
        /// 【为什么不写在 TriggerMilestone 里】
        ///   因为折跃演出需要现场演几秒钟，弹信必须等它演完。
        ///   演出那边通过回调来调这个方法。拆成独立的两个方法，
        ///   就保证了"标记 + 弹信"这两件事在任何路径下都是成对发生的。
        /// </summary>
        private void TriggerMilestoneLetter(StoryMilestone mile)
        {
            if (mile == null) return;

            MarkMilestoneTriggered(mile.id);
            MarkLetterPending(mile.id);

            // 真正把信弹出来。万一弹不出来（比如 LetterDef 没加载成功），
            // 就必须立刻撤掉 pending 标记 —— 否则后续所有里程碑都会被
            // "上一封信还没处理"永远挡住，剧情直接死档。
            if (!PushLetter(mile))
            {
                ClearLetterPending(mile.id);
            }
        }

        /// <summary>
        /// 只做一件事：按照里程碑里的文字造一封信，塞进右上角的信栈。
        ///
        /// 【和 TriggerMilestone 的区别】本方法**不碰任何状态**
        /// （不标记里程碑已触发、不改 pending 列表）。这样它就能被
        /// 「玩家把信丢了 → 把信找回来」这条补救路径复用：
        /// 重弹时如果顺手又调 MarkMilestoneTriggered，里程碑就被判成
        /// "已经演过了"，这封信就再也弹不出来了。
        ///
        /// 返回 false 表示信栈没接住（LetterDef 缺失、LetterMaker 返回 null 等），
        /// 调用方要据此做兜底，不能傻等。
        ///
        /// showLetter 参数：
        ///   true  → 信直接弹到屏幕中央，玩家立刻看到（首次触发用这个）
        ///   false → 只放回右上角信栈，不抢屏、不打断玩家（把丢掉的信找回来时用）
        /// </summary>
        private bool PushLetter(StoryMilestone mile, bool showLetter = true)
        {
            if (mile == null) return false;

            // LetterDef 必须先在 XML 里加载成功，否则什么都做不了
            LetterDef letterDef = DefDatabase<LetterDef>.GetNamedSilentFail("RimWalkers_Letter");
            if (letterDef == null)
            {
                Log.Error("[RimWalkers] 找不到 LetterDef 'RimWalkers_Letter'，"
                        + "请检查 Defs/LetterDefs/RimWalkers_Letter.xml 是否被正确加载。");
                return false;
            }

            // ★ 关键：LetterMaker 会按照 LetterDef 里的 <letterClass> 反射创建对象。
            //   我们在 XML 里把 letterClass 写成了 RimWalkers.Story.StoryLetter，
            //   所以这里拿到的就是一个 StoryLetter 实例（带「继续 / 推迟」按钮）。
            Letter letter = LetterMaker.MakeLetter(
                mile.letterTitle,
                mile.letterText,
                letterDef);

            if (letter == null)
            {
                Log.Error("[RimWalkers] 创建信件失败（LetterMaker 返回 null）。");
                return false;
            }

            // 把里程碑信息灌进信件，随后它才能知道点「继续」该跳哪个节点
            StoryLetter storyLetter = letter as StoryLetter;
            if (storyLetter != null)
            {
                storyLetter.Setup(mile);
            }
            else
            {
                // 兜底：XML 里 letterClass 配错时，信件还是弹得出来（只是没有自定义按钮）。
                // 玩家至少能看到剧情提示，不会以为是 mod 坏了。
                Log.Warning("[RimWalkers] LetterDef 的 letterClass 不是 StoryLetter，"
                          + "信件将以默认样式显示。请把 RimWalkers_Letter.xml 里的 "
                          + "<letterClass>RimWalkers.Story.StoryLetter</letterClass> 改回来。");
            }

            // 送进信栈。参数说明：
            //   letter       —— 信件本体
            //   textLetterText —— null，正文已经在 letter 里了
            //   associatedLetters —— 0，不附带其他信件
            //   showLetter —— 是否立刻弹到屏幕中央（见方法注释）
            if (Find.LetterStack == null) return false;
            Find.LetterStack.ReceiveLetter(letter, null, 0, showLetter);
            return true;
        }

        // ── 辅助 ───────────────────────────────────────────────────────

        /// <summary>
        /// "清理检查"是否已经跑过至少一轮。
        /// 【用途】读档瞬间信栈可能还没恢复完，这时去看"信在不在"会误判成
        /// "玩家把信扔了"，从而把里程碑全部标记成已跳过 —— 剧情就断了。
        /// 所以第一轮只做个表态（把标志置 true），不真的清理。
        /// 这个字段是运行时状态，不进存档（读档后重新从头来一遍，正好）。
        /// </summary>
        private bool cleanupStarted = false;

        /// <summary>
        /// 前几次"把信找回来"时，额外给玩家弹一条小提示。
        /// 超过这个次数就只静默放回信栈，避免一直刷提示烦人。
        /// 计数只活在这一局游戏里，不进存档（读档后重新计数，无所谓）。
        /// </summary>
        private const int REPROMPT_NOTIFY_TIMES = 3;

        /// <summary>
        /// 记录每一封信"被丢掉后又被找回来"过几次。key = 里程碑 id。
        /// 纯运行时数据，不进存档 —— 它只用来决定"这次还要不要弹提示"，
        /// 丢掉这个计数不会影响剧情正确性。
        /// </summary>
        private readonly Dictionary<string, int> lostLetterRepromptCount = new Dictionary<string, int>();

        /// <summary>
        /// 兜底：玩家如果**不点「继续」也不点「推迟」，而是直接右键把信封弄没了**，
        /// 那这封信就从信栈里消失了，但 pendingLetterMilestones 里还留着它的 id。
        ///
        /// 【以前的写法（有 bug，已废弃）】
        ///   一发现信不见了，就"当作玩家想跳过"：标记里程碑已触发 + 清掉 pending 标记。
        ///   后果是：手一抖右键关掉信封 → 这封信带来的剧情（比如生成女主）永远不执行，
        ///   而且里程碑被标成"已经演过了"，再也弹不出来 —— 直接死档。
        ///
        /// 【现在的写法】
        ///   把"信被丢掉"理解成"玩家暂时不想处理这个信封"，于是**把信原样放回信栈**：
        ///   · 不动 triggeredMilestones（剧情步骤确实还没演过）
        ///   · 不动 pendingLetterMilestones（它本来就在里面）
        ///   · 用 PushLetter 重新造一封一模一样的信
        ///   这样右键误触最多让信封晚几个 tick 回来，绝不会丢剧情。
        ///
        /// 【防骚扰】
        ///   前 REPROMPT_NOTIFY_TIMES 次会额外弹一条小提示，告诉玩家
        ///   "这封信还得处理，已经放回信栈了"，免得他以为是游戏抽风。
        ///   再往后就只静默放回信栈、不再刷提示，但**永远不放弃**这个里程碑：
        ///   只要他不点「继续」，这封信就一直能找回来。
        ///   （想彻底不要这段剧情，就点开信封点「继续」，让它演完。）
        ///
        /// 本方法每 250 tick 跑一次（游戏暂停时不跑）。
        /// </summary>
        private void CleanupLostPendingLetters()
        {
            // 第一轮不清理（原因见 cleanupStarted 的注释）
            if (!cleanupStarted)
            {
                cleanupStarted = true;
                return;
            }

            if (pendingLetterMilestones == null || pendingLetterMilestones.Count == 0) return;
            if (Find.LetterStack == null) return;

            List<Letter> letters = Find.LetterStack.LettersListForReading;
            if (letters == null) return;

            // 第一遍：收集"信栈里已经找不到"的里程碑 id（不在遍历中改集合）
            List<string> lost = null;
            for (int i = 0; i < pendingLetterMilestones.Count; i++)
            {
                string mileId = pendingLetterMilestones[i];
                if (string.IsNullOrEmpty(mileId)) continue;

                bool found = false;
                for (int j = 0; j < letters.Count; j++)
                {
                    StoryLetter sl = letters[j] as StoryLetter;
                    if (sl != null && sl.milestoneId == mileId)
                    {
                        found = true;
                        break;
                    }
                }
                if (found) continue;

                if (lost == null) lost = new List<string>();
                lost.Add(mileId);
            }

            if (lost == null) return;

            // 第二遍：统一处理 —— 把丢掉的信重新放回信栈
            for (int i = 0; i < lost.Count; i++)
            {
                string mileId = lost[i];

                // 先从剧本里把里程碑定义找回来（信的文字、节点、动作都写在里面）
                StoryMilestone mile = FindMilestone(mileId);

                if (mile == null)
                {
                    // 剧本里根本没有这个 id（换过剧本、改过 JSON 的极端情况）。
                    // 没有定义就造不出信，只能放行，否则后面所有剧情都会被
                    // 这个"幽灵 id"永久堵死。
                    MarkMilestoneTriggered(mileId);
                    ClearLetterPending(mileId);
                    Log.Warning("[RimWalkers] 找不到里程碑定义，只能跳过：" + mileId);
                    continue;
                }

                int times;
                lostLetterRepromptCount.TryGetValue(mileId, out times);

                // 重新造信并送进信栈。这一步**不改任何状态**，
                // 所以里程碑仍然处于"待处理"，玩家之后点「继续」照样能推进。
                // showLetter: false —— 只放回信栈，不抢屏（否则玩家每丢一次，
                // 几秒后屏幕中央就又弹出来，显得像游戏在跟他较劲）。
                if (!PushLetter(mile, false))
                {
                    // 信都造不出来（LetterDef 缺失等）→ 只能放行，
                    // 否则剧情会永远卡在这一步。
                    MarkMilestoneTriggered(mileId);
                    ClearLetterPending(mileId);
                    Log.Warning("[RimWalkers] 信件无法重弹，只能跳过里程碑：" + mileId);
                    continue;
                }

                lostLetterRepromptCount[mileId] = times + 1;

                // 前几次给玩家一句人话解释，避免他一头雾水
                if (times < REPROMPT_NOTIFY_TIMES)
                {
                    Messages.Message(
                        "RimWalkers_LetterRecovered".Translate(),
                        MessageTypeDefOf.NeutralEvent,
                        false);   // false = 这条小提示不写进"历史消息"面板
                }

                Log.Message("[RimWalkers] 信件被丢弃，已重新放回信栈（第 "
                          + (times + 1) + " 次）：" + mileId);
            }
        }

        /// <summary>
        /// 按 id 在剧本的里程碑列表里找一个里程碑定义。
        /// 找不到返回 null（调用方负责兜底）。
        ///
        /// 【为什么要从剧本里找，而不是把 StoryMilestone 整个存进信件里】
        ///   信件是会被存进存档的，里面塞一个剧本对象既臃肿又容易
        ///   因为剧本 JSON 改动而对不上。存一个 id 字符串最稳。
        /// </summary>
        private StoryMilestone FindMilestone(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;

            StoryData data = Story;
            if (data == null || data.milestones == null) return null;

            for (int i = 0; i < data.milestones.Count; i++)
            {
                StoryMilestone m = data.milestones[i];
                if (m != null && m.id == id) return m;
            }
            return null;
        }

        /// <summary>
        /// 补救检查是否已经跑过（一局只跑一次，避免日志刷屏）。
        /// 运行时字段，不进存档。
        /// </summary>
        private bool skippedSpawnRecovered = false;

        /// <summary>
        /// 补救：旧版本那个"信被丢掉就当跳过"的 bug 会把里程碑直接标成已触发，
        /// 但里程碑对应的动作（比如生成女主）根本没执行 —— 存档就此死掉。
        ///
        /// 这里做一次体检，条件全部满足才动手：
        ///   · 女主从没生成过（heroine 字段为 null）
        ///   · 剧本里有一封 action = "spawnHeroine" 的信
        ///   · 这封信在存档里显示"已经触发过"
        ///   · 但它不在待处理列表里（说明它不是"还挂在信栈上等玩家点"）
        /// 结论就是：它被人为跳过了。于是直接补执行一次生成。
        ///
        /// 【为什么不把信重新弹一遍】
        ///   因为玩家可能已经推进到后面的剧情节点了。重弹的那封信点「继续」
        ///   会把当前节点拽回旧节点，剧情会倒退。直接补生成更安全。
        /// 【为什么每局只做一次】
        ///   失败（比如地图还没准备好）之后不再反复尝试，免得日志刷屏；
        ///   而且这个补救只对"老存档"有意义，新存档正常情况下走不到这里。
        /// </summary>
        private void RecoverSkippedHeroineSpawn()
        {
            if (skippedSpawnRecovered) return;

            // 女主已经生成过 → 什么都不用做
            if (heroine != null) return;

            StoryData data = Story;
            if (data == null || data.milestones == null) return;

            for (int i = 0; i < data.milestones.Count; i++)
            {
                StoryMilestone m = data.milestones[i];
                if (m == null) continue;
                if (m.action != "spawnHeroine") continue;

                // 还没触发过 → 正常流程会把信弹出来，用不着补救
                if (!IsMilestoneTriggered(m.id)) continue;

                // 还挂在待处理列表里 → 说明信还在，等玩家自己点就行
                if (pendingLetterMilestones != null && pendingLetterMilestones.Contains(m.id)) continue;

                // 走到这里：这封信"已经演过"，但女主从没出现过 → 判定为被跳过
                skippedSpawnRecovered = true;

                Log.Warning("[RimWalkers] 检测到里程碑 '" + m.id
                          + "' 被跳过，但女主从未生成，正在补救生成。");

                SpawnHeroineOnce();

                if (heroine != null)
                {
                    Messages.Message(
                        "RimWalkers_HeroineRecovered".Translate(),
                        MessageTypeDefOf.NeutralEvent,
                        false);
                }
                return;
            }
        }

        /// <summary>
        /// ★ 开局前传：在没有任何信封参与的情况下，直接弹出 galgame 界面。
        ///
        /// 【用户要的效果】"把这段文本添加到游戏开局，直接弹 galgame 式界面，
        /// 不需要点信封"。所以这里**完全绕开** TriggerMilestone / StoryLetter
        /// 那套流程，直接 new 一个 Window_Galgame 塞进窗口栈。
        ///
        /// 【返回值是什么意思】true = "现在正在演前传（或马上就要演）"。
        /// 调用方（GameComponentUpdate）看到 true 就应该 return，
        /// 不要在同一次 tick 里再去检查里程碑 —— 否则玩家会一边看开场白、
        /// 一边被塞一封「天降之物」的信，两段剧情撞在一起。
        ///
        /// 【演完之后怎么办】演完把 prologuePlayed 标记成 true 并存档，
        /// 之后这个方法永远返回 false，剧情就正常按里程碑走了。
        /// </summary>
        private bool TryPlayPrologue()
        {
            // ── ① 没有剧本、或剧本没写 prologueStart → 不播 ──
            StoryData data = Story;
            if (data == null || string.IsNullOrEmpty(data.prologueStart)) return false;

            // ── ② 先确认这个存档该不该播（新开局 vs 老存档）──
            InitPrologueState(data);

            // ══════════════════════════════════════════════════════════
            // 情况 A：已经播过了（或者判定为老存档不该播）
            // ══════════════════════════════════════════════════════════
            if (prologuePlayed)
            {
                // 演完之后的"缓冲期"：先别急着塞「天降之物」那封信。
                // prologueFinishedAt < 0 表示这一局根本没演过前传（比如老存档
                // 或刚读档），那就没有任何理由再挡，直接放行。
                if (prologueFinishedAt < 0f) return false;

                float sinceFinish = UnityEngine.Time.realtimeSinceStartup - prologueFinishedAt;
                // 还在缓冲期内 → 继续挡住里程碑（信封延后弹出）
                return sinceFinish < PROLOGUE_AFTER_SECONDS;
            }

            // ══════════════════════════════════════════════════════════
            // 情况 B：还没播 → 准备开演
            // ══════════════════════════════════════════════════════════

            // ── ③ 窗口已经弹出去了 → 仍然要挡住里程碑，直到玩家看完 ──
            //    （prologuePlayed 会在窗口关闭的回调里变成 true）
            if (prologueStarted) return true;

            // ── ④ 计时：用**真实秒数**，跟游戏暂停无关 ──
            //    用户要的是"开局一秒后弹"，1 秒是很短的等待，
            //    目的只是让地图/窗口系统先完成第一帧初始化。
            float nowSeconds = UnityEngine.Time.realtimeSinceStartup;

            // 第一次进来：记下开始等待的时刻
            if (prologueWaitStart < 0f) prologueWaitStart = nowSeconds;

            float waited = nowSeconds - prologueWaitStart;

            // 还不够 1 秒 → 继续等（return true 是"先别推进别的剧情"）
            if (waited < PROLOGUE_WAIT_SECONDS) return true;

            // ── ⑤ 开演 ──
            // 【注意这里为什么不检查"屏幕上有没有别的窗口"】
            //   之前写过一版：等剧本自带的开场白对话框关掉再弹。但那样有两个问题：
            //   · 那个对话框关掉时游戏可能还是暂停的，等不到；
            //   · 窗口叠加其实不会崩 —— galgame 窗口在 Super 层，压在上面很正常，
            //     玩家点掉它就露出下面的口对话框，不妨碍。
            //   所以现在简单直接：等够时间就弹。
            OpenPrologueWindow(data.prologueStart);
            return true;
        }

        /// <summary>
        /// 决定"这个存档要不要播前传"。只在第一次调用时真正做判断，
        /// 之后靠 prologueInited 直接返回。
        ///
        /// 【判断规则】
        ///   · 全新的一局（还没触发过任何里程碑）→ 播
        ///   · 老存档（已经推进过剧情，或根本没有这个故事）→ 不播，直接放过
        ///
        /// 【为什么用 triggeredMilestones 判断】它是存档里最稳的"这局玩到哪了"
        /// 的标记：全新开局那一刻必然还是空的。老存档里一定有东西（或者
        /// prologuePlayed 这个字段压根不存在 → 默认的 true 本来就是"别播"）。
        /// </summary>
        private void InitPrologueState(StoryData data)
        {
            if (prologueInited) return;
            prologueInited = true;

            // 全新开局 = 一次里程碑都还没触发过
            bool brandNewGame = triggeredMilestones == null || triggeredMilestones.Count == 0;

            if (brandNewGame)
            {
                // 新局 → 播。把默认的 true 改回 false，等玩家看完再是 true
                prologuePlayed = false;
                if (Prefs.DevMode)
                {
                    Log.Message("[RimWalkers] 新开局：准备播放前传 '"
                        + data.prologueStart + "'");
                }
            }
            else
            {
                // 老存档 → 不打扰玩家
                prologuePlayed = true;
                if (Prefs.DevMode)
                {
                    Log.Message("[RimWalkers] 读到旧存档，跳过开局前传。");
                }
            }
        }

        /// <summary>
        /// 原版对话框被关掉的唯一收尾入口（点按钮、点 X、按 ESC 都会走到这里）。
        /// 靠 preCutsceneDialogShown 保证只执行一次。
        /// </summary>
        private void OnPreCutsceneDialogClosed()
        {
            if (preCutsceneDialogShown) return;

            preCutsceneDialogShown = true;
            preCutsceneDialogStarted = false;
            preCutsceneDialogWindow = null;
            preCutsceneDialogFinishedAt = UnityEngine.Time.realtimeSinceStartup;

            if (Prefs.DevMode)
            {
                Log.Message("[RimWalkers] 过渡弹窗已关闭，准备折跃演出。");
            }
        }

        /// <summary>
        /// 折跃演出之前的那个过渡弹窗。
        ///
        /// 【它在整条开局流程里的位置】
        ///   ① 开幕前传（galgame 界面）→ ② **这个弹窗** → ③ 折跃入场演出 → ④ 信封
        ///
        /// 【返回值】true = "现在正处在弹窗阶段"，调用方应该立刻 return，
        /// 不要在弹窗底下偷偷推进里程碑 —— 否则玩家还没点掉弹窗，
        /// 镜头就已经飞过去演折跃了。
        ///
        /// 【只用真实秒计时】原因和前传完全一样：开局那一刻游戏是暂停的，
        /// tick 不增长。见 prologueWaitStart 的注释。
        /// </summary>
        private bool TryPlayPreCutsceneDialog()
        {
            // ── ① 剧本没写这段文字 → 这一步直接跳过 ──
            StoryData data = Story;
            if (data == null || string.IsNullOrEmpty(data.preCutsceneDialog)) return false;

            // ── ② 先确认这个存档该不该弹（新开局 vs 老存档）──
            InitPreCutsceneState(data);

            float nowSeconds = UnityEngine.Time.realtimeSinceStartup;

            // ══════════════════════════════════════════════════════════
            // 情况 A：弹过了（或者判定为老存档不该弹）
            // ══════════════════════════════════════════════════════════
            if (preCutsceneDialogShown)
            {
                // 从没弹过（老存档 / 刚读档）→ 没有任何缓冲期要等
                if (preCutsceneDialogFinishedAt < 0f) return false;

                // 刚关掉 → 留半秒让玩家反应，这半秒里继续挡住折跃演出
                return (nowSeconds - preCutsceneDialogFinishedAt) < PRE_CUTSCENE_AFTER_SECONDS;
            }

            // ══════════════════════════════════════════════════════════
            // 情况 B：还没弹 / 正弹着
            // ══════════════════════════════════════════════════════════
            if (preCutsceneDialogStarted)
            {
                // ★ 每帧检查弹窗还在不在窗口栈里。
                //   为什么不只靠按钮回调：玩家可能点右上角的 X、或者按 ESC 关掉，
                //   那两种走不到回调。如果只信回调，这一局就永远卡在"等弹窗"上，
                //   折跃演出和那封信再也不会出现 —— 等于死档。
                //   这里查一次引用，不管用什么方式关掉的都能兜住。
                if (!IsWindowStillOpen(preCutsceneDialogWindow))
                {
                    OnPreCutsceneDialogClosed();
                    return true;   // 这一帧先让出去，下一帧开始计时
                }

                return true;       // 弹窗还开着 → 挡住后面的流程
            }

            // ── ③ 正式弹出来 ──
            OpenPreCutsceneDialog(data, nowSeconds);
            return true;
        }

        /// <summary>
        /// 决定"这个存档要不要弹过渡弹窗"。只在第一次调用时判断，之后靠
        /// preCutsceneInited 直接返回。判断规则和前传一模一样（见 InitPrologueState）。
        /// </summary>
        private void InitPreCutsceneState(StoryData data)
        {
            if (preCutsceneInited) return;
            preCutsceneInited = true;

            bool brandNewGame = triggeredMilestones == null || triggeredMilestones.Count == 0;

            if (brandNewGame)
            {
                preCutsceneDialogShown = false;   // 新局 → 要弹
            }
            else
            {
                preCutsceneDialogShown = true;    // 老存档 → 不打扰
                if (Prefs.DevMode)
                {
                    Log.Message("[RimWalkers] 读到旧存档，跳过折跃前的过渡弹窗。");
                }
            }
        }

        /// <summary>
        /// 真正把弹窗塞进窗口栈。
        ///
        /// 【为什么用原版 Dialog_MessageBox 而不是自绘】用户要的就是"弹窗"
        /// 这个观感 —— 前传是 galgame 界面、折跃是实时演出，中间插一个
        /// 原版的对话框，反而像一个"章节分隔符"，节奏上更清楚。
        /// </summary>
        private void OpenPreCutsceneDialog(StoryData data, float nowSeconds)
        {
            preCutsceneDialogStarted = true;

            try
            {
                // {主角}/{女主} 占位符在这里替换成真名
                string body = StoryVars.Resolve(data.preCutsceneDialog);
                string title = string.IsNullOrEmpty(data.preCutsceneDialogTitle)
                             ? null
                             : StoryVars.Resolve(data.preCutsceneDialogTitle);

                // 按钮文字：默认「出发」—— 这一步的含义就是"正式上路"。
                string buttonText = "RimWalkers_SetOff".Translate();

                Dialog_MessageBox dialog = new Dialog_MessageBox(
                    body,                       // 正文
                    buttonText,                 // A 按钮文字
                    delegate { OnPreCutsceneDialogClosed(); },  // A 按钮回调
                    null,                       // 没有 B 按钮
                    null,                       // B 按钮回调
                    title,                      // 标题（可为 null）
                    false);                     // A 按钮不是"破坏性"操作

                // 让玩家必须处理它，不能点空白处溜走（但 ESC / X 仍然可以关，
                // 关了我们也接得住，见上面的每帧检测）
                dialog.forcePause = true;
                dialog.closeOnCancel = true;

                preCutsceneDialogWindow = dialog;
                Find.WindowStack.Add(dialog);

                if (Prefs.DevMode)
                {
                    Log.Message("[RimWalkers] 过渡弹窗已弹出。");
                }
            }
            catch (System.Exception e)
            {
                // 弹不出来也不能卡死：直接当成"已经弹过"，往下走
                Log.Error("[RimWalkers] 打开过渡弹窗失败，已跳过：" + e);
                preCutsceneDialogStarted = false;
                preCutsceneDialogShown = true;
                preCutsceneDialogFinishedAt = nowSeconds;
            }
        }

        /// <summary>
        /// 这个窗口此刻还在窗口栈里吗。
        /// 传 null 一律返回 false（没有窗口的概念上就是"已经关掉了"）。
        /// </summary>
        private static bool IsWindowStillOpen(Window window)
        {
            if (window == null) return false;
            if (Find.WindowStack == null) return false;

            // 注意：1.7 的 Find.WindowStack.Windows 类型是 IList<Window>，不是 List<Window>
            System.Collections.Generic.IList<Window> windows = Find.WindowStack.Windows;
            if (windows == null) return false;

            for (int i = 0; i < windows.Count; i++)
            {
                if (windows[i] == window) return true;
            }
            return false;
        }

        /// <summary>
        /// 真正把 galgame 窗口弹出来。
        ///
        /// 【为什么传一个回调进去】窗口关掉的方式只有一种 —— 玩家点到最后一句
        /// （此时 node.next 是空串，窗口自己 Close）。但我们得知道"看完了"，
        /// 才能把 prologuePlayed 标记成 true。所以让窗口在关闭时回调我们。
        ///
        /// 【万一窗口弹不出来】捕获异常并直接把 prologuePlayed 设成 true，
        /// 否则会陷入"每次检查都想弹、每次都失败"的死循环，剧情彻底卡住。
        /// </summary>
        private void OpenPrologueWindow(string startNodeId)
        {
            prologueStarted = true;

            try
            {
                Window_Galgame window = new Window_Galgame(startNodeId);
                window.onFinished = delegate
                {
                    // 玩家看完了 → 存档里记一笔，以后不再打扰
                    prologuePlayed = true;
                    prologueStarted = false;
                    // 记下"刚刚演完"的时刻，用来让「天降之物」那封信延后几秒再弹。
                    // 见张 TryPlayPrologue 里的情况 A 分支。
                    prologueFinishedAt = UnityEngine.Time.realtimeSinceStartup;
                    if (Prefs.DevMode)
                    {
                        Log.Message("[RimWalkers] 开局前传播放完毕，剧情交给里程碑系统。");
                    }
                };
                Find.WindowStack.Add(window);
            }
            catch (System.Exception ex)
            {
                // 出问题不能让玩家卡死：记日志、跳过前传、继续走正常剧情
                Log.Error("[RimWalkers] 打开开局前传失败，已跳过：" + ex);
                prologuePlayed = true;
                prologueStarted = false;
                prologueFinishedAt = UnityEngine.Time.realtimeSinceStartup;
            }
        }

        /// <summary>只用于识别旧版《天降之物》开局，其他剧本直接由注册表匹配。</summary>
        public static bool IsTianJiangScenario()
        {
            // 读剧本要用 Current.Game，没游戏就直接否
            if (Current.Game == null) return false;

            Scenario scenario = Find.Scenario;
            if (scenario == null) return false;

            // Scenario.AllParts 是 IEnumerable<ScenPart>，
            // 这里故意手写 foreach —— Linq 的 OfType 在 -nostdlib 手工引用下
            // 会报 CS0121 二义性（System.Linq.dll 和 mscorlib 各有一份）。
            foreach (ScenPart part in scenario.AllParts)
            {
                ScenPart_ConfigPage_ConfigureStartingPawns_KindDefs kd =
                    part as ScenPart_ConfigPage_ConfigureStartingPawns_KindDefs;
                if (kd == null || kd.kindCounts == null) continue;

                for (int i = 0; i < kd.kindCounts.Count; i++)
                {
                    if (kd.kindCounts[i] == null) continue;
                    if (kd.kindCounts[i].kindDef == null) continue;
                    if (kd.kindCounts[i].kindDef.defName == "TianJiang_Hero") return true;
                }
            }

            return false;
        }

        /// <summary>
        /// ★ 选人界面（Entry 阶段）把男主被「随机」按钮改掉的背景故事刷回来。
        ///
        /// 【为什么需要这一步】
        /// 玩家在选剧本后的选人界面点「随机」，游戏会重新生成这个小人。
        /// 实测：某些生成路径会绕过 PawnKindDef 的 fixedChildBackstories，
        /// 把背景换成官方的随机背景 —— 小人立刻变得"不符合开局条件"，
        /// 玩家看到的人生履历和自己剧本里写的完全不是一回事。
        ///
        /// 【XML 层已有一道防线】
        /// PawnKind_TianJiang.xml 里加了 backstoryCategories，
        /// 把随机池收窄成本 mod 专属的两个分类，正常情况下随机也只会
        /// 在这两个背景之间抽。但那是"减少可能性"，不是"绝对保证"。
        /// 这里再强制写一遍字段，等于上双保险。
        ///
        /// 【为什么不等到进游戏再改】
        /// 因为玩家在选人界面上就能看到背景。进游戏才改的话，
        /// 玩家会先看到错的、进游戏后突然变成对的，观感很怪。
        /// </summary>
        public static void EnforceHeroBackstoryDuringSetup()
        {
            // ★ 第一道必须先判：主菜单也是 ProgramState.Entry，
            //   那时 Current.Game 是 null，Find.GameInitData 会直接抛 NRE。
            //   （这正是日志里那一串 NullReferenceException 的同款陷阱）
            if (Current.Game == null) return;

            // 没进选人流程 / 还没开始生成小人 → 什么都不做
            if (Find.GameInitData == null) return;
            List<Pawn> pawns = Find.GameInitData.startingAndOptionalPawns;
            if (pawns == null || pawns.Count == 0) return;

            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p.story == null || p.kindDef == null) continue;
                if (p.kindDef.defName != "TianJiang_Hero") continue;
                EnforceBackstoryOnPawn(p);
            }
        }

        /// <summary>
        /// 把一个小人的背景故事按回剧本指定的版本。
        /// 男主用 TianJiang_Hero_* 那一对，女主用 TianJiang_Heroine_* 那一对，
        /// 其它 PawnKind 一律不碰（直接返回）。
        ///
        /// 【为什么需要它】玩家在选人界面按「随机」时，RimWorld 会重新掷背景，
        /// 把固定的那对换掉。有两个地方会调用这里把它刷回去：
        ///   1. Harmony 挂在 PawnGenerator.GeneratePawn 上的 Postfix（生成完立刻改）
        ///   2. Harmony 挂在 Page_ConfigureStartingPawns.DoWindowContents 上的 Postfix（界面每帧兜底）
        /// </summary>
        public static void EnforceBackstoryOnPawn(Pawn p)
        {
            if (p == null || p.story == null || p.kindDef == null) return;

            string childName;
            string adultName;
            switch (p.kindDef.defName)
            {
                case "TianJiang_Hero":
                    childName = "TianJiang_Hero_Childhood";
                    adultName = "TianJiang_Hero_Adulthood";
                    break;
                case "TianJiang_Heroine":
                    childName = "TianJiang_Heroine_Childhood";
                    adultName = "TianJiang_Heroine_Adulthood";
                    break;
                default:
                    return;   // 不是我们的角色，别动
            }

            BackstoryDef child = DefDatabase<BackstoryDef>.GetNamedSilentFail(childName);
            BackstoryDef adult = DefDatabase<BackstoryDef>.GetNamedSilentFail(adultName);

            // ★ 重要：如果 Def 没加载出来（比如 requiresSpawnCategory 没关掉、
            //   背景被 BackstoryDatabase 丢弃），这里会是 null。
            //   那就打一次日志说明问题，然后放弃 —— 不要用 null 覆盖，
            //   否则小人会变成"没有背景故事"，游戏会报一堆 red error。
            if (child == null || adult == null)
            {
                if (!warnedMissingBackstory)
                {
                    warnedMissingBackstory = true;
                    Log.Error("[RimWalkers] 找不到背景故事 Def（" + childName + " / " + adultName + "）。"
                            + "可能是 BackstoryDef 里没写 <requiresSpawnCategory>false</requiresSpawnCategory>："
                            + "默认值是 true，含义是「必须被某个 FactionDef 的 backstoryCategories 引用才会被收录」，"
                            + "我们的自定义分类没有派系引用，所以背景会被静静丢掉。");
                }
                return;
            }

            // ★ 2026-11-03 新增：技能兴趣也在这里固定。
            //
            // 【为什么放在"提前返回"之前】
            //   下面有一句"背景已经是目标版本 → 直接 return"，
            //   那是为了省掉重复赋值。但技能兴趣必须不受它影响：
            //   玩家在选人界面按「随机」时，背景可能恰好已经对了、
            //   而随机兴趣却被重新洗了一遍，这时如果跟着 return 走了，
            //   兴趣就再也刷不回来。
            //
            // 【会不会每帧都做无用功】
            //   不会。SetFixedPassionsByKind 内部会先比对一次
            //   "当前兴趣是不是已经等于表里要求的"，
            //   一致就直接返回，不写任何字段、不打日志。
            //   这个补丁确实每帧都会走到（选人界面 DoWindowContents），
            //   但代价只是遍历十几个技能记录，可以忽略。
            //
            // 【为什么按 kindDef 分流而不是硬编码名字】
            //   见 CharacterSpawner.SetFixedPassionsByKind 的注释 ——
            //   男主、女主各一张表，别的角色一个字都不动。
            try
            {
                CharacterSpawner.SetFixedPassionsByKind(p);
            }
            catch (System.Exception e)
            {
                Log.Warning("[RimWalkers] 固定技能兴趣时出错（不影响游戏）：" + e.Message);
            }

            // ★ 2026-11-04 新增：特性也在这里固定（同样必须在 early return 之前）。
            //
            // 【为什么男主也要走这条】
            //   男主不是我们用 CharacterSpawner.SpawnHeroine 造的，
            //   他是游戏自己生成的，玩家还能在选人界面按「随机」重掷特性。
            //   所以只能在"选人界面每帧兜底"这条路上刷回去。
            //   （女主的特性在她出生那一刻就装好了，这里再刷一遍也无害 ——
            //     她此时还没生成，根本走不到这个函数。）
            //
            // 【会不会每帧都清空重装】
            //   不会。SetFixedTraitsFor 内部第一步就比对"当前特性是不是已经
            //   正好等于表里那一套"，一致就立刻返回，不写字段也不打日志。
            try
            {
                CharacterSpawner.SetFixedTraitsByKind(p);
            }
            catch (System.Exception e)
            {
                Log.Warning("[RimWalkers] 固定特性时出错（不影响游戏）：" + e.Message);
            }

            // ★ 2026-11-04 新增：男主的出门装备。
            //
            // 【为什么只给男主穿、而且不锁定】
            //   女主的装备是"造型的一部分"，必须锁死才不会被玩家换掉；
            //   男主没有立绘要对，这六件只是"开局送一套"，玩家后期
            //   完全应该能换成更好的 —— 所以 locked: false。
            //
            // 【为什么只在男主身上调】
            //   这里虽然按 kindDef 已经分流到了男主分支，但保险起见还是判一次；
            //   女主我们自己在 SpawnHeroine 里穿，不需要走这条每帧的路。
            if (p.kindDef.defName == "TianJiang_Hero")
            {
                try
                {
                    CharacterSpawner.ApplyHeroGear(p);
                }
                catch (System.Exception e)
                {
                    Log.Warning("[RimWalkers] 给男主穿装备时出错（不影响游戏）：" + e.Message);
                }
            }

            // 已经是目标背景 → 不用动（绝大多数情况走这一支，零开销）
            if (p.story.Childhood == child && p.story.Adulthood == adult) return;

            p.story.Childhood = child;
            p.story.Adulthood = adult;

            // ★ 2026-11-03 修（重要，以前这里的结论是错的）：
            //   原来注释写"技能加成本来就是用到时按背景现算的"——**不对**。
            //   背景里的 <skillGains> 只在角色生成那一瞬间被应用一次，
            //   算出来就存进存档变成死数字，之后改背景，技能等级不会跟着动。
            //   而我们恰恰是"事后硬改背景"的，所以必须在这里手动补一次。
            //   EnsureBackstorySkillLevels 是"只补不压"的幂等实现，
            //   补丁 C 每帧都会走到这儿也不会把等级越补越高。
            // 【工作标签】那个确实是现算的（getter 里遍历背景），不用管。
            try
            {
                CharacterSpawner.EnsureBackstorySkillLevels(p);
            }
            catch (System.Exception e)
            {
                // 这里写全名 System.Exception，因为本文件没有 using System;
                Log.Warning("[RimWalkers] 按背景补齐技能等级时出错（不影响游戏）：" + e.Message);
            }

            if (Prefs.DevMode)
            {
                Log.Message("[RimWalkers] 已把 " + p.LabelShort + " 的背景故事刷回剧本指定的版本。");
            }
        }

        // 缺背景 Def 的错误只打一次，不然选人界面每帧都打会把日志刷爆
        private static bool warnedMissingBackstory = false;

        /// <summary>
        /// 判断玩家的殖民地（任意一张地图）里是否有指定种族的活人。
        /// 种族 defName 传 Milira_Race 就查米莉拉。
        /// </summary>
        public static bool ColonyHasRace(string raceDefName)
        {
            if (string.IsNullOrEmpty(raceDefName)) return false;

            List<Map> maps = Find.Maps;
            if (maps == null) return false;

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
                    if (p.def.defName == raceDefName) return true;
                }
            }
            return false;
        }

        // ── 角色引用 ───────────────────────────────────────────────────

        /// <summary>
        /// 拿当前的剧情进度组件。没有游戏时返回 null。
        /// （下面那些 static 方法都要用它，抽出来省得重复写）
        /// </summary>
        private static StoryProgress GetComponent()
        {
            if (Current.Game == null) return null;
            return Current.Game.GetComponent<StoryProgress>();
        }

        /// <summary>
        /// 取男主。第一次调用时自动认人，之后一直用缓存的那个。
        ///
        /// 【认人规则】取殖民地里 thingIDNumber 最小的那个自由民。
        ///   thingIDNumber 是全局单调递增的，开局第一个造出来的小人编号最小。
        ///   我们的剧本开局只有男主一个人，所以这条规则非常稳。
        ///
        /// 【为什么不存名字字符串】
        ///   玩家可以随时改名、主角也可能被驱逐/死亡，
        ///   存引用才能每一帧都拿到最新状态（死了能检测到，改名能立刻生效）。
        /// </summary>
        public static Pawn GetMainCharacterCached()
        {
            StoryProgress comp = GetComponent();
            if (comp == null) return null;

            // 缓存还有效（人还活着、还没离开地图）→ 直接返回
            if (comp.mainCharacter != null
                && !comp.mainCharacter.Dead
                && !comp.mainCharacter.Destroyed)
            {
                return comp.mainCharacter;
            }

            // 否则重新认人
            Pawn found = CharacterSpawner.FindMainCharacter();
            // ★ 预览期间只读认人，不写回 mainCharacter（持久化字段），
            //   避免在其他剧本/未初始化存档里预览时污染缓存。
            if (!comp.previewActive)
            {
                comp.mainCharacter = found;
            }
            return found;
        }

        /// <summary>
        /// 取女主。还没生成过就返回 null（文本里的 {女主} 会退化成"她"）。
        /// </summary>
        public static Pawn GetHeroineCached()
        {
            StoryProgress comp = GetComponent();
            if (comp == null) return null;

            if (comp.heroine != null
                && !comp.heroine.Dead
                && !comp.heroine.Destroyed)
            {
                return comp.heroine;
            }
            return null;
        }

        /// <summary>
        /// 生成女主并让她加入殖民地，然后把引用记下来。
        /// 已经生成过就直接返回旧的（防止重复生成两个女主）。
        ///
        /// 由 StoryLetter.OnContinue() 根据里程碑的 action 字段调用。
        /// </summary>
        public void SpawnHeroineOnce()
        {
            // 已经有一个活着的女主 → 不再生成
            Pawn existing = GetHeroineCached();
            if (existing != null)
            {
                Log.Message("[RimWalkers] 女主已存在，跳过重复生成：" + existing.LabelShort);
                return;
            }

            // 尽量让她出现在男主身边，视觉上像是"她走过来了"
            Pawn hero = GetMainCharacterCached();
            IntVec3? near = null;
            if (hero != null && hero.Spawned)
            {
                near = hero.Position;
            }

            SpawnHeroineAt(near);
        }

        /// <summary>
        /// 在指定位置附近生成女主，并把她的引用记进 heroine。
        ///
        /// 【为什么需要这个方法（而不是只用 SpawnHeroineOnce）】
        ///   折跃演出要把她放在"镜头已经飞过去的那块空地"上，
        ///   而不是男主身边。但生成之后**必须**记进 heroine ——
        ///   否则 GetAll 之类的逻辑会以为"女主还没出现"，
        ///   文本里的 {女主} 会一直退化成"她"，后面所有以她为对象的
        ///   判断（剧情条件、占位符替换）也都会失败。
        ///
        /// 【传 null 就是"放在男主旁边"】SpawnHeroineOnce 就是拿 null 调它。
        ///
        /// 返回生成出来的 Pawn；失败返回 null。
        /// </summary>
        public Pawn SpawnHeroineAt(IntVec3? near)
        {
            // 已经有一个活着的女主 → 不再生成（和 SpawnHeroineOnce 同一条保险）
            Pawn existing = GetHeroineCached();
            if (existing != null)
            {
                Log.Message("[RimWalkers] 女主已存在，跳过重复生成：" + existing.LabelShort);
                return existing;
            }

            Map map = Find.AnyPlayerHomeMap;
            if (map == null)
            {
                Log.Error("[RimWalkers] 没有殖民地地图，无法生成女主");
                return null;
            }

            Pawn spawned = CharacterSpawner.SpawnHeroine(map, near);
            if (spawned == null)
            {
                Log.Error("[RimWalkers] 女主生成失败，请检查 PawnKindDef 'TianJiang_Heroine' 是否存在");
                return null;
            }

            heroine = spawned;
            return spawned;
        }

        // ── 存档 ───────────────────────────────────────────────────────

        /// <summary>
        /// 存档/读档。RimWorld 会自动调用。
        /// 每个 Scribe_Value.Look 的第三个参数是"旧存档没有这个字段时的默认值" ——
        /// 这样即使玩家用旧版本存档，加字段也不会崩。
        /// </summary>
        /// <summary>
        /// 把 v1（单剧本、字段摊在根上）存档迁移成 v2（分桶）。
        ///
        /// 【什么时候跑】只在读档的 LoadingV1 阶段跑一次，写档永远不跑。
        /// 【幂等性】packs 里已经有数据就直接跳过 —— 不会再搬一遍。
        /// 【兜底】旧档连 storyId 都没写过（组件挂上去后玩家没进过剧情），
        /// 但有里程碑/节点数据时，按首发剧本 DEFAULT_PACK_ID 建桶。
        /// </summary>
        private void MigrateFromV1()
        {
            if (packs == null) packs = new List<PackProgress>();

            bool hasLegacyData =
                !string.IsNullOrEmpty(legacyStoryId)
                || !string.IsNullOrEmpty(legacyCurrentNode)
                || (legacyTriggeredMilestones != null && legacyTriggeredMilestones.Count > 0)
                || (legacyVisitedNodes != null && legacyVisitedNodes.Count > 0)
                || (legacyPendingLetterMilestones != null && legacyPendingLetterMilestones.Count > 0)
                || (legacyOpinionAppliedNodes != null && legacyOpinionAppliedNodes.Count > 0);

            if (packs.Count == 0 && hasLegacyData)
            {
                legacySingleFile = string.IsNullOrEmpty(currentPackId);
                PackProgress migrated = new PackProgress();
                migrated.packId = string.IsNullOrEmpty(legacyStoryId)
                    ? DEFAULT_PACK_ID
                    : legacyStoryId;
                migrated.currentNode = legacyCurrentNode ?? "";
                if (legacyTriggeredMilestones != null)
                    migrated.triggeredMilestones = legacyTriggeredMilestones;
                if (legacyVisitedNodes != null)
                    migrated.visitedNodes = legacyVisitedNodes;
                if (legacyPendingLetterMilestones != null)
                    migrated.pendingLetterMilestones = legacyPendingLetterMilestones;
                if (legacyOpinionAppliedNodes != null)
                    migrated.opinionAppliedNodes = legacyOpinionAppliedNodes;
                migrated.lastCheckTick = legacyLastCheckTick;
                packs.Add(migrated);

                if (string.IsNullOrEmpty(currentPackId)) currentPackId = migrated.packId;

                Log.Message("[RimWalkers] 旧存档进度已迁移到分桶结构：剧本 '"
                    + migrated.packId + "'，当前节点 '"
                    + (string.IsNullOrEmpty(migrated.currentNode) ? "(未开始)" : migrated.currentNode)
                    + "'，已触发里程碑 " + migrated.triggeredMilestones.Count + " 个");
            }
            else if (string.IsNullOrEmpty(currentPackId) && packs.Count == 1 && packs[0] != null)
            {
                // 已有分桶但没记住"这局用哪个"（理论上不该发生），补一下
                currentPackId = packs[0].packId;
            }

            if (saveVersion < SAVE_VERSION_CURRENT) saveVersion = SAVE_VERSION_CURRENT;

            // 临时字段用完即弃，别让旧数据长期挂在内存里
            legacyTriggeredMilestones = null;
            legacyVisitedNodes = null;
            legacyPendingLetterMilestones = null;
            legacyOpinionAppliedNodes = null;
        }

        /// <summary>
        /// 存档/读档。RimWorld 会自动调用。
        /// 每个 Scribe_Value.Look 的第三个参数是"旧存档没有这个字段时的默认值" ——
        /// 这样即使玩家用旧版本存档，加字段也不会崩。
        ///
        /// 【v2 写档格式】saveVersion + currentPackId + packs[]，
        /// 外加与剧本无关的角色引用 / 前传标记。旧字段一个都不写。
        /// </summary>
        public override void ExposeData()
        {
            base.ExposeData();

            // ── 存档结构版本 ───────────────────────────────────────────
            if (Scribe.mode == LoadSaveMode.Saving && saveVersion < SAVE_VERSION_CURRENT)
            {
                saveVersion = SAVE_VERSION_CURRENT;
            }

            Scribe_Values.Look(ref saveVersion, "saveVersion", 0);

            // ── v1 旧字段：只在读旧档时读，绝不写回 ─────────────────────
            //   写回的话新档里会同时出现新旧两套字段，以后就有两份
            //   互相打架的"真相"，迁移逻辑也再也分不清谁是新的。
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                Scribe_Values.Look(ref legacyStoryId, "storyId", "");
                Scribe_Values.Look(ref legacyCurrentNode, "currentNode", "");
                Scribe_Collections.Look(ref legacyTriggeredMilestones,
                    "triggeredMilestones", LookMode.Value);
                Scribe_Collections.Look(ref legacyVisitedNodes,
                    "visitedNodes", LookMode.Value);
                Scribe_Collections.Look(ref legacyPendingLetterMilestones,
                    "pendingLetterMilestones", LookMode.Value);
                Scribe_Values.Look(ref legacyLastCheckTick, "lastCheckTick", -99999);
                Scribe_Collections.Look(ref legacyOpinionAppliedNodes,
                    "opinionAppliedNodes", LookMode.Value);
            }

            // ── v2 分桶结构 ───────────────────────────────────────────
            Scribe_Values.Look(ref currentPackId, "currentPackId", "");
            Scribe_Values.Look(ref legacySingleFile, "legacySingleFile", false);
            Scribe_Collections.Look(ref packs, "packs", LookMode.Deep);

            // ★ 开局前传的两个状态标记。
            //   【为什么 prologueInited 也必须存】如果不存，读档后它永远是 false，
            //   于是 InitPrologueState 会重新用 triggeredMilestones 判断一次 ——
            //   而玩家完全可能在"刚看完前传、还没触发任何里程碑"时存了档，
            //   那样读档就会被判成"新局"，开场白被强行重播一遍。
            //   存下来就锁死了"这个存档已经处理过前传"这个事实。
            //   【默认值为什么是 true】老存档（没有这个字段）读进来就是"别播"，
            //   行为与旧版本一致，不会突然被塞一段开场白。
            Scribe_Values.Look(ref prologuePlayed, "prologuePlayed", true);
            Scribe_Values.Look(ref prologueInited, "prologueInited", false);

            // ★ 折跃之前那个过渡弹窗的两个状态标记。
            //   逻辑和前传完全一样：默认 true 保证老存档不被塞弹窗，
            //   inited 保证"刚弹完还没触发里程碑时存档"读档不会重弹。
            Scribe_Values.Look(ref preCutsceneDialogShown, "preCutsceneDialogShown", true);
            Scribe_Values.Look(ref preCutsceneInited, "preCutsceneInited", false);

            // ★ 角色引用：用 Scribe_References 存 Pawn 对象引用（不是名字字符串！）
            //   第三个参数 false = 不要"找不到就当错误"（角色可能已死/已离开，这是正常的）
            Scribe_References.Look<Pawn>(ref mainCharacter, "mainCharacter", false);
            Scribe_References.Look<Pawn>(ref heroine, "heroine", false);

            // ── 读档后收尾 ─────────────────────────────────────────────
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                MigrateFromV1();

                // 分桶里的集合已在各自 ExposeData 里补过 null；
                // 这里再确认一次 packs 本身，防止空引用。
                if (packs == null) packs = new List<PackProgress>();
            }
        }
    }
}
