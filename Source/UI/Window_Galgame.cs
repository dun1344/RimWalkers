// ═══════════════════════════════════════════════════════════════════════
//  Window_Galgame.cs — galgame 剧情窗口（全屏）
// ───────────────────────────────────────────────────────────────────────
//  【这个类是干什么的】
//  用户要的"点击继续后暂停游戏，随后画面渐变（黑屏到 galgame 界面）"，
//  就是由这个窗口实现的。它是整个 mod 的脸面 —— 玩家真正看到的东西。
//
//  【画面结构】（从下往上画，后面的盖前面的）
//      ┌──────────────────────────────────┐
//      │  背景图（Textures/Story/xxx）      │
//      │              [立绘]              │
//      │  ┌────────────────────────────┐  │
//      │  │ 说话人名字                  │  │
//      │  │ 正文文本（打字机逐字显示）    │  │
//      │  └────────────────────────────┘  │
//      └──────────────────────────────────┘
//
//  【黑屏渐变怎么做】
//  窗口打开时记下时间，然后画一层黑色遮罩，alpha 从 1 线性降到 0
//  （约 0.6 秒）。因为窗口是盖在游戏画面上的，全黑那一刻看起来就是
//  "画面黑了"，然后 galgame 界面从黑里透出来 —— 就是用户要的渐变过渡。
//
//  【为什么用 Window 而不是别的 UI 系统】
//  · Window 是 RimWorld 原生的窗口系统，自带输入拦截、图层、暂停控制
//  · 全屏只需把 InitialSize 设成屏幕尺寸
//  · forcePause = true 让窗口打开期间游戏保持暂停
//
//  【给接手的人】
//  · 想改排版位置 → 见 DoWindowContents 里的各个 Rect
//  · 想改渐变速度 → 见 FADE_DURATION 常量
//  · 想改打字机速度 → 见 TYPE_SPEED 常量
//  · 想加"历史记录""自动播放"等功能 → 在这个类里加字段即可
//  · **贴图不存在不会崩** —— 会退化成纯色块，方便先把流程跑通
// ═══════════════════════════════════════════════════════════════════════

using System.Collections.Generic;
using Verse;
using RimWorld;
using UnityEngine;
using RimWalkers.Story;

namespace RimWalkers.UI
{
    /// <summary>
    /// 全屏 galgame 剧情窗口。
    /// 用法：Find.WindowStack.Add(new Window_Galgame("节点id"));
    /// </summary>
    public class Window_Galgame : Window
    {
        // ── 可调参数（改这里就能调手感）────────────────────────────────

        /// <summary>黑屏渐变的持续时间（秒）。0.6 秒左右比较舒服</summary>
        private const float FADE_DURATION = 0.6f;

        /// <summary>打字机速度：每秒显示多少个字</summary>
        private const float TYPE_SPEED = 30f;

        /// <summary>对话框高度</summary>
        private const float DIALOG_HEIGHT = 190f;

        /// <summary>对话框左右边距</summary>
        private const float DIALOG_MARGIN = 70f;

        /// <summary>对话框距屏幕底部的距离</summary>
        private const float DIALOG_BOTTOM_GAP = 46f;

        /// <summary>
        /// 按住 Ctrl 快进时，两句之间的间隔（秒）。
        /// 太小会看不清、太大快进就没有意义，0.05 秒约等于"刷屏"。
        /// </summary>
        private const float FAST_FORWARD_DELAY = 0.05f;

        /// <summary>回顾列表最多保留多少条 —— 防止超长剧情把内存吃满</summary>
        private const int MAX_HISTORY = 300;

        // ── 运行时状态（不进存档）──────────────────────────────────────

        /// <summary>从哪个节点开始演</summary>
        private string currentNodeId;

        /// <summary>当前节点对象（从剧本里查出来的）</summary>
        private StoryNode node;

        /// <summary>窗口打开时的时刻（用来算渐变进度）</summary>
        private float openTime;

        /// <summary>这一句文本已经显示了几个字（打字机用）</summary>
        private float revealed;

        /// <summary>上一次更新时刻（算 deltaTime 用）</summary>
        private float lastTickTime;

        /// <summary>缓存的背景贴图，避免每帧都去查</summary>
        private Texture2D bgTex;

        /// <summary>缓存的立绘贴图</summary>
        private Texture2D portraitTex;

        /// <summary>贴图是否已经尝试加载过（null 也要只查一次）</summary>
        private bool texturesLoaded;

        // 已经报过"缺图"的路径，只报一次。
        // static 是因为同一个路径可能在多个窗口/多次打开里重复出现，
        // 而这条日志对排查有用、对玩家是噪声 —— 报一次就够。
        // 【给接手的人】这里只存路径字符串、不含任何存档数据，所以 static 是安全的。
        // 用 List 而不是 HashSet：本机是手工 csc 编译，HashSet<T> 会同时命中
        // System.Core 和 System.Private.CoreLib 两份定义，报 error CS0433 二义性。
        // 这个列表最多十几条，List.Contains 的开销可以忽略。
        private static readonly List<string> warnedPaths = new List<string>();

        /// <summary>
        /// 已经把 {主角}/{女主} 等占位符换成真名的文本。
        /// 换节点时重算一次（见 ResolveCurrentNode）。
        /// 用这个而不是 node.text —— 否则剧情里会直接把花括号念出来。
        /// </summary>
        private string resolvedText;

        /// <summary>
        /// ★ 播完回调。窗口演到最后一句（next 是空串）自己关闭时调用一次。
        ///
        /// 【谁在用】StoryProgress.OpenPrologueWindow() 会设这个回调，
        /// 用来把"开局前传已经演完了"记进存档 —— 否则玩家每次读档
        /// 都要被强制重看一遍开场白。
        ///
        /// 【为什么用委托而不是让窗口直接去改 StoryProgress】
        ///   窗口只负责"演"，不该知道剧情进度是怎么存的。
        ///   留一个空洞，谁开的窗谁负责收尾，代码干净也更好测。
        ///
        /// 【可以为 null】信封触发的普通剧情不设这个回调，窗口会先判空。
        /// </summary>
        public System.Action onFinished;

        /// <summary>回调是否已经触发过 —— 保证只触发一次</summary>
        private bool finishedFired;

        // ── 对话回顾（2026-12-11 新增）──────────────────────────────────

        /// <summary>回顾里的一条。说话人为空表示旁白/选项记录。</summary>
        private class HistoryEntry
        {
            public string speaker;
            public string text;
            public bool isChoice;
        }

        /// <summary>本次窗口里播过的所有台词，最新的在最后。</summary>
        private readonly List<HistoryEntry> history = new List<HistoryEntry>();

        /// <summary>回顾面板是否打开（打开时暂停自动推进、拦住点击推进）</summary>
        private bool historyOpen;

        /// <summary>回顾面板的滚动位置</summary>
        private Vector2 historyScroll;

        /// <summary>回顾面板打开的第一帧需要把滚动条甩到底部</summary>
        private bool historyScrollToBottom;

        /// <summary>已经记进 history 的节点 id —— 防止来回跳节点时重复记录</summary>
        private string lastHistoryNodeId;

        /// <summary>
        /// 跳过途中不记回顾（2026-12-11）。
        /// 跳过会一次性走几十个节点，全记进去的话回顾面板会被塞满
        /// 玩家根本没看的台词，反而找不到自己想回看的那一句。
        /// </summary>
        private bool suppressHistory;

        // ── 跳过二次确认（2026-12-11 新增）──────────────────────────────

        /// <summary>
        /// 是否正在显示"确定要跳过吗"的确认面板。
        ///
        /// 【为什么自绘而不是用 Dialog_MessageBox】
        ///   本窗口的 layer 是 WindowLayer.Super，比原版 Dialog 层高，
        ///   原版弹窗会被压在这层下面 —— 玩家根本看不见。所以确认面板
        ///   必须由本窗口自己画在最上面。
        /// </summary>
        private bool confirmSkipOpen;

        // ── Ctrl 快进（2026-12-11 新增）──────────────────────────────────

        /// <summary>快进时距离自动推进下一句还剩多少秒</summary>
        private float autoAdvanceTimer;

        /// <summary>
        /// 是否为开发者只读预览（2026-11-11 用户批准的小补丁）。
        /// 为 true 时：不写 currentNode/visitedNodes、不结算好感、
        /// 关闭时不触发 onFinished、支持 ESC 退出、显示预览角标。
        /// </summary>
        private bool isPreview;

        // ── 构造 ───────────────────────────────────────────────────────

        /// <summary>
        /// 打开窗口。startNodeId 是剧本 JSON 里的节点 id；
        /// 传空则从剧本的 startNode 开始。等价于 preview=false（正式剧情）。
        /// </summary>
        public Window_Galgame(string startNodeId) : this(startNodeId, false)
        {
        }

        /// <summary>
        /// 打开窗口。preview=true 进入开发者只读预览模式，
        /// 整个导航链不写进度/访问/好感，关闭时不触发正式收尾回调。
        /// </summary>
        public Window_Galgame(string startNodeId, bool preview)
        {
            isPreview = preview;
            currentNodeId = startNodeId;

            // ── 窗口行为设定 ──
            // forcePause：窗口打开期间游戏保持暂停。
            //   这就是用户要的"点继续后暂停游戏"。
            forcePause = true;

            // absorbInputAroundWindow：拦住鼠标点击，不让点到底下的游戏
            absorbInputAroundWindow = true;

            // 不显示关闭按钮和 X —— galgame 界面不该有系统装饰
            doCloseButton = false;
            doCloseX = false;

            // 不允许点外面关掉（否则玩家一不小心就把剧情跳过了）
            closeOnClickedOutside = false;

            // 预览模式允许 ESC 退出（方便测试快速关闭）；
            // 正式剧情保持 false —— 防止玩家按 ESC 误关跳过剧情。
            closeOnCancel = isPreview;

            // ★★★ 必须显式关掉"回车 = 确认关闭"。
            //   Verse.Window 的 closeOnAccept 默认是 true，窗口栈收到回车时会
            //   调 OnAcceptKeyPressed() → Close()。表现出来就是玩家按一下回车，
            //   整段剧情直接没（2026-12-11 用户报的 bug）。
            //   我们要的回车语义是"推进一句台词"（见 HandleClickToAdvance），
            //   不是"关窗"，所以这里必须置 false。
            closeOnAccept = false;

            // 不允许拖动/缩放 —— 全屏窗口拖不动
            draggable = false;
            resizeable = false;

            // Super 层：确保画在所有游戏 UI 之上
            layer = WindowLayer.Super;

            // 不出声。剧情界面有自己的氛围，开窗关窗"咔"一声会破坏沉浸感，
            // 所以显式把两个音效设成 null（Window 内部会判空，不会崩）。
            // 将来想加音效：换成 SoundDefOf.Click 之类的就行。
            soundAppear = null;
            soundClose = null;
        }

        /// <summary>
        /// 窗口尺寸 = 整个屏幕。
        /// 注意：这里必须写全名 Verse.UI —— 因为本文件自己就在 RimWalkers.UI
        /// 命名空间里，直接写 UI 会被解析成 RimWalkers.UI，编译器会报
        /// "命名空间 RimWalkers.UI 中不存在 screenWidth"。这是很常见的坑。
        /// </summary>
        public override Vector2 InitialSize
        {
            get { return new Vector2(Verse.UI.screenWidth, Verse.UI.screenHeight); }
        }

        // ── 生命周期 ───────────────────────────────────────────────────

        /// <summary>窗口打开后调用：记录起始时间，开始渐变</summary>
        public override void PostOpen()
        {
            base.PostOpen();
            openTime = UnityEngine.Time.realtimeSinceStartup;
            lastTickTime = openTime;
            ResolveCurrentNode();
        }

        /// <summary>
        /// 每帧更新。注意游戏是暂停的，所以不能用 Find.TickManager 计时，
        /// 必须用 Unity 的实时时钟（暂停时它照样走）。
        /// </summary>
        public override void WindowUpdate()
        {
            base.WindowUpdate();

            float now = UnityEngine.Time.realtimeSinceStartup;
            float dt = now - lastTickTime;
            lastTickTime = now;

            // 防止切出去很久再切回来时 dt 巨大，一下把字全刷出来
            if (dt > 0.2f) dt = 0.2f;

            // 打字机推进
            if (node != null && node.typewriter && resolvedText != null)
            {
                if (revealed < resolvedText.Length)
                {
                    revealed += dt * TYPE_SPEED;
                }
            }
            else if (node != null)
            {
                // 关了打字机的节点，直接全部显示
                revealed = resolvedText != null ? resolvedText.Length : 0;
            }

            // ── Ctrl 快进（2026-12-11 新增）──
            // 【规则】按住 Ctrl + 文字已打完 + 当前节点没有选项 → 自动往下一句跳。
            // 【为什么有选项时不快进】分歧点必须玩家自己选，快进冲过去就等于
            //   替玩家做决定，读档回来还找不着自己为什么走了那条线。
            UpdateFastForward(dt);

            // ── Esc 跳过 / H 回顾（2026-12-11 新增）──
            HandleHotkeys();
        }

        /// <summary>
        /// 按住 Ctrl 自动推进。每句之间隔 FAST_FORWARD_DELAY 秒，
        /// 这样快进时玩家还能看清每句大致的形状，而不是一帧闪过去。
        /// </summary>
        private void UpdateFastForward(float dt)
        {
            // 回顾面板/确认面板打开时不快进 —— 玩家在看别的东西
            if (historyOpen || confirmSkipOpen) return;

            if (node == null) return;

            // 有选项的节点不自动跳
            bool hasChoices = node.choices != null && node.choices.Count > 0;
            if (hasChoices)
            {
                autoAdvanceTimer = 0f;
                return;
            }

            bool holding = Input.GetKey(KeyCode.LeftControl)
                           || Input.GetKey(KeyCode.RightControl);

            if (!holding)
            {
                autoAdvanceTimer = 0f;
                return;
            }

            // 字还没打完 → 先把这一句全部显出来（快进也不该看半句）
            string fullText = resolvedText ?? "";
            if (revealed < fullText.Length)
            {
                revealed = fullText.Length;
                autoAdvanceTimer = 0f;
                return;
            }

            autoAdvanceTimer += dt;
            if (autoAdvanceTimer < FAST_FORWARD_DELAY) return;

            autoAdvanceTimer = 0f;
            GoToNode(node.next);
        }

        // ── 对话回顾：记录 ─────────────────────────────────────────────

        /// <summary>
        /// 把当前这一句记进回顾列表。由 ResolveCurrentNode 调用（带节点 id 去重）。
        /// </summary>
        private void RecordHistory(StoryNode n)
        {
            if (n == null) return;

            HistoryEntry entry = new HistoryEntry();
            entry.speaker = string.IsNullOrEmpty(n.speaker) ? null : StoryVars.Resolve(n.speaker);
            entry.text = resolvedText ?? "";
            entry.isChoice = false;

            if (string.IsNullOrEmpty(entry.text)) return;

            history.Add(entry);
            TrimHistory();
            historyLayoutDirty = true;
        }

        /// <summary>把玩家选了哪个选项也记进回顾 —— 回头翻的时候才知道自己走了哪条线。</summary>
        private void RecordChoice(StoryChoice choice)
        {
            if (choice == null) return;

            string text = StoryVars.Resolve(choice.text);
            if (string.IsNullOrEmpty(text)) return;

            HistoryEntry entry = new HistoryEntry();
            entry.speaker = null;
            entry.text = "▶ " + text;
            entry.isChoice = true;

            history.Add(entry);
            TrimHistory();
            historyLayoutDirty = true;
        }

        /// <summary>超过上限时从最老的开始丢，防止超长剧情把内存吃满。</summary>
        private void TrimHistory()
        {
            while (history.Count > MAX_HISTORY)
            {
                history.RemoveAt(0);
            }
        }

        // ── 热键（Esc / H / 滚轮）──────────────────────────────────────

        /// <summary>
        /// 每帧读一次热键。放在 WindowUpdate 里而不是 OnCancelKeyPressed：
        /// 正式剧情的 closeOnCancel 是 false，原版 WindowStack 根本不会把 ESC
        /// 转给我们，只能自己读。
        /// </summary>
        private void HandleHotkeys()
        {
            // ① Esc：先关最上层的面板，再考虑跳过
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (confirmSkipOpen)
                {
                    confirmSkipOpen = false;
                    return;
                }
                if (historyOpen)
                {
                    historyOpen = false;
                    return;
                }
                if (isPreview)
                {
                    // 预览模式的 ESC 由原版 closeOnCancel 处理，这里让开
                    return;
                }
                confirmSkipOpen = true;
                return;
            }

            // ② H / Tab：开关回顾
            if (Input.GetKeyDown(KeyCode.H) || Input.GetKeyDown(KeyCode.Tab))
            {
                if (confirmSkipOpen) return;
                historyOpen = !historyOpen;
                if (historyOpen)
                {
                    historyLayoutDirty = true;
                    historyScrollToBottom = true; // 刚打开先看最新一句
                }
                return;
            }

            // ③ 滚轮往上：打开回顾（galgame 的通用习惯）
            if (!historyOpen && !confirmSkipOpen && Input.mouseScrollDelta.y > 0.1f)
            {
                historyOpen = true;
                historyLayoutDirty = true;
                historyScrollToBottom = true;
            }
        }

        // ── 跳过本段剧情（带二次确认）──────────────────────────────────

        /// <summary>
        /// 跳到本段剧情的结尾。
        ///
        /// 【为什么遇到选项就停】选项是玩家必须自己做的决定，
        /// 替玩家跳过等于替他选了一条线 —— 那比不让他跳过更糟。
        /// 所以只跳过"直线"部分，遇到分歧点就停在选项前面。
        /// </summary>
        private void SkipScene()
        {
            StoryData data = GetStory();
            if (data == null || node == null)
            {
                Close();
                return;
            }

            // 【为什么一格一格走，而不是直接算出终点再跳过去】
            //   每个节点在 ResolveCurrentNode 里都带着"副作用"：写进度、记访问过、
            //   结算好感、触发里程碑信件。直接跳终点会把这些全跳过，
            //   之后靠"访问过某节点"才触发的事件就永远不会来了 —— 存档会变得自相矛盾。
            //   一帧内连续走几十个节点，玩家感觉不到，但状态是一致的。
            int guard = 0;
            suppressHistory = true;
            try
            {
                while (guard++ < 2000)
                {
                    // 当前就在分歧点 → 停，让玩家自己选
                    if (node.choices != null && node.choices.Count > 0) return;

                    // 本段结束 → 正常关窗（PostClose 会做收尾）
                    if (string.IsNullOrEmpty(node.next))
                    {
                        Close();
                        return;
                    }

                    StoryNode nextNode;
                    if (!data.nodes.TryGetValue(node.next, out nextNode) || nextNode == null)
                    {
                        // 节点链断了 —— 停在这里，别让玩家卡死在黑屏
                        Log.Warning("[RimWalkers] 跳过时节点链断开：" + node.id + " -> " + node.next);
                        return;
                    }

                    GoToNode(node.next);

                    // 走到的这个节点如果有选项，就是玩家该做决定的地方，停下
                    if (node == null) return;
                    if (node.choices != null && node.choices.Count > 0) return;
                }
            }
            finally
            {
                // 无论从哪条路退出（含 Close / return / 异常）都要把开关拨回来，
                // 否则这一段之后所有剧情都不会再进回顾。
                suppressHistory = false;

                // 落到哪一句，回顾里要有这一句 —— 否则玩家翻回顾会发现自己
                // "凭空"出现在一个从没见过的节点上。
                if (node != null && currentNodeId != lastHistoryNodeId)
                {
                    lastHistoryNodeId = currentNodeId;
                    RecordHistory(node);
                }
            }
        }

        /// <summary>跳过确认面板 —— 自己画，因为原版 Dialog 层会被本窗口压住。</summary>
        private void DrawConfirmSkip(Rect inRect)
        {
            // 半透明压暗整屏，让玩家注意力集中在确认框上
            Widgets.DrawBoxSolid(inRect, new Color(0f, 0f, 0f, 0.55f));

            Rect box = new Rect(
                inRect.center.x - 300f,
                inRect.center.y - 110f,
                600f,
                220f);

            Widgets.DrawBoxSolid(box, new Color(0.08f, 0.09f, 0.12f, 0.98f));
            Widgets.DrawBoxSolidWithOutline(
                new Rect(box.x, box.y, box.width, 2f),
                new Color(0.85f, 0.6f, 0.35f, 0.9f),
                new Color(0f, 0f, 0f, 0f));

            Text.Font = GameFont.Medium;
            Text.Anchor = TextAnchor.UpperCenter;
            Widgets.Label(new Rect(box.x + 20f, box.y + 26f, box.width - 40f, 34f),
                "RimWalkers_SkipConfirmTitle".Translate());

            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperCenter;
            Widgets.Label(new Rect(box.x + 40f, box.y + 70f, box.width - 80f, 60f),
                "RimWalkers_SkipConfirmBody".Translate());

            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;

            Rect yes = new Rect(box.center.x - 220f, box.yMax - 62f, 200f, 40f);
            Rect no = new Rect(box.center.x + 20f, box.yMax - 62f, 200f, 40f);

            if (Widgets.ButtonText(yes, "RimWalkers_SkipConfirmYes".Translate()))
            {
                confirmSkipOpen = false;
                SkipScene();
                return;
            }

            if (Widgets.ButtonText(no, "RimWalkers_SkipConfirmNo".Translate()))
            {
                confirmSkipOpen = false;
            }
        }

        // ── 对话回顾面板 ───────────────────────────────────────────────

        /// <summary>回顾面板的每行高度缓存（内容不变就不重算）</summary>
        private readonly List<float> historyHeights = new List<float>();
        private float historyContentHeight;
        private bool historyLayoutDirty = true;

        /// <summary>按当前面板宽度重新排一遍行高。文字宽度一变就必须重算，否则会错位。</summary>
        private void RebuildHistoryLayout(float width)
        {
            historyHeights.Clear();
            historyContentHeight = 0f;

            Text.Font = GameFont.Small;

            for (int i = 0; i < history.Count; i++)
            {
                HistoryEntry e = history[i];
                float h = 0f;

                if (!string.IsNullOrEmpty(e.speaker))
                {
                    h += 26f;
                }

                float textH = Text.CalcHeight(e.text ?? "", width - 16f);
                h += Mathf.Max(textH, 24f) + 14f;

                historyHeights.Add(h);
                historyContentHeight += h;
            }

            historyContentHeight += 8f;
            historyLayoutDirty = false;
        }

        private void DrawHistoryPanel(Rect inRect)
        {
            Widgets.DrawBoxSolid(inRect, new Color(0f, 0f, 0f, 0.72f));

            Rect panel = new Rect(
                inRect.x + 90f,
                inRect.y + 50f,
                inRect.width - 180f,
                inRect.height - 100f);

            Widgets.DrawBoxSolid(panel, new Color(0.05f, 0.06f, 0.08f, 0.97f));
            Widgets.DrawBoxSolidWithOutline(
                new Rect(panel.x, panel.y, panel.width, 2f),
                new Color(0.45f, 0.62f, 0.85f, 0.9f),
                new Color(0f, 0f, 0f, 0f));

            // 标题
            Text.Font = GameFont.Medium;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(panel.x + 24f, panel.y + 12f, 400f, 34f),
                "RimWalkers_HistoryTitle".Translate());
            Text.Anchor = TextAnchor.UpperLeft;

            // 右上角关闭钮
            if (Widgets.ButtonText(new Rect(panel.xMax - 130f, panel.y + 12f, 108f, 32f),
                    "RimWalkers_Close".Translate()))
            {
                historyOpen = false;
                return;
            }

            float listWidth = panel.width - 60f;

            if (historyLayoutDirty)
            {
                RebuildHistoryLayout(listWidth);
            }

            Rect outRect = new Rect(panel.x + 24f, panel.y + 58f, listWidth, panel.height - 110f);

            // 第一帧把滚动条甩到最底部（最新的一句）
            if (historyScrollToBottom)
            {
                historyScroll.y = Mathf.Max(0f, historyContentHeight - outRect.height);
                historyScrollToBottom = false;
            }

            Rect viewRect = new Rect(0f, 0f, listWidth - 20f, Mathf.Max(historyContentHeight, outRect.height));

            // 本版本的 BeginScrollView 是 void，滚动位置通过 ref 就地更新。
            Widgets.BeginScrollView(outRect, ref historyScroll, viewRect);

            float y = 0f;
            Text.Font = GameFont.Small;

            for (int i = 0; i < history.Count; i++)
            {
                HistoryEntry e = history[i];
                float lineH = historyHeights[i];

                // 只有落在可视区里的行才画 —— 300 条全画一遍没必要
                if (y + lineH >= historyScroll.y && y <= historyScroll.y + outRect.height)
                {
                    float cy = y;

                    if (!string.IsNullOrEmpty(e.speaker))
                    {
                        Color old = GUI.color;
                        GUI.color = new Color(0.78f, 0.87f, 1f);
                        Widgets.Label(new Rect(0f, cy, viewRect.width, 24f), (string)e.speaker);
                        GUI.color = old;
                        cy += 26f;
                    }

                    Color oldText = GUI.color;
                    if (e.isChoice)
                    {
                        GUI.color = new Color(0.95f, 0.85f, 0.55f);
                    }
                    Widgets.Label(new Rect(0f, cy, viewRect.width, lineH - 14f), (string)(e.text ?? ""));
                    GUI.color = oldText;
                }

                y += lineH;
            }

            Widgets.EndScrollView();
        }


        // ── 节点切换 ───────────────────────────────────────────────────

        /// <summary>
        /// 根据 currentNodeId 从剧本里查出节点对象，并重置打字机。
        /// </summary>
        private void ResolveCurrentNode()
        {
            StoryData data = GetStory();
            if (data == null)
            {
                node = null;
                return;
            }

            // 没指定节点 → 从剧本开头开始
            if (string.IsNullOrEmpty(currentNodeId))
            {
                currentNodeId = data.startNode;
            }

            StoryNode found;
            if (!string.IsNullOrEmpty(currentNodeId) && data.nodes.TryGetValue(currentNodeId, out found))
            {
                node = found;
            }
            else
            {
                // 找不到节点 → 记日志，窗口显示一段提示而不是崩掉
                Log.Warning("[RimWalkers] 找不到剧情节点 '" + currentNodeId + "'");
                node = null;
            }

            // 重置打字机
            revealed = 0f;

            // ★ 把文本里的 {主角} / {女主} 换成真正的名字。
            //   【为什么在这里算一次而不是每帧算】
            //   正则替换有点开销，每帧跑一次没必要。
            //   节点切换时算一次就够了 —— 玩家不可能在同一个节点里中途改名。
            //   （如果真改了，下次换节点就会更新，可以接受）
            resolvedText = node != null ? StoryVars.Resolve(node.text) : null;

            // 换节点后重新加载贴图
            texturesLoaded = false;
            bgTex = null;
            portraitTex = null;
            LoadTextures();

            // 快进计时归零：新的一句必须重新等满 FAST_FORWARD_DELAY 才自动跳下一句，
            // 否则快进途中会"一帧跳十句"，玩家眼花也容易错过分支。
            autoAdvanceTimer = 0f;

            // ★ 对话回顾：把这一句记进本次窗口的历史。
            //   【为什么去重】玩家可能在读档后回到同一节点，或者手动跳回上一句，
            //   同一个节点 id 会再走一次 ResolveCurrentNode —— 不去重就会重复记。
            //   【为什么有 suppressHistory】跳过剧情时一次会掠过几十个节点，
            //   那些台词玩家根本没看见，记进回顾只会把面板塞满噪声。
            if (node != null && !suppressHistory && currentNodeId != lastHistoryNodeId)
            {
                lastHistoryNodeId = currentNodeId;
                RecordHistory(node);
            }

            // 把这个节点写进存档进度（读档后还能接上）
            // ★ 预览模式跳过：不写 currentNode / visitedNodes，避免污染正式进度。
            if (!isPreview)
            {
                StoryProgress progress = GetProgress();
                if (progress != null && !string.IsNullOrEmpty(currentNodeId))
                {
                    progress.SetNode(currentNodeId);
                }
            }

            // ★ 好感事件（2026-11-03 新增）—— 这一句如果写了 "opinion": N，
            //   就在这里给双方各加一笔好感。
            //   【为什么放在这里】这是"这个节点第一次被显示出来"的唯一入口，
            //     而且 ApplyNodeOpinion 内部有"一个节点只结算一次"的去重记录
            //     （存进存档），所以读档重播不会重复加。
            //   【不写 opinion 的节点】第一行判 amount == 0 就直接返回，几乎零开销。
            //   ★ 预览模式跳过：不结算好感，避免污染正式进度。
            if (node != null && !isPreview)
            {
                StoryOpinion.ApplyNodeOpinion(node);
            }
        }

        /// <summary>跳到下一个节点。nextId 为空表示剧情本段结束</summary>
        private void GoToNode(string nextId)
        {
            if (string.IsNullOrEmpty(nextId))
            {
                // 没有下一句了 → 关掉窗口，把控制权还给游戏
                Close();
                return;
            }
            currentNodeId = nextId;
            ResolveCurrentNode();
        }

        /// <summary>关窗口。RimWorld 的关闭流程由 Close() 处理</summary>
        private void Close()
        {
            Find.WindowStack.TryRemove(this, true);
        }

        /// <summary>
        /// 窗口关闭后调用一次（RimWorld 原生回调，任何关闭路径都会走到这里：
        /// 演到结尾自己关、玩家点绝路、被别的代码踢掉……）。
        ///
        /// 【为什么在这里触发 onFinished 而不是在 GoToNode 里】
        ///   如果只在"演到最后一句"时触发，那玩家用别的方式关掉窗口时
        ///   就收不到通知，StoryProgress 会一直以为"前传还没演完"，
        ///   于是永远挡住后面的里程碑 → 剧情死档。
        ///   挂在 PostClose 上，无论怎么关都算"这段演完了"，绝不会卡死。
        /// </summary>
        public override void PostClose()
        {
            base.PostClose();

            // 只触发一次：某些路径可能重复走 PostClose
            if (finishedFired) return;
            finishedFired = true;

            // ★ 预览模式不触发正式收尾回调（onFinished），
            //   避免预览关闭时把"前传已播完"等正式进度误写进存档。
            //   但需要结束预览（恢复 StoryProgress 主循环的自动剧情检查）。
            if (isPreview)
            {
                StoryProgress progress = GetProgress();
                if (progress != null)
                {
                    progress.EndPreview();
                }
                return;
            }

            if (onFinished != null)
            {
                System.Action callback = onFinished;
                // 先清空再调 —— 万一回调里又发生什么导致窗口被重新打开，
                // 也不会带着旧的回调无限递归。
                onFinished = null;
                try
                {
                    callback();
                }
                catch (System.Exception ex)
                {
                    // 回调里出问题不能影响窗口系统收尾，记日志吞掉
                    Log.Error("[RimWalkers] galgame 窗口的播完回调出错：" + ex);
                }
            }
        }

        // ── 贴图加载 ───────────────────────────────────────────────────

        /// <summary>
        /// 加载背景和立绘。找不到时返回 null，绘图代码会退化成纯色。
        /// 这样即使美术资源还没做好，剧情也能跑起来。
        /// </summary>
        private void LoadTextures()
        {
            if (texturesLoaded) return;
            texturesLoaded = true;

            if (node == null) return;

            if (!string.IsNullOrEmpty(node.background))
            {
                // 第二个参数 false = 找不到时不要往日志里刷红字
                bgTex = ContentFinder<Texture2D>.Get(node.background, false);
                if (bgTex == null && !warnedPaths.Contains("bg:" + node.background))
                {
                    warnedPaths.Add("bg:" + node.background);
                    Log.Message("[RimWalkers] 背景图缺失（不影响运行）：" + node.background);
                }
            }

            // ★ 立绘（2026-12-10 起走表情差分）
            //   拼路径（底图 + "_" + 表情）、找图、缺图回退底图、
            //   日志去重，全部交给 StoryPortrait —— 窗口只负责"画"。
            //   这里不再自己报缺图日志，否则会和 StoryPortrait 的 dedupe 两套并存、重复刷屏。
            if (!string.IsNullOrEmpty(node.portrait))
            {
                portraitTex = StoryPortrait.Load(node.portrait, node.expression);
            }
        }

        // ── 绘图 ───────────────────────────────────────────────────────

        /// <summary>
        /// 画整个界面。RimWorld 每帧调用一次。
        /// 绘制顺序 = 叠放顺序，后画的盖住先画的。
        /// </summary>
        public override void DoWindowContents(Rect inRect)
        {
            // ① 先铺一层全黑底 —— 保证不会看到游戏画面透过缝隙
            Widgets.DrawBoxSolid(inRect, Color.black);

            if (node == null)
            {
                DrawErrorScreen(inRect);
                return;
            }

            LoadTextures();

            // ② 背景图（铺满，保持比例）
            if (bgTex != null)
            {
                GUI.color = Color.white;
                GUI.DrawTexture(inRect, bgTex, ScaleMode.ScaleAndCrop);
            }

            // ③ 立绘（右侧，高度占屏幕 78%）
            if (portraitTex != null)
            {
                DrawPortrait(inRect);
            }

            // ④ 对话框 + 正文
            Rect dialogRect = new Rect(
                inRect.x + DIALOG_MARGIN,
                inRect.yMax - DIALOG_BOTTOM_GAP - DIALOG_HEIGHT,
                inRect.width - DIALOG_MARGIN * 2f,
                DIALOG_HEIGHT);

            DrawDialogBox(dialogRect);

            // ⑤ 选项按钮（有选项时画在对话框上方）
            //   ★ 回顾面板打开时不再画选项、也不再接受点击推进（见 ⑥）
            if (!historyOpen && !confirmSkipOpen && node.choices != null && node.choices.Count > 0)
            {
                DrawChoices(dialogRect);
            }
            else if (!historyOpen && !confirmSkipOpen)
            {
                // 没有选项 → 点任意处继续
                HandleClickToAdvance(inRect);
            }

            // 按键说明常驻右上角（有选项的时候也留着，不然玩家一到分歧点就忘了怎么回顾）
            if (!historyOpen && !confirmSkipOpen)
            {
                DrawContinueHint(inRect);
            }

            // ⑥ 最后画黑屏渐变遮罩 —— 必须画在最上层才能盖住一切
            DrawFade(inRect);

            // ⑦ 预览模式角标（画在最上层，黑屏渐变时也可见）
            if (isPreview)
            {
                DrawPreviewBadge(inRect);
            }

            // ⑧ 对话回顾面板（2026-12-11 新增）—— 盖在一切之上
            if (historyOpen)
            {
                DrawHistoryPanel(inRect);
            }

            // ⑨ 跳过确认面板 —— 比回顾还高一层，永远最后画
            if (confirmSkipOpen)
            {
                DrawConfirmSkip(inRect);
            }
        }

        /// <summary>预览模式的左上角角标，明确标注这是只读测试，不是正式剧情。</summary>
        private void DrawPreviewBadge(Rect inRect)
        {
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.UpperLeft;
            Color old = GUI.color;
            GUI.color = new Color(1f, 0.85f, 0.3f);
            Widgets.Label(new Rect(inRect.x + 14f, inRect.y + 10f, 300f, 20f),
                "[RimWalkers 预览] 只读测试，不写进度/好感 · ESC 退出");
            GUI.color = old;
            Text.Anchor = TextAnchor.UpperLeft;
        }

        /// <summary>
        /// 立绘绘制：等比缩放，水平居中，底边贴屏幕下沿。
        ///
        /// ★ 这里不假设图片是"竖屏半身"。美工给横构图（比如展翼半身）时，
        ///   竖屏区放不下双翼，会被裁掉或缩成一丁点。所以统一按"图片真实宽高比"
        ///   去贴合可用区域：能整张塞进去就整张塞，绝不裁切。
        ///   - 可用高度 = 顶部到对话框上沿（决定最大尺寸，立绘不许把字压得看不见）
        ///   - 可用宽度 = 屏幕宽度的 92%（留一点边，免得顶到窗口边缘）
        ///   - 先按高度撑满，超宽了再按宽度反算
        ///   - 最终位置 = 水平居中 + 底边贴屏幕下沿（原因见下面 Rect 处的注释）
        /// </summary>
        private void DrawPortrait(Rect inRect)
        {
            float aspect = (float)portraitTex.width / (float)portraitTex.height;

            // 可用区域：上沿留 2% 空隙防贴边，下沿到对话框上沿
            float areaTop = inRect.y + inRect.height * 0.02f;
            float areaBottom = inRect.yMax - DIALOG_BOTTOM_GAP - DIALOG_HEIGHT;
            float availH = areaBottom - areaTop;
            float availW = inRect.width * 0.92f;

            if (availH <= 0f || availW <= 0f)
            {
                return;
            }

            // 等比贴合：先假定高度撑满，宽度不够再按宽度反算
            float h = availH;
            float w = h * aspect;
            if (w > availW)
            {
                w = availW;
                h = w / aspect;
            }

            // 水平居中。
            //
            // 底边落在哪：屏幕最下沿，不是对话框上沿。
            // 对话框是半透明的（DrawDialogBox 里 0.82 黑），立绘如果停在框上沿，
            // 玩家一眼就能看出"人在框上被切了一刀、框后面什么都没有"。
            // 贴到屏幕底边之后身体是伸到画面外的，断口落在画面外；
            // 中间那段被对话框压着，透过去看到的是她自己的裙摆，正好。
            //
            // 注意高度仍然是"按对话框上沿封顶"算的 —— 只挪位置不放大，
            // 否则 16:9 横构图会被撑到接近满屏，看着像一张 CG 而不是立绘。
            Rect portraitRect = new Rect(
                inRect.center.x - w * 0.5f,
                inRect.yMax - h,
                w, h);

            GUI.color = Color.white;
            GUI.DrawTexture(portraitRect, portraitTex, ScaleMode.ScaleToFit);
        }

        /// <summary>对话框：半透明黑底 + 描边 + 说话人 + 正文</summary>
        private void DrawDialogBox(Rect rect)
        {
            // 半透明黑底（0.82 的不透明度，既看得清字又能透出一点背景）
            Widgets.DrawBoxSolid(rect, new Color(0f, 0f, 0f, 0.82f));

            // 细边框，让框子有"面板"的感觉
            Widgets.DrawBoxSolidWithOutline(
                new Rect(rect.x, rect.y, rect.width, 2f),
                new Color(0.45f, 0.62f, 0.85f, 0.9f),
                new Color(0f, 0f, 0f, 0f));

            // ── 说话人名字 ──
            // 【2026-11-01 修】这里原来直接用 node.speaker，导致 JSON 里写 "speaker": "{女主}"
            // 时，界面上就原样显示 {女主} 三个字 + 花括号。
            // 名字和正文一样要走 StoryVars.Resolve 做占位符替换。
            float nameHeight = 0f;
            if (!string.IsNullOrEmpty(node.speaker))
            {
                nameHeight = 34f;
                Rect nameRect = new Rect(rect.x + 26f, rect.y + 12f, rect.width - 52f, nameHeight);

                // 用稍亮的蓝色，和 RimWorld 的信件标题配色接近
                Color oldColor = GUI.color;
                GUI.color = new Color(0.78f, 0.87f, 1f);
                Text.Font = GameFont.Medium;
                Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.Label(nameRect, (string)StoryVars.Resolve(node.speaker));
                Text.Anchor = TextAnchor.UpperLeft;
                GUI.color = oldColor;
            }

            // ── 正文（打字机）──
            // 用 resolvedText（占位符已替换）而不是 node.text（原文带花括号）
            string fullText = resolvedText ?? "";
            int shown = Mathf.Clamp(Mathf.FloorToInt(revealed), 0, fullText.Length);
            string displayText = fullText.Substring(0, shown);

            Rect textRect = new Rect(
                rect.x + 26f,
                rect.y + 12f + nameHeight,
                rect.width - 52f,
                rect.height - 24f - nameHeight);

            Text.Font = GameFont.Medium;
            Text.Anchor = TextAnchor.UpperLeft;
            // 注意：Widgets.Label 有两个重载 (Rect,string) 和 (Rect,TaggedString)，
            // 直接传 string 变量会产生 CS0121 歧义，所以这里显式转成 string。
            Widgets.Label(textRect, (string)displayText);

            // 文字全部显示完后，右下角给个继续提示
            if (shown >= fullText.Length)
            {
                bool hasChoices = node.choices != null && node.choices.Count > 0;

                // 只有"没有选项"的节点才提示点击继续（有选项时玩家点按钮就行）
                if (!hasChoices)
                {
                    Text.Font = GameFont.Tiny;
                    Color oldColor = GUI.color;
                    GUI.color = new Color(0.7f, 0.7f, 0.7f);
                    Text.Anchor = TextAnchor.LowerRight;
                    // 注意：.Translate() 返回的是 TaggedString 类型，不能和 string 用三元运算符
                    // 混着写（会报 CS0121 重载歧义），所以这里单独用字符串接住再传。
                    string hint = "RimWalkers_ClickToContinue".Translate();
                    Widgets.Label(new Rect(rect.xMax - 260f, rect.yMax - 28f, 240f, 22f), hint);
                    Text.Anchor = TextAnchor.UpperLeft;
                    GUI.color = oldColor;
                }
            }
        }

        /// <summary>选项按钮：在对话框上方居中竖排</summary>
        private void DrawChoices(Rect dialogRect)
        {
            // 文字还没打完就先不显示选项（防止玩家跳过打字机）
            string fullText = resolvedText ?? "";
            if (revealed < fullText.Length) return;

            float btnW = 460f;
            float btnH = 44f;
            float gap = 10f;
            int count = node.choices.Count;

            float totalH = count * btnH + (count - 1) * gap;
            float startY = dialogRect.y - 24f - totalH;
            float startX = dialogRect.center.x - btnW * 0.5f;

            for (int i = 0; i < count; i++)
            {
                StoryChoice choice = node.choices[i];
                if (choice == null) continue;

                Rect btnRect = new Rect(startX, startY + i * (btnH + gap), btnW, btnH);

                // 选项文字也要替换占位符（比如 "让{女主}跟上来"）
                string choiceText = StoryVars.Resolve(choice.text);
                if (string.IsNullOrEmpty(choiceText)) choiceText = "...";

                // ButtonText 返回 true 表示这一帧被点了
                if (Widgets.ButtonText(btnRect, (string)choiceText))
                {
                    // ★ 先把选了什么记进回顾，再跳 —— 顺序反了会因为换节点
                    //   重置 resolvedText 而记错内容。
                    RecordChoice(choice);
                    GoToNode(choice.next);
                    return;
                }
            }
        }

        /// <summary>没有选项时，点屏幕任意处继续</summary>
        private void HandleClickToAdvance(Rect inRect)
        {
            Event e = Event.current;
            if (e == null) return;
            if (e.type != EventType.MouseDown && e.type != EventType.KeyDown) return;

            // 鼠标左键或空格/回车都能推进
            bool mouse = e.type == EventType.MouseDown && e.button == 0;
            bool key = e.type == EventType.KeyDown
                       && (e.keyCode == KeyCode.Space
                           || e.keyCode == KeyCode.Return
                           || e.keyCode == KeyCode.KeypadEnter);
            if (!mouse && !key) return;

            string fullText = resolvedText ?? "";

            // 文字还没打完 → 第一次点击先把字全部显示出来
            if (revealed < fullText.Length)
            {
                revealed = fullText.Length;
                e.Use(); // 吃掉这次点击，避免同一次点击又推进到下一句
                return;
            }

            // 文字打完了 → 推进
            e.Use();
            GoToNode(node.next);
        }

        /// <summary>
        /// 右下角的小提示。
        /// 【注意】真正的那行「点击任意处继续」文字是在 DrawDialogBox 里画的
        /// （因为它要贴着对话框右下角定位）。这个方法目前只做一件事：
        /// 在对话框之外、屏幕最右下角留一个很淡的版本号/提示，
        /// 方便截图反馈时确认 mod 版本。留空也不会出错。
        /// </summary>
        private void DrawContinueHint(Rect inRect)
        {
            // 右上角常驻一行按键说明（2026-12-11 新增）。
            // 玩家第一次进 galgame 不会知道有回顾和跳过，藏起来等于没做。
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.UpperRight;
            Color old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.5f);
            string hint = "RimWalkers_HistoryHint".Translate();
            Widgets.Label(new Rect(inRect.xMax - 420f, inRect.y + 12f, 400f, 22f), hint);
            GUI.color = old;
            Text.Anchor = TextAnchor.UpperLeft;
        }

        /// <summary>
        /// 黑屏渐变遮罩。alpha 从 1 降到 0，实现"从黑屏里透出 galgame 界面"。
        /// 这是用户明确要求的效果。
        /// </summary>
        private void DrawFade(Rect inRect)
        {
            float elapsed = UnityEngine.Time.realtimeSinceStartup - openTime;
            if (elapsed >= FADE_DURATION) return; // 渐变结束，不用再画

            float t = Mathf.Clamp01(elapsed / FADE_DURATION);
            float alpha = 1f - t; // 1 = 全黑，0 = 完全透明

            Widgets.DrawBoxSolid(inRect, new Color(0f, 0f, 0f, alpha));
        }

        /// <summary>剧本或节点加载失败时的兜底画面 —— 不要让玩家看到黑屏不知道怎么回事</summary>
        private void DrawErrorScreen(Rect inRect)
        {
            Text.Font = GameFont.Medium;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(inRect,
                "RimWalkers_NodeMissing".Translate() + "\n\n" + (currentNodeId ?? "(null)"));
            Text.Anchor = TextAnchor.UpperLeft;

            // 给一个关闭按钮，不然玩家会被困在这里
            Rect btnRect = new Rect(inRect.center.x - 100f, inRect.yMax - 140f, 200f, 40f);
            if (Widgets.ButtonText(btnRect, "RimWalkers_Close".Translate()))
            {
                Close();
            }
        }

        // ── 取数据的小工具 ─────────────────────────────────────────────

        /// <summary>从当前游戏拿到剧情进度组件</summary>
        private static StoryProgress GetProgress()
        {
            if (Current.Game == null) return null;
            return Current.Game.GetComponent<StoryProgress>();
        }

        /// <summary>拿到剧本数据</summary>
        private static StoryData GetStory()
        {
            StoryProgress progress = GetProgress();
            if (progress == null) return null;
            return progress.Story;
        }
    }
}
