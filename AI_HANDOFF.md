# 给 AI 协作者的交接说明（AI_HANDOFF）

> 写于 2026-12-10。这份文档是写给**下一个接手这个仓库的 AI**（网页端 GPT、别的 agent、未来的我自己）看的。
> 目标：让你在不问原作者的情况下，5 分钟内搞清「这是什么、做到哪了、什么不能动、下一步做什么」。
>
> 仓库：<https://github.com/dun1344/RimWalkers>　默认分支：`rimworld`

---

## 0. 一分钟版本

- **这是 RimWorld 1.7 的剧情 mod**，包名 `RimWalkers.Framework`，中文名「边缘行迹」。
- **它不是「一个故事」，而是「一系列故事的载体」**：框架负责播放，故事写在 JSON 剧本包里。
- 当前只上线一部剧本：**《天降之物》**，种族是米莉拉（Milira Race），neta 同名番剧。
- 长期定位：**让玩家在 RimWorld 里和自己喜欢的创意工坊种族谈恋爱**（不限作者），并在 RimWorld 的底层框架上拓展玩法。
- 代码完成度：多剧本读取 ✅ / 存档按剧本分桶 + 旧档迁移 ✅ / 种族依赖降为剧本级 ✅。
  本分支已修改缺前置的选择页提示和运行时拦截，等待编译与实机验证。第二个剧本和美术资源仍待完成。

---

## 1. 原作者想要什么（这是他亲口定的，别自作主张改）

1. 一个 mod 里装多个剧本，玩家**在新建殖民地时选一段**玩一段，进度互不干扰。
2. **中途不能换剧本**。换剧本 = 新开殖民地。
3. 后续 mod 更新，**老玩家靠旧存档无缝衔接**，不要求开新档。
4. **加剧本不用改 C#、不用重新编译**——写 JSON 就行。只有加「新机制」才动代码。
5. 种族依赖是**剧本级**的：框架不绑米莉拉，哪部剧本要哪个种族由剧本包声明。
6. 他不懂代码，需求是一句一句口述的。**能做的就做，做不了要直接说**，不要反复试导致浪费他的时间。
7. 注释和文档写详细中文——是写给「下一次打开这个文件的人」看的。

---

## 2. 架构地图

```text
Assets 层（全在 mod 目录，无需编译）
  About/About.xml              包名、依赖、加载顺序（Harmony 硬依赖；种族不硬绑）
  Defs/Scenarios/              剧本入口：每个剧本一个 ScenarioDef
  Defs/PawnKindDefs/           男主/女主生成模板（女主挂在 Milira_PawnBase 下）
  Defs/BackstoryDefs/          童年/成年背景 + 技能加成
  Defs/LetterDefs/ThoughtDefs/ 自定义信件、剧情好感记忆
  Patches/                     关掉会抢镜头的原版事件
  Story/packs/<id>/            剧本包（见下）
  Textures/Story/              背景 / CG / 立绘 + 表情差分（目前全缺；缺图只黑屏不崩）

代码层（Source/，约 9000 行）
  Story/StoryData.cs           节点/里程碑/条件的数据模型 + JSON 解析入口
  Story/MiniJson.cs            自研极简 JSON 解析器（零依赖）
  Story/StoryPack.cs           剧本包元数据（pack.json）
  Story/StoryPackRegistry.cs   扫 Story/packs/*/pack.json，去重排序，坏包跳过
  Story/StoryLoader.cs         已绑定按 currentPackId；新局查 ScenarioDef；旧单文件仅限兼容模式
  Story/StoryProgress.cs       ★ GameComponent：每 0.5 秒检查里程碑；存档结构在这里
  Story/StoryLetter.cs         信封的「继续 / 推迟」
  Story/StoryCutscene.cs       折跃入场演出（运镜 + 特效 + 生成）
  Story/StoryVars.cs           占位符替换（{主角} / {女主} / …）
  Story/StoryPortrait.cs       立绘 + 表情差分：路径拼接、缺图回退、日志去重
  Story/StoryOpinion.cs        好感度接管
  Story/CharacterSpawner.cs    ★ 女主生成与「外观钉死」（反射改 HAR 的 addonVariants）
  Story/StoryHarmony.cs        Harmony 入口
  Story/Patch_*.cs             好感度、选人界面、随机外观的补丁
  UI/Window_Galgame.cs         ★ galgame 窗口：背景 / 立绘 / 打字机 / 选项
```

### 剧本包

```text
Story/packs/tianjiang/
  pack.json      id / name / scenarioDefName / story / requiredMods / requiredRaces / author / version
  story.json     全部台词、分支、演出参数（= 旧 Story_Milira.json）
```

- `id` 是**存档里的键**，发布后不可改。
- `scenarioDefName` 必须与 `Defs/Scenarios/` 里某个 ScenarioDef 的 `defName` 一致——玩家在「选择剧本」里选的就是它。
- `Story/Story_Milira.json` 仍在，仅作旧路径回退，**不要再往里写新内容**。

### 贴图与表情差分

节点里三个字段：`background` / `portrait` / `expression`。

```text
background  "Story/bg_tianjiang_night"     → Textures/Story/bg_tianjiang_night.png
portrait    "Story/heroine_sailin"         → Textures/Story/heroine_sailin.png        （= normal）
portrait +  expression "smile"             → Textures/Story/heroine_sailin_smile.png
```

- **底图即 `normal`**：不写 `expression` 就读底图。所以差分是**纯增量**，一部剧本可以一张差分都没有也能跑。
- 回退链：差分缺 → 底图（日志一行，不报错）；底图缺 → 不画人（日志一行）。
- 合法表情词在 `Source/Story/StoryPortrait.cs` 的 `KNOWN_EXPRESSIONS`（12 个），
  与 `tools/check_story.py` 里的同名集合**必须逐字一致**，加新表情两边一起改。
- 命名全小写 `a-z0-9_`（与 `Textures/` 下物品贴图的 PascalCase 规矩**不同**），
  因为表情词要参与路径拼接。
- 哪张图缺、缺几张，**别手数**：`python tools/art_checklist.py` 生成 `docs/美术需求清单.md`。
- 尺寸：背景/CG 1920×1080；立绘底图按**实际宽高比整张显示**，横构图（如 1672×941）和竖构图（1080×1440）都支持，
  短边 ≥ 720；**差分必须与底图同尺寸同构图**（`check_story.py` 会比尺寸并警告）。
- 立绘布局（`Window_Galgame.DrawPortrait`）：尺寸按"屏幕顶部到对话框上沿、宽度 92%"等比贴合（封顶，不放大）；
  位置是**水平居中 + 底边贴屏幕下沿**。改这个函数时注意两点：
  ① 不要把宽度写死成小比例，横构图会被缩成一小块；
  ② 不要改回"底边贴对话框上沿"—— 对话框是半透明的，贴在框上沿会露出一条"人在这里被切断"的硬边。

### 播放器的操作层（2026-12-11 新增）

`Source/UI/Window_Galgame.cs` 里除了"点击继续"，还挂着四个玩家向的功能，改这个文件时别把它们弄丢：

| 功能 | 落点 | 要点 |
|---|---|---|
| **Ctrl 快进** | `UpdateFastForward(dt)`，由 `WindowUpdate` 每帧调 | 用 `Input.GetKey(LeftControl/RightControl)`；**有 options 的节点必须停**，不能替玩家做决定；两句间隔 `FAST_FORWARD_DELAY=0.05f` |
| **Esc 跳过** | `HandleHotkeys()` → `confirmSkipOpen` → `SkipScene()` | 本窗口 `layer=WindowLayer.Super`，**原版 `Dialog_MessageBox` 会被压住看不见**，所以确认框必须自绘（`DrawConfirmSkip`）。跳过要逐节点 `GoToNode`，不能直接跳到终点——否则会漏掉 `SetNode`/`StoryOpinion`/里程碑副作用 |
| **对话回顾** | `RecordHistory` / `RecordChoice` / `DrawHistoryPanel` | 记在内存（`List<HistoryEntry>`，上限 `MAX_HISTORY=300`），**不进存档**；`ResolveCurrentNode` 里用 `lastHistoryNodeId` 去重 |
| **按键说明常驻** | `DrawContinueHint` → `RimWalkers_HistoryHint` | 右上角一行灰色小字，有选项时也显示 |

- **热键不能用 `OnCancelKeyPressed`**：正式剧情 `closeOnCancel=false`，`WindowStack` 不会把 Esc 转进来，只能每帧自己读 `Input.GetKeyDown`。
- **两个面板打开时必须掐掉别的输入**：`historyOpen` / `confirmSkipOpen` 期间不画选项、不接受点击推进、不快进。
- `Widgets.BeginScrollView` 在本工程的引用里是 `void (Rect, ref Vector2, Rect)` —— **不要写 `historyScroll = Widgets.BeginScrollView(...)`**，会 CS0029。

---

## 3. 存档结构（v2）与迁移

```text
StoryProgress
├─ saveVersion      int     当前 2
├─ currentPackId    string  这个存档在玩哪部
├─ packs            List<PackProgress>   每部剧本一份，互不干扰
├─ prologue* / preCutscene* / mainCharacter / heroine
```

- v1 旧字段（`storyId` / `currentNode` / 里程碑 / `visitedNodes` / `lastCheckTick` / `opinionAppliedNodes`）
  **只在 `LoadSaveMode.LoadingVars` 读，绝不写回**。
- `MigrateFromV1()`：`packs` 为空且旧字段有内容 → 建桶 `packs[旧 storyId]`（空则 `tianjiang`），写 `saveVersion=2`。**幂等**。
- 已被真实旧档核对：`天降之物.rws` 里 `storyId=tianjiang`、`currentNode=pro_49`、里程碑 `m_meteor`。

### 三条铁律

1. **已经发过 v2 存档后，存档结构不能再改**（只能加字段 + 写迁移）。
2. 迁移逻辑必须幂等，且不得覆盖已有 `packs` 数据。
3. `PackProgress` 必须 `public`（`LookMode.Deep` 靠反射造对象）；同类成员别叫 `Current`（会遮蔽 RimWorld 的静态类 `Current`）。

---

## 4. 构建与验证

```bash
# 编译（本机 bash 不在 PATH 时要写全路径）
bash tools/build.sh            # -> _build/out/RimWalkers.dll
bash tools/build.sh --deploy   # 顺便拷进 Assemblies/

# 剧情校验：遍历 Story/packs/ 下所有剧本包
python tools/check_story.py
python tools/check_story.py --path Story/packs/tianjiang/story.json
python tools/check_story.py --strict     # 警告也算失败

# 美术贴图需求：从 JSON 反推要画哪些图，写 docs/美术需求清单.md
python tools/art_checklist.py            # 加 --missing 只列还没画的路径
```

> 本机可用的解释器在 `E:\pytools\Python312\python.exe`（**不在 PATH**）；
> PATH 里的 `python.exe` 是微软商店假别名。当前校验：1 个剧本包，0 错误 / 20 警告（缺图 + 终点节点，均已知）。

- 本机没有可用的 `dotnet build`：MSBuild 的 Csc 任务会被环境拦（`MSB3883 拒绝访问`），
  构建脚本直接调 SDK 自带的 `csc.exe`。**不要「帮它换回 dotnet build」**。
- 改 C# → 必须重编译 + **重启整个游戏**；只改 XML/JSON → 不用编译，但也要重启（Defs/剧本只在启动时读一次）。
- 运行时日志：`%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log`，
  本项目日志前缀 `[RimWalkers]`。

---

## 5. 待办（按优先级）

1. **实机验证旧存档迁移**（只有原作者能进游戏）：旧档进得去、剧情停在 `pro_49`、里程碑不重弹；
   存档一次后组件块应出现 `saveVersion` / `currentPackId` / `packs`，旧字段消失。
2. **验证缺前置拦截**：见下方第 8 节，尤其检查 1.7 选择页补丁。
3. **第二个剧本落地**：用真实新剧本跑一遍，暴露「只想了米莉拉」的假设（贴图路径、角色生成、种族 Def）。
4. **美术资源**：共 23 张 —— 背景 6 + CG 6 + 女主立绘底图 1 + 表情差分 10。
   清单见 `docs/美术需求清单.md`（由 `tools/art_checklist.py` 从 JSON 反推生成，别手改）。
   交付优先级：底图（能玩）→ 背景（场景复用最高）→ 差分（能看）→ CG（一次性演出）。
5. 剧情密度不均衡：前传 49 节点、相遇 7、救援分歧 4、四幕主线 51、结局线 23；**继续写 JSON**。

---

## 6. 已知陷阱（都是真机踩出来的，别重蹈）

**RimWorld / 1.7 机制**

- 开局那一刻游戏暂停，`Find.TickManager.TicksGame` 不增长 → 计时用 `UnityEngine.Time.realtimeSinceStartup`。
- `Find.CameraDriver.rootPos` / `rootSize` 不是 public；平滑运镜只能每帧 `JumpToCurrentMapLoc(插值点)`。
- `CameraDriver.MapPosition` 返回 `IntVec3`；`CurrentZoom` 是枚举不是 float。
- `Verse.LoadSaveMode` 只有 `Inactive / Saving / LoadingVars / ResolvingCrossRefs / PostLoadInit`。
- HAR 靠 `AlienComp.headVariant` 选脸，改长相别动 `headType`。
- `<forcedTraits>` 只追加，不阻止随机特性；要「一个不多一个不少」只能代码里先清空再装。
- `Thought_MemorySocial.OpinionOffset` 是方法不是属性；`Pawn_RelationsTracker.pawn` 不是 public（要反射找）。
- `HediffDefOf` 里没有 `Bruise`，用 `DefDatabase<HediffDef>.GetNamedSilentFail("Bruise")`。
- `Find.WindowStack.Windows` 是 `IList<Window>`；`Vector2` 那行要写全 `Verse.UI.screenWidth`。

**工程**

- XML 注释里不能出现连续 `--`（用 `═` / `─` 画分隔线）。
- 手工 csc 下 `HashSet` 会 CS0433 二义性，一律 `List` + `Contains`。
- `StoryProgress.cs` 没 `using System;`，要写 `catch (System.Exception e)`。
- PowerShell 5.1 默认按 GBK 读文件，UTF-8 的 JSON 会显示乱码——是显示问题，不是文件坏了。

---

## 7. 协作方式（这个仓库是「人 + 多个 AI」一起写的）

- 原作者负责**方向与验收**（他不懂代码，但很懂自己要什么）。
- 代码由编码 agent 写；**剧情文案与术语由另一个文案 agent 负责**（见 `docs/文案规范.md`、`locales/术语表.md`）。
- 因此：**改 `story.json` 的正文前先确认文案负责人**，避免两人同时改同一个 JSON 打架。
- 美术规范见 `docs/美术规范.md`，CG 清单见 `Story/CG_MANIFEST.md`。
- 版本管理约定见 `docs/版本管理.md`。

---

## 8. 本轮交叉审查与实机验收（基线 54d3b79）

**状态：已审查、已合并、已实机验收（2026-12-10）。** 合并提交 `fe738ed`（`fix/story-pack-binding` → `rimworld`），
仓库内 DLL 已更新为 99840 字节（21 个源文件）。分支在合并前补了一个提交 `78296a9`：
`StoryPackRegistry.Scan` 拆成 `Scan`/`ScanCore`（整轮走完才置 `scanned`，单个坏包 catch 后跳过），
`ScenarioAvailability` 改成按 `(Scenario, Page)` 完整签名取 `BeginScenarioConfiguration`。

审查时用 IL 探针在本机游戏程序集（`Assembly-CSharp.dll`，1.7.9833.26819）上核过三件事：
`BeginScenarioConfiguration(Scenario, Page)` 是 **public static 两参数**；调用方是
`Page_SelectScenario.CanDoNext` / `Page_ScenarioEditor.CanDoNext`；`ScenarioLister.AllScenarios`
的迭代器**不调用 `CopyForEditing`**、直接 yield `ScenarioDef.scenario`，`BeginScenarioConfiguration`
里是 `Current.Game.Scenario = scen` 直接赋值 —— 所以 `ReferenceEquals(def.scenario, Find.Scenario)`
对新开局成立，**原第 197 行「需确认 1.7 新开局是否复制该对象」这条已确认：不复制。**

实机日志证据（`...\Logs\Player.log`）：新局 `剧本加载成功：天降之物（134 个节点，4 个里程碑，来源 tianjiang）`
→ 前传 `pro_01` 播放完毕；读旧档 `旧存档进度已迁移到分桶结构：剧本 'tianjiang'，当前节点 'pro_49'，已触发里程碑 1 个`
且未重播前传。

⚠️ **v2 存档不能回退到旧 DLL**：旧代码读 `storyId`，v2 档里没有 → 进度显示未开始，再存一次就真丢。
要回退旧版，先用原始存档副本。

仍待实测的项目见下面列表；已知问题（剧本编辑器副本绕过依赖拦截、已播前传的污染档不自动清理）记录在 `docs/进度备忘.md`。

- **普通开局与第二剧本**：新建原版殖民地，确保不播前传、不接管社交。另用独立 ScenarioDef 和不含 TianJiang_Hero 的最小剧本测试前传与普通里程碑。角色生成动作 `spawnHeroine` 仍是塞琳专用，第二剧本测试先不调用。选择页与游戏内均通过 Scenario 对象查找定义；1.7 新开局**不复制**该对象（已用 IL 核实）。
- **缺依赖**：分别禁用 Milira、配置不存在的 requiredRaces，确认剧本标灰、点击下一步提示具体缺项，其他开局可玩。检查 `ScenarioAvailability` 是否找到 `Page_SelectScenario.BeginScenarioConfiguration`。缺包读档应保留进度和待处理信件，仅提示一次；恢复后重新读档应可继续。
- **存档**：新局首次保存就应有 saveVersion=2。用旧档副本迁移、另存再读，检查 pro_49、m_meteor、已发信和好感不重复。v2 缺原包时不能切换到别的包。可选字段 legacySingleFile 仅用于旧单文件安装，成功读到正式包后关闭。v2 不写回 v1 字段，回退旧版请使用原始存档副本。
- **跨局与预览**：同一进程先读损坏包再读正常档，确认失败不跨局。普通开局预览后应无正式绑定。旧版普通开局如果只留空的 tianjiang 桶，不应播放前传。
- **自动化**：`python -m unittest discover -s tools` 在临时目录测试多包、重复开局、重复包 id、正文 id 缺失或不匹配、单文件模式。运行 `python tools/check_story.py` 校验正式内容。Python 测试不覆盖游戏 UI 或 Scribe。

**请不要建议**：把种族依赖改回硬依赖、把 `dotnet build` 换回来、把剧情硬编码进 C#、或改动 `pack.json` 的 `id`。
