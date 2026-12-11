// ═══════════════════════════════════════════════════════════════════════
//  StoryLetter.cs — 带「继续 / 推迟」两个按钮的信件
// ───────────────────────────────────────────────────────────────────────
//  【这个类是干什么的】
//  用户要求：「根据游戏内达成的里程弹出信封，点开信封后有两个选项，
//  推迟和继续，点推迟游戏继续，但弹窗一直存在，后续可以接着点开，
//  点继续后再弹出 galgame 界面」。
//
//  · 信封的**画风完全不变** —— 因为我们继承 RimWorld 自己的 ChoiceLetter，
//    外观（颜色、闪烁、音效、信纸背景）全部由 LetterDef 控制，
//    和官方"有人想加入""勒索要求"这些信一模一样。
//  · 「推迟」直接复用原生的 base.Option_Postpone —— 它的语义恰好就是
//    "关掉这封信但留在信栈里，以后还能点开"，不用自己实现。
//  · 「继续」是我们自己的按钮：暂停游戏 + 黑屏渐变 + 打开 galgame 窗口。
//
//  【为什么必须继承 ChoiceLetter 而不是直接开窗口？】
//  因为用户要的是"信封"—— 信件是 RimWorld 的存档级对象，会出现在右侧信栈里，
//  读档后还在。如果直接开窗口，读档就丢了，达不到"弹窗一直存在"。
//
//  【给接手的人】
//  · 改按钮文字 → 见 Choices 里的 "继续" / 用原生 deferred
//  · 改点「继续」后的行为 → 见 OnContinue()
//  · 这个类的 letterClass 在 Defs/LetterDefs/RimWalkers_Letter.xml 里指定。
//    **改类名必须同步改那个 XML**，否则信件的按钮会消失（退回成默认的"关闭"）。
// ═══════════════════════════════════════════════════════════════════════

using System.Collections.Generic;
using Verse;
using RimWorld;

namespace RimWalkers.Story
{
    /// <summary>
    /// 剧情信件。信栈里显示的样子与官方信件完全一致，
    /// 点开后底部有两个按钮：「继续」和「推迟」。
    /// </summary>
    public class StoryLetter : ChoiceLetter
    {
        // ── 存档字段 ───────────────────────────────────────────────────
        // 这些字段会随信件一起写进存档。也就是说：玩家退出游戏再读档，
        // 这封信还在信栈里，点开还能接着走剧情。

        /// <summary>这封信对应哪个里程碑（用来清 pending 标记）</summary>
        public string milestoneId = "";

        /// <summary>点「继续」后要进入的剧情节点 id</summary>
        public string storyNodeId = "";

        /// <summary>
        /// 点「继续」时要顺便执行的动作（来自 JSON 的 action 字段）。
        /// 例如 "spawnHeroine" = 在剧情开始时让女主出场并加入殖民地。
        /// 空字符串 = 只放剧情，不生成任何东西。
        /// </summary>
        public string actionId = "";

        // ── 初始化 ─────────────────────────────────────────────────────

        /// <summary>
        /// 把里程碑的信息灌进这封信。
        /// 由 StoryProgress.TriggerMilestone() 调用。
        /// </summary>
        public void Setup(StoryMilestone milestone)
        {
            if (milestone == null) return;
            milestoneId = milestone.id ?? "";
            storyNodeId = milestone.node ?? "";
            actionId = milestone.action ?? "";
        }

        // ── 按钮 ───────────────────────────────────────────────────────

        /// <summary>
        /// 信件被点开时，底部显示哪些按钮。
        /// RimWorld 会遍历这个列表自动排版。
        /// </summary>
        public override IEnumerable<DiaOption> Choices
        {
            get
            {
                // 如果信件已经被归档（玩家把信拖进历史记录里了），
                // 就只给一个"关闭"按钮 —— 这是官方所有 ChoiceLetter 的惯例。
                if (base.ArchivedOnly)
                {
                    yield return base.Option_Close;
                    yield break;
                }

                // 旧档缺包时保留待处理信件，防止点继续后错误地结算动作和进度。
                StoryProgress progress = Current.Game == null ? null : Current.Game.GetComponent<StoryProgress>();
                if (progress == null || progress.Story == null || progress.IsPreviewActive)
                {
                    yield return base.Option_Postpone;
                    yield break;
                }

                // ── 按钮一：继续 ──
                DiaOption cont = new DiaOption("RimWalkers_Continue".Translate());
                cont.action = delegate
                {
                    OnContinue();
                };
                // resolveTree = true 表示"选完这个就把信件从信栈里移除"。
                // 因为我们要跳到 galgame 界面，这封信的使命就结束了。
                cont.resolveTree = true;
                yield return cont;

                // ── 按钮二：推迟 ──
                // 直接用原生实现：点完后信件退出当前显示，但仍留在右侧信栈，
                // 玩家随时可以再点开。这正是用户要的「推迟」语义。
                yield return base.Option_Postpone;
            }
        }

        /// <summary>
        /// 玩家点了「继续」。按用户要求：
        ///   ① 暂停游戏
        ///   ② 画面渐变（黑屏 → galgame 界面）
        ///   ③ 打开 galgame 窗口
        /// </summary>
        private void OnContinue()
        {
            // ① 暂停游戏。
            //    【重要】这里**故意不写** Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            //    原因：CurTimeSpeed 是玩家的真实设置，直接写进去之后窗口关闭了也
            //    恢复不了 —— 玩家会以为游戏卡死，得手动去点正常速度。
            //    正确的做法是交给窗口的 forcePause：Window 在被加入 WindowStack
            //    期间自动让游戏暂停，关掉时自动把速度还给玩家。
            //    效果与"点继续后暂停游戏"完全一致，但不会留下副作用。

            // 通知进度组件：这封信玩家已经处理了，可以允许弹下一封了
            StoryProgress progress = Current.Game != null
                ? Current.Game.GetComponent<StoryProgress>()
                : null;
            if (progress != null)
            {
                progress.ClearLetterPending(milestoneId);

                // ★ 执行里程碑声明的动作（例如"让女主出场"）。
                //   放在 SetNode 之前：先把人放进世界，剧情文本里 {女主} 才有名字可念。
                RunAction(progress);

                // 把剧情指针推到这一章
                if (!string.IsNullOrEmpty(storyNodeId))
                {
                    progress.SetNode(storyNodeId);
                }
            }

            // ★★★ 把信从右侧信栈里摘掉。
            //   【为什么必须手动摘】DiaOption.resolveTree = true 只负责关掉"信件详情
            //   对话框"，它**不会**替我们调用 LetterStack.RemoveLetter —— 原生那个
            //   「关闭」按钮是自己显式 RemoveLetter 的。少了这一行，玩家点「继续」
            //   进剧情、剧情演完回到游戏，右侧信封还亮在那儿，再点开又能重看一遍。
            //   （2026-12-11 用户报的 bug："信封剧情结束后信封不会自动消失"）
            if (Find.LetterStack != null)
            {
                Find.LetterStack.RemoveLetter(this);
            }

            // ②③ 打开带黑屏渐变的 galgame 窗口。
            // 窗口内部自己管渐变：先渐黑（透出下面的游戏画面），
            // 全黑后绘制剧情内容，再渐亮显出 galgame 界面。
            Find.WindowStack.Add(new RimWalkers.UI.Window_Galgame(storyNodeId));
        }

        /// <summary>
        /// 执行里程碑在 JSON 里声明的 action。
        ///
        /// 【设计意图】剧情"该发生什么事"写在 JSON 里，不写死在代码里。
        /// 这样以后加新的一幕（比如"女主受伤""敌人来袭"）不用改 C#、不用重编译。
        ///
        /// 目前支持：
        ///   "spawnHeroine" → 生成女主塞琳，固定外观 + 固定装备，直接加入殖民地
        ///   空 / 不认识的字符串 → 什么都不做（不认识会打日志提醒，不会崩）
        /// </summary>
        private void RunAction(StoryProgress progress)
        {
            if (string.IsNullOrEmpty(actionId)) return;

            switch (actionId)
            {
                case "spawnHeroine":
                    progress.SpawnHeroineOnce();
                    break;

                default:
                    Log.Warning("[RimWalkers] 未知的里程碑动作 '" + actionId
                                + "'，这一条被跳过。可用动作：spawnHeroine");
                    break;
            }
        }

        // ── 两个必须 override 的成员 ───────────────────────────────────

        /// <summary>
        /// 这封信能不能出现在信栈里。
        /// 直接返回 true —— 剧情信永远该显示。
        /// （基类会根据"是否有选项"等条件判断，我们不需要那么复杂）
        /// </summary>
        public override bool CanShowInLetterStack
        {
            get { return true; }
        }

        /// <summary>
        /// 存档 / 读档。把自定义字段存进去，这样读档后信还在、点开还能接上剧情。
        /// 【给接手的人】加字段时照抄下面两行，第三个参数是旧存档的默认值。
        /// </summary>
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref milestoneId, "msMilestoneId", "");
            Scribe_Values.Look(ref storyNodeId, "msStoryNodeId", "");
            Scribe_Values.Look(ref actionId, "msActionId", "");
        }
    }
}
