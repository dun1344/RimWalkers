using System;
using UnityEngine;
using Verse;
using Verse.Sound;
using RimWorld;

namespace MiliraStory.Story
{
    /// <summary>
    /// ═══════════════════════════════════════════════════════════════
    ///  女主「折跃入场」的实时演出（cutscene）
    /// ═══════════════════════════════════════════════════════════════
    ///
    /// 【这个文件是干什么的】
    ///   游戏本身没有"过场动画"这种东西。但我们想要的效果是一个连续镜头：
    ///
    ///     ① 镜头从玩家当前视野平滑飞到地图上的一块空地
    ///     ② 那里炸开一团折跃特效 + 震屏 + 一声巨响
    ///     ③ 塞琳带着伤出现在那里
    ///     ④ 镜头停住两秒，让玩家看清她
    ///     ⑤ 然后才弹出「天降之物」那封信
    ///
    ///   这一整套就是"实时演算"：不是播视频，是游戏世界里真的在动。
    ///
    /// 【核心手法：每帧喂一个插值点】
    ///   官方唯一给的镜头跳转 API 是
    ///       Find.CameraDriver.JumpToCurrentMapLoc(位置)
    ///   它的本意是"镜头瞬间跳到某处"（点小地图用的）。
    ///   我们每帧只喂一个"比上一帧多挪一点点"的位置，
    ///   连起来看就是平滑推移 —— 相当于把它当逐帧遥控器用。
    ///
    /// 【为什么不直接写 镜头位置】
    ///   1.7 里 CameraDriver 的 rootPos / rootSize 两个字段不是 public，
    ///   外部代码写 Find.CameraDriver.rootPos 会直接编译报错
    ///   CS1061「未包含 rootPos 的定义」。这一条是实测确认过的，
    ///   不要试图改回去。
    ///
    /// 【为什么演出期间必须让游戏跑起来】
    ///   小人的倒地、动作、动画在游戏暂停时全是静止的，演出来就是一张
    ///   不动的画。而我们弹信封 / galgame 界面时游戏是暂停的（那才是正常
    ///   的阅读节奏）。所以：演出开始前把时间流速设成 Normal，演完再设回
    ///   Paused 然后弹信。
    ///
    /// 【这些状态为什么不进存档】
    ///   演出总共就几秒钟，中途存档 / 读档最多重演一次，没有任何损失。
    ///   反过来说，如果真把"演到第几帧"写进存档，读档时还要它原样恢复，
    ///   在旧存档上反而更容易炸。所以这里全部用 static 字段（纯内存），
    ///   读档后 Update() 一旦发现地图对不上就立刻 Cancel 掉。
    ///
    /// 【怎么调效果】
    ///   所有"多久""多大""多远"都集中在下面「可调参数」那一块，
    ///   想让运镜慢一点就改 PAN_SECONDS，想让她待久一点就改 HOLD_SECONDS。
    /// </summary>
    public static class StoryCutscene
    {
        // ═══════════════════════════════════════════════════════════
        //  可调参数 —— 想改演出节奏只改这里
        // ═══════════════════════════════════════════════════════════

        /// <summary>镜头从当前视野飞到空地需要多久（秒）。调大 = 运镜更慢更悠长。</summary>
        private const float PAN_SECONDS = 1.6f;

        /// <summary>到达瞬间那一"炸"持续多久（秒）。这期间撒特效、震屏、生成女主。</summary>
        private const float ARRIVE_SECONDS = 0.45f;

        /// <summary>到达之后镜头停住多久（秒），留给玩家看清楚她。</summary>
        private const float HOLD_SECONDS = 2.0f;

        /// <summary>
        /// 镜头推近到的尺寸。数字越小 = 画面越近（看得越清楚）。
        /// 原版默认是 34 左右；22 属于"能看清一个人的上半身"。
        /// </summary>
        private const float CAMERA_ZOOM = 22f;

        /// <summary>找空地时，从多远开始往外搜（格）。</summary>
        private const int SEARCH_MIN_RADIUS = 8;

        /// <summary>找空地时，最多搜到多远（格）。</summary>
        private const int SEARCH_MAX_RADIUS = 26;

        /// <summary>每次放大搜索半径的步长。</summary>
        private const int SEARCH_RADIUS_STEP = 6;

        /// <summary>
        /// 到达时要撒的折跃特效（米莉拉本体自带的 FleckDef）。
        ///
        /// 【这些名字从哪来的】米莉拉本体（工坊 3256974620）里有个自带的
        /// 任务「Milira_FallenAngel_Drop」，任务描述写的就是
        /// "A severely injured Milira has warped nearby"（一个重伤的米莉拉
        /// 折跃到了附近）—— 跟我们要演的东西一模一样，所以直接借用它那套
        /// 折跃美术资源，观感和官方一致。
        ///   定义位置：Defs/EffectDefs/Fleck_Visual.xml
        ///
        /// 【找不到怎么办】如果玩家没装/没启用米莉拉，这些 Def 就不存在。
        /// 下面 PlayArrivalEffects 里会逐个 GetNamedSilentFail 查，
        /// 查不到就跳过 —— 演出退化成"只有震屏和音效"，但绝不会崩。
        /// </summary>
        private static readonly string[] ARRIVAL_FLECK_DEFS = new string[]
        {
            "Milira_DropPodDistortion",       // 折跃扭曲（淡黄色，向外扩散消失）
            "Milira_DropPodAirPuff",          // 落地气浪
            "Milira_DropPodLightAnimatedA",   // 光柱
        };

        /// <summary>
        /// 到达时的音效（米莉拉本体的"出现/震动"音）。
        /// 定义位置：Defs/SoundDefs/Milira_Sounds.xml 里的 Milira_Emergence_Quake。
        /// 找不到就不播，不影响演出。
        /// </summary>
        private const string ARRIVAL_SOUND_DEF = "Milira_Emergence_Quake";

        /// <summary>震屏力度。数字越大抖得越狠（参考：原版手雷爆炸约 0.3）。</summary>
        private const float SHAKE_STRENGTH = 1.2f;

        /// <summary>震屏持续帧数（60 帧 ≈ 1 秒）。</summary>
        private const int SHAKE_TICKS = 30;

        // ═══════════════════════════════════════════════════════════
        //  运行时状态（不进存档，纯内存）
        // ═══════════════════════════════════════════════════════════

        /// <summary>演出当前处在哪一段。Idle = 没在演。</summary>
        private enum Phase
        {
            Idle,     // 没在演
            Pan,      // ① 镜头平移中
            Arrive,   // ② 到达爆点：特效 / 震屏 / 生成女主
            Hold,     // ③ 停住让玩家看
        }

        private static Phase phase = Phase.Idle;

        /// <summary>当前这段是从哪个真实秒数开始的（用 realtimeSinceStartup，暂停也走）。</summary>
        private static float phaseStartSeconds;

        /// <summary>这次演出发生在哪张地图上。用来在 Update 里检测"玩家读档了"。</summary>
        private static Map map;

        /// <summary>女主要在哪一格登场。</summary>
        private static IntVec3 stageCell = IntVec3.Invalid;

        /// <summary>镜头起点（演出开始那一刻的镜头位置）。</summary>
        private static Vector3 camStart;

        /// <summary>镜头终点（stageCell 转成世界坐标）。</summary>
        private static Vector3 camTarget;

        /// <summary>生成出来的女主（留着备用；演完其实就交给 StoryProgress 管了）。</summary>
        private static Pawn spawnedHeroine;

        /// <summary>演完之后要执行的回调（= 弹出那封信）。</summary>
        private static Action onFinished;

        /// <summary>这一段里特效是否已经撒过了（防止 Arrive 阶段每帧都撒一遍）。</summary>
        private static bool effectsPlayed;

        // ═══════════════════════════════════════════════════════════
        //  对外接口
        // ═══════════════════════════════════════════════════════════

        /// <summary>现在是不是正在演。注意 Update() 才是推进器，这个只是查询。</summary>
        public static bool Running
        {
            get { return phase != Phase.Idle; }
        }

        /// <summary>
        /// 尝试开始演出。
        ///
        /// 【返回值】
        ///   true  = 演出已经开跑了。调用方**必须先别弹信**，
        ///           等 onFinished 回调里再弹（回调会在演出走完时被调用）。
        ///   false = 没演（已经在演了 / 没有地图 / 找不到合适的空地 /
        ///           镜头系统还没准备好）。调用方直接按老流程弹信即可。
        ///
        /// 【为什么失败要能安全返回 false】
        ///   这段演出是"锦上添花"。任何一环出问题都必须安静地退回原来的
        ///   弹信流程，绝不能因为演不出来就让女主永远不出现（那才是死档）。
        /// </summary>
        public static bool TryStart(StoryMilestone milestone, Action finishedCallback)
        {
            // 已经在演了 → 不重入。正常情况下不会走到这里，
            // 因为 TriggerMilestone 每局只会对同一个里程碑触发一次。
            if (phase != Phase.Idle) return false;

            if (Current.Game == null) return false;
            if (Find.CameraDriver == null) return false;
            if (Find.TickManager == null) return false;

            Map m = Find.AnyPlayerHomeMap;
            if (m == null) return false;

            // 镜头起点 = 玩家此刻正在看的那个点。
            // MapPosition 是"视野中心所在的地图格子"。
            Vector3 start = Find.CameraDriver.MapPosition.ToVector3Shifted();

            // 挑一块适合当舞台的空地：以镜头中心为圆心往外搜。
            IntVec3 stage;
            if (!TryFindOpenCell(m, Find.CameraDriver.MapPosition, out stage))
            {
                // 找不到空地（比如整个地图都被建筑盖满了）→ 不演，退回弹信
                Log.Message("[MiliraStory] 折跃演出：附近找不到合适的空地，跳过演出直接弹信。");
                return false;
            }

            // ── 初始化状态 ──
            map = m;
            stageCell = stage;
            camStart = start;
            camTarget = stage.ToVector3Shifted();
            onFinished = finishedCallback;
            spawnedHeroine = null;
            effectsPlayed = false;

            // ── 让游戏跑起来 ──
            // 【为什么必须设 Normal】见文件头注释：暂停时小人是静止的，
            // 演出来会像一张不动的画。这里不读玩家原来的速度直接设 Normal，
            // 因为开局那一刻必然是暂停的，没有"原来的速度"可保留。
            Find.TickManager.CurTimeSpeed = TimeSpeed.Normal;

            // ── 镜头推近一点，看得清人 ──
            // 用 try 包住：万一这版 API 行为有变，也不能让演出崩掉整个流程。
            try
            {
                Find.CameraDriver.SetRootSize(CAMERA_ZOOM);
            }
            catch (Exception e)
            {
                Log.Warning("[MiliraStory] 折跃演出：设置镜头缩放失败（不影响演出）：" + e.Message);
            }

            EnterPhase(Phase.Pan);

            if (Prefs.DevMode)
            {
                Log.Message("[MiliraStory] 折跃演出开始：镜头 "
                    + camStart + " → " + camTarget
                    + "（里程碑 " + (milestone != null ? milestone.id : "?") + "）");
            }

            return true;
        }

        /// <summary>
        /// 推进演出。**必须每帧调用**（放在 StoryProgress.GameComponentUpdate 里）。
        ///
        /// 【返回值】true = 演出仍在进行，调用方应当立刻 return，
        /// 不要再去做"检查里程碑"之类会插入别的内容的动作 —— 否则会出现
        /// 镜头还在飞、信就弹出来了的重叠。
        /// </summary>
        public static bool Update()
        {
            if (phase == Phase.Idle) return false;

            // ── 安全检查：环境变了就中止 ──
            // 读档 / 换地图 / 退回主菜单，都可能让之前存下来的 map 失效。
            // 这种情况下静默放弃演出即可：里程碑此刻还没被标记成"已触发"，
            // 所以下一帧它会被重新检测到，重新演一次（或者直接弹信）。
            if (Current.Game == null || Find.CameraDriver == null || Find.TickManager == null
                || map == null || map != Find.AnyPlayerHomeMap)
            {
                Abort();
                return false;
            }

            // 用真实时间计时：这样即使玩家在演出中点了暂停，
            // 演出也能继续走完，不会卡死在一个阶段上。
            float now = UnityEngine.Time.realtimeSinceStartup;
            float elapsed = now - phaseStartSeconds;

            switch (phase)
            {
                // ────────────────────────────────────────────────────
                //  ① 镜头平移
                // ────────────────────────────────────────────────────
                case Phase.Pan:
                {
                    float t = Mathf.Clamp01(elapsed / PAN_SECONDS);

                    // SmoothStep 的缓动：开头慢 → 中间快 → 结尾慢。
                    // 比线性插值像"镜头运动"，线性会显得很机械。
                    float smooth = Mathf.SmoothStep(0f, 1f, t);

                    Vector3 pos = Vector3.Lerp(camStart, camTarget, smooth);

                    // ★ 核心就这一句：每帧把镜头挪到插值出来的那个点。
                    //   连续几十帧下来就是一段平滑的镜头运动。
                    Find.CameraDriver.JumpToCurrentMapLoc(pos);

                    // 飞到 75% 的时候先把折跃前兆撒出来（像"空间在裂开"），
                    // 让玩家有个心理准备，比到了才炸更有戏。
                    if (t > 0.75f && !effectsPlayed)
                    {
                        PlayDistortionOnly();
                        effectsPlayed = true;
                    }

                    if (t >= 1f)
                    {
                        // ★★ 关键修复（2026-11-03）★★
                        //   原来这里只调 EnterPhase(Arrive)，把"撒特效 / 震屏 /
                        //   生成女主"放在 Arrive 阶段里用 `elapsed < 0.0001f`
                        //   做"仅首帧"判断。结果那个条件永远不成立：
                        //   EnterPhase 把起点设成"现在"，而下一次 Update()
                        //   是**一帧之后**才跑的，那时 elapsed 已经是 0.016，
                        //   不可能小于 0.0001。
                        //   后果：镜头照常飞（那段是无条件每帧跑的），但落地
                        //   那一炸和女主生成全被跳过，直到弹信、玩家点「继续」
                        //   才在男主身边生成她。
                        //   现在改为：镜头一到终点，就地立刻干完这一炸。
                        PlayArrivalEffects();
                        SpawnHeroineAtStage();

                        EnterPhase(Phase.Arrive);
                    }
                    return true;
                }

                // ────────────────────────────────────────────────────
                //  ② 到达后的一小段余韵（特效已在上一段触发过了）
                // ────────────────────────────────────────────────────
                case Phase.Arrive:
                {
                    // 这里只是"让镜头在她身上多待半秒"的过渡段，
                    // 不再需要任何首帧判断（那个写法害过一次，见上面 Pan 段的注释）。
                    if (elapsed >= ARRIVE_SECONDS)
                    {
                        EnterPhase(Phase.Hold);
                    }
                    return true;
                }

                // ────────────────────────────────────────────────────
                //  ③ 停住，让玩家看清她
                // ────────────────────────────────────────────────────
                case Phase.Hold:
                {
                    // 万一她有轻微位移（被推开、倒地滑了一点），
                    // 让镜头跟住她，别让主角跑出画面。
                    FollowHeroine();

                    if (elapsed >= HOLD_SECONDS)
                    {
                        Finish();
                        return false;
                    }
                    return true;
                }
            }

            // 理论上走不到这里
            Abort();
            return false;
        }

        /// <summary>
        /// 强行中止演出（不执行回调）。用于读档、换图这类"环境已经变了"的情况。
        /// </summary>
        public static void Abort()
        {
            if (phase == Phase.Idle) return;

            if (Prefs.DevMode)
            {
                Log.Message("[MiliraStory] 折跃演出被中止（环境变化）。");
            }

            phase = Phase.Idle;
            map = null;
            stageCell = IntVec3.Invalid;
            onFinished = null;
            spawnedHeroine = null;
            effectsPlayed = false;

            // 中止时也要把游戏恢复成暂停：我们开场把它设成了 Normal，
            // 如果不还回去，玩家会看到游戏在自己跑。
            if (Find.TickManager != null)
            {
                Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            }
        }

        // ═══════════════════════════════════════════════════════════
        //  内部实现
        // ═══════════════════════════════════════════════════════════

        /// <summary>切换到下一个阶段，并把计时起点重置为"现在"。</summary>
        private static void EnterPhase(Phase next)
        {
            phase = next;
            phaseStartSeconds = UnityEngine.Time.realtimeSinceStartup;
        }

        /// <summary>
        /// 演出正常走完。恢复暂停 → 执行回调（弹出那封信）→ 清空状态。
        ///
        /// 【顺序很重要】必须先把游戏设回暂停再弹信。
        /// 信弹出时游戏还在 Normal 的话，玩家会看到信封浮在画面中间、
        /// 底下的世界却还在动，很怪。
        /// </summary>
        private static void Finish()
        {
            if (Find.TickManager != null)
            {
                Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            }

            // 先把回调取出来再清状态：万一回调里抛异常，
            // 至少我们自己的状态已经清干净了，不会卡在"永远在演"。
            Action callback = onFinished;

            phase = Phase.Idle;
            map = null;
            stageCell = IntVec3.Invalid;
            onFinished = null;
            spawnedHeroine = null;
            effectsPlayed = false;

            if (callback != null)
            {
                try
                {
                    callback();
                }
                catch (Exception e)
                {
                    Log.Error("[MiliraStory] 折跃演出结束时执行回调（弹信）抛异常：" + e);
                }
            }
        }

        /// <summary>
        /// 在舞台上生成女主。
        ///
        /// 【为什么走 StoryProgress.SpawnHeroineAt 而不是直接调 CharacterSpawner】
        ///   StoryProgress 里那个 heroine 字段是"女主是谁"的唯一记录：
        ///   文本里的 {女主} 占位符、剧情条件判断全靠它。
        ///   如果这里绕过它直接生成，塞琳会真的站在地图上，
        ///   但剧情系统一直以为"女主还没出现"，之后所有以她为对象的
        ///   台词都会退化成"她"。所以必须经由 SpawnHeroineAt 注册一遍。
        ///
        /// 【为什么生成失败不停演出】
        ///   演出照常走完，然后弹信。信的「继续」按钮会再调一次
        ///   SpawnHeroineOnce —— 那是最后的保底。
        /// </summary>
        private static void SpawnHeroineAtStage()
        {
            if (map == null || !stageCell.IsValid) return;
            if (Current.Game == null) return;

            try
            {
                StoryProgress progress = Current.Game.GetComponent<StoryProgress>();
                if (progress == null)
                {
                    Log.Warning("[MiliraStory] 折跃演出：找不到 StoryProgress 组件，"
                              + "改为直接生成（{女主} 占位符可能会退化成「她」）。");
                    spawnedHeroine = CharacterSpawner.SpawnHeroine(map, stageCell);
                }
                else
                {
                    spawnedHeroine = progress.SpawnHeroineAt(stageCell);
                }
            }
            catch (Exception e)
            {
                Log.Error("[MiliraStory] 折跃演出：生成女主时抛异常：" + e);
                spawnedHeroine = null;
            }

            if (spawnedHeroine == null)
            {
                Log.Warning("[MiliraStory] 折跃演出：女主没能在舞台上生成，"
                          + "稍后点「继续」时会再尝试一次。");
            }
        }

        /// <summary>
        /// Hold 阶段让镜头跟着她。她要是被撞开了一点，画面不会把她丢掉。
        /// 只在她真的动了（超过半格）时才动镜头，避免每帧微调造成的抖动。
        /// </summary>
        private static void FollowHeroine()
        {
            if (spawnedHeroine == null || !spawnedHeroine.Spawned) return;

            Vector3 want = spawnedHeroine.Position.ToVector3Shifted();
            if (Vector3.Distance(want, camTarget) > 0.5f)
            {
                camTarget = want;
                Find.CameraDriver.JumpToCurrentMapLoc(camTarget);
            }
        }

        /// <summary>
        /// 折跃前兆：只撒一团扭曲，不震屏不响。
        ///（镜头还在飞的时候用，相当于"远处开始不对劲了"）
        /// </summary>
        private static void PlayDistortionOnly()
        {
            if (map == null || !stageCell.IsValid) return;

            FleckDef def = DefDatabase<FleckDef>.GetNamedSilentFail("Milira_DropPodDistortion");
            if (def != null)
            {
                FleckMaker.Static(stageCell, map, def, 1.2f);
            }
        }

        /// <summary>
        /// 到达爆点：折跃特效 + 震屏 + 音效。
        /// 每一样都可能因为"玩家没装米莉拉"而缺失，所以全部单独判空。
        /// </summary>
        private static void PlayArrivalEffects()
        {
            if (map == null || !stageCell.IsValid) return;

            if (Prefs.DevMode)
            {
                Log.Message("[MiliraStory] 折跃演出：到达爆点，开始撒特效 / 震屏 / 播音效"
                          + "（舞台格 " + stageCell + "）");
            }

            // ── 特效 ──
            for (int i = 0; i < ARRIVAL_FLECK_DEFS.Length; i++)
            {
                FleckDef def = DefDatabase<FleckDef>.GetNamedSilentFail(ARRIVAL_FLECK_DEFS[i]);
                if (def == null)
                {
                    if (Prefs.DevMode)
                    {
                        Log.Message("[MiliraStory] 折跃演出：找不到 FleckDef '"
                                  + ARRIVAL_FLECK_DEFS[i] + "'，跳过这一个特效。");
                    }
                    continue;
                }

                FleckMaker.Static(stageCell, map, def, 1.6f);
            }

            // 额外补几团尘土：让"落地"这件事有重量感。
            // ThrowDustPuff 是原版自带的，不依赖任何 mod。
            try
            {
                FleckMaker.ThrowDustPuff(stageCell.ToVector3Shifted(), map, 2.5f);
            }
            catch (Exception)
            {
                // 纯装饰，失败就算了，不值得刷日志
            }

            // ── 震屏 ──
            try
            {
                Find.CameraDriver.shaker.DoShake(SHAKE_STRENGTH, SHAKE_TICKS);
            }
            catch (Exception e)
            {
                Log.Warning("[MiliraStory] 折跃演出：震屏失败（不影响演出）：" + e.Message);
            }

            // ── 音效 ──
            // 注意：SoundDef 的 PlayOneShot 是扩展方法，定义在 Verse.Sound 命名空间里，
            // 所以本文件顶部必须有 using Verse.Sound; 否则编译报
            // CS1061「SoundDef 未包含 PlayOneShot 的定义」。
            SoundDef sound = DefDatabase<SoundDef>.GetNamedSilentFail(ARRIVAL_SOUND_DEF);
            if (sound != null)
            {
                try
                {
                    sound.PlayOneShot(new TargetInfo(stageCell, map, false));
                }
                catch (Exception e)
                {
                    Log.Warning("[MiliraStory] 折跃演出：播放音效失败：：" + e.Message);
                }
            }
        }

        /// <summary>
        /// 以 origin 为圆心，一圈一圈往外找一块适合当舞台的空地。
        ///
        /// 【什么样的格子算"空地"】
        ///   · 在地图范围内
        ///   · 人能站上去（Standable：不是墙、不是水、不是坑）
        ///   · 头顶没有屋顶（Roofed = false，否则像是"在屋里折跃"）
        ///   · 没有建筑（edificeGrid 为空）
        ///   · 离地图边缘至少 4 格（不然镜头推过去会露出黑边）
        /// </summary>
        private static bool TryFindOpenCell(Map m, IntVec3 origin, out IntVec3 result)
        {
            result = IntVec3.Invalid;

            for (int radius = SEARCH_MIN_RADIUS; radius <= SEARCH_MAX_RADIUS; radius += SEARCH_RADIUS_STEP)
            {
                // 用 lambda 把 m 带进谓词里。
                // （CellFinder 的 validator 只接受 IntVec3 一个参数，拿不到 map）
                Map captured = m;
                IntVec3 found;
                bool ok = CellFinder.TryFindRandomCellNear(
                    origin, m, radius,
                    delegate(IntVec3 c) { return IsGoodStageCell(captured, c); },
                    out found);

                if (ok)
                {
                    result = found;
                    return true;
                }
            }

            return false;
        }

        /// <summary>判断某一格适不适合当折跃演出的舞台。规则见 TryFindOpenCell 的注释。</summary>
        private static bool IsGoodStageCell(Map m, IntVec3 c)
        {
            if (m == null) return false;
            if (!c.InBounds(m)) return false;
            if (!c.Standable(m)) return false;
            if (m.roofGrid.Roofed(c)) return false;
            if (m.edificeGrid[c] != null) return false;

            // 离地图边缘留出余量，免得镜头推到边上露出黑边
            if (c.x < 4 || c.z < 4) return false;
            if (c.x > m.Size.x - 5 || c.z > m.Size.z - 5) return false;

            return true;
        }
    }
}
