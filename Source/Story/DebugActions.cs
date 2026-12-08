// ═══════════════════════════════════════════════════════════════════════
//  DebugActions.cs — 开发者只读剧情预览入口（2026-11-11 用户批准的小补丁）
// ───────────────────────────────────────────────────────────────────────
//  【这是干什么的】
//  用户急着测试、不想等 7/14/20 天的正式触发门槛。开 DevMode 后，在
//  原版调试菜单里直接选一个节点（前传/相遇/四幕/三结局），立即用同一个
//  galgame 界面预览，跳过日期与章节前置限制。
//
//  【只读隔离 —— 这是本补丁的核心约束】
//  预览全程不写任何正式进度：
//    · 不写 currentNode / visitedNodes（Window_Galgame 预览模式跳过 SetNode）
//    · 不结算好感（跳过 StoryOpinion.ApplyNodeOpinion）
//    · 不触发里程碑 / 前传完成记录 / 正式信封（不走 StoryLetter.OnContinue）
//    · 不生成女主（不走 StoryCutscene.TryStart）
//    · 关闭时不触发 onFinished 正式收尾回调
//  预览期间 StoryProgress 主循环被临时阻塞，防止实时时钟抢播；退出即恢复，
//  不永久改任何存档旗标。
//
//  【怎么用】
//  开发者模式 → 调试菜单（Debug actions）→ "MiliraStory" 分类 → 选一条。
//  窗口左上角有黄色角标提示只读预览，按 ESC 或演到结尾关闭。
//
//  【给接手的人】
//  入口标签里带节点 id，方便对号入座。想加新入口，照着复制一个方法、
//  改节点 id 和标签即可，不要动 PreviewNode 的隔离逻辑。
// ═══════════════════════════════════════════════════════════════════════

using Verse;
using RimWorld;
using LudeonTK;
using MiliraStory.UI;

namespace MiliraStory.Story
{
    /// <summary>
    /// 只读预览入口。全部走 <see cref="Window_Galgame(string, bool)"/> 的
    /// preview=true 路径，保证不污染正式进度。
    /// </summary>
    public static class DebugActions
    {
        // ── 前传 ───────────────────────────────────────────────────────

        [DebugAction("MiliraStory", "预览：前传 pro_01",
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void PreviewPrologue()
        {
            PreviewNode("pro_01");
        }

        // ── 相遇 ───────────────────────────────────────────────────────

        [DebugAction("MiliraStory", "预览：相遇 meet_1",
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void PreviewMeet()
        {
            PreviewNode("meet_1");
        }

        // ── 四幕 ───────────────────────────────────────────────────────

        [DebugAction("MiliraStory", "预览：第一幕 act1_01",
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void PreviewAct1()
        {
            PreviewNode("act1_01");
        }

        [DebugAction("MiliraStory", "预览：第二幕 act2_01",
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void PreviewAct2()
        {
            PreviewNode("act2_01");
        }

        [DebugAction("MiliraStory", "预览：第三幕 act3_01",
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void PreviewAct3()
        {
            PreviewNode("act3_01");
        }

        [DebugAction("MiliraStory", "预览：第四幕 act4_01",
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void PreviewAct4()
        {
            PreviewNode("act4_01");
        }

        // ── 三结局 ─────────────────────────────────────────────────────

        [DebugAction("MiliraStory", "预览：坏结局① 男主死 be1_start",
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void PreviewBadEnd1()
        {
            PreviewNode("be1_start");
        }

        [DebugAction("MiliraStory", "预览：坏结局② 女主死 be2_start",
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void PreviewBadEnd2()
        {
            PreviewNode("be2_start");
        }

        [DebugAction("MiliraStory", "预览：好结局 ge_start",
            allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void PreviewGoodEnd()
        {
            PreviewNode("ge_start");
        }

        // ── 公共实现 ───────────────────────────────────────────────────

        /// <summary>
        /// 打开指定节点的只读预览窗口。做全套状态检查，全部通过才开窗，
        /// 失败给一条友好提示而不是抛异常。
        /// </summary>
        private static void PreviewNode(string nodeId)
        {
            // ① 开发者模式检查（调试菜单本身只在 DevMode 下可见，这里再兜一层）
            if (!Prefs.DevMode)
            {
                Messages.Message("[MiliraStory] 预览仅在开发者模式下可用。", MessageTypeDefOf.RejectInput, false);
                return;
            }

            // ② 游戏状态检查：必须在游戏进行中
            if (Current.ProgramState != ProgramState.Playing)
            {
                Messages.Message("[MiliraStory] 预览需要游戏进行中（开新档后在地图里）。", MessageTypeDefOf.RejectInput, false);
                return;
            }

            StoryProgress progress = Current.Game == null ? null
                : Current.Game.GetComponent<StoryProgress>();
            if (progress == null)
            {
                Messages.Message("[MiliraStory] 找不到剧情进度组件，预览取消。", MessageTypeDefOf.RejectInput, false);
                return;
            }

            // ③ 已有剧情窗口 / 折跃演出 / 过渡弹窗播放时禁止叠开
            if (Find.WindowStack.IsOpen(typeof(Window_Galgame)))
            {
                Messages.Message("[MiliraStory] 已有剧情窗口打开，请先关闭再预览。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (StoryCutscene.Running)
            {
                Messages.Message("[MiliraStory] 折跃演出正在播放，请等它结束再预览。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            // 过渡弹窗是原版 Dialog_MessageBox，不是 galgame 窗口；单独查它，
            // 只拒绝、不关闭、不清除它，让它继续走自己的正式流程。
            if (progress.IsPreCutsceneDialogOpen)
            {
                Messages.Message("[MiliraStory] 过渡弹窗正在显示，请先完成它再预览。", MessageTypeDefOf.RejectInput, false);
                return;
            }

            // ④ 节点存在检查（用只读访问，避免 Story 属性写 storyId 存档字段）
            StoryData story = progress.StoryReadOnly;
            if (story == null || story.nodes == null || !story.nodes.ContainsKey(nodeId))
            {
                Messages.Message("[MiliraStory] 找不到剧情节点 " + nodeId + "，预览取消。",
                    MessageTypeDefOf.RejectInput, false);
                return;
            }

            // ⑤ 进入预览：先阻塞主循环的自动剧情，再开窗。
            //   开窗失败必须回滚 previewActive，否则预览标记会永久卡住正式剧情。
            progress.BeginPreview();
            Window_Galgame win = null;
            try
            {
                win = new Window_Galgame(nodeId, true);
                Find.WindowStack.Add(win);
            }
            catch (System.Exception e)
            {
                Log.Error("[MiliraStory] 打开预览窗口失败，已回滚预览标记：" + e);
                // 移除可能已插入失败窗口的引用（TryRemove 容忍 null/不在栈里）
                if (win != null)
                {
                    Find.WindowStack.TryRemove(win, true);
                }
                progress.EndPreview();
                Messages.Message("[MiliraStory] 预览打开失败，请查看日志。", MessageTypeDefOf.RejectInput, false);
            }
        }
    }
}
