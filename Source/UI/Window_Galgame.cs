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
using MiliraStory.Story;

namespace MiliraStory.UI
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
        /// 注意：这里必须写全名 Verse.UI —— 因为本文件自己就在 MiliraStory.UI
        /// 命名空间里，直接写 UI 会被解析成 MiliraStory.UI，编译器会报
        /// "命名空间 MiliraStory.UI 中不存在 screenWidth"。这是很常见的坑。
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
                Log.Warning("[MiliraStory] 找不到剧情节点 '" + currentNodeId + "'");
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
                    Log.Error("[MiliraStory] galgame 窗口的播完回调出错：" + ex);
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
                    Log.Message("[MiliraStory] 背景图缺失（不影响运行）：" + node.background);
                }
            }

            if (!string.IsNullOrEmpty(node.portrait))
            {
                portraitTex = ContentFinder<Texture2D>.Get(node.portrait, false);
                if (portraitTex == null && !warnedPaths.Contains("pf:" + node.portrait))
                {
                    warnedPaths.Add("pf:" + node.portrait);
                    Log.Message("[MiliraStory] 立绘缺失（不影响运行）：" + node.portrait);
                }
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
            if (node.choices != null && node.choices.Count > 0)
            {
                DrawChoices(dialogRect);
            }
            else
            {
                // 没有选项 → 点任意处继续
                HandleClickToAdvance(inRect);
                DrawContinueHint(inRect);
            }

            // ⑥ 最后画黑屏渐变遮罩 —— 必须画在最上层才能盖住一切
            DrawFade(inRect);

            // ⑦ 预览模式角标（画在最上层，黑屏渐变时也可见）
            if (isPreview)
            {
                DrawPreviewBadge(inRect);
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
                "[MiliraStory 预览] 只读测试，不写进度/好感 · ESC 退出");
            GUI.color = old;
            Text.Anchor = TextAnchor.UpperLeft;
        }

        /// <summary>立绘绘制：等比缩放，贴右侧，底部对齐</summary>
        private void DrawPortrait(Rect inRect)
        {
            float maxH = inRect.height * 0.78f;
            float aspect = (float)portraitTex.width / (float)portraitTex.height;
            float h = maxH;
            float w = h * aspect;

            // 太宽的话按宽度反算
            float maxW = inRect.width * 0.45f;
            if (w > maxW)
            {
                w = maxW;
                h = w / aspect;
            }

            // 水平居中偏右，底部贴着对话框顶部
            Rect portraitRect = new Rect(
                inRect.center.x - w * 0.25f,
                inRect.yMax - DIALOG_BOTTOM_GAP - DIALOG_HEIGHT * 0.72f - h + DIALOG_HEIGHT * 0.72f - 20f,
                w, h);

            // 上面的算式不好读，这里说明：让立绘底部落在对话框上沿附近
            portraitRect.y = inRect.yMax - DIALOG_BOTTOM_GAP - DIALOG_HEIGHT - h + 60f;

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
                    string hint = "MiliraStory_ClickToContinue".Translate();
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
            // 目前故意留空 —— 提示文字已在对话框内绘制。
            // 如果你想在屏幕右下角加别的东西（比如"F5 快存"），在这里画。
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
                "MiliraStory_NodeMissing".Translate() + "\n\n" + (currentNodeId ?? "(null)"));
            Text.Anchor = TextAnchor.UpperLeft;

            // 给一个关闭按钮，不然玩家会被困在这里
            Rect btnRect = new Rect(inRect.center.x - 100f, inRect.yMax - 140f, 200f, 40f);
            if (Widgets.ButtonText(btnRect, "MiliraStory_Close".Translate()))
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
