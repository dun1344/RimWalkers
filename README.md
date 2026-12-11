# 边缘行迹 RimWalkers

> RimWorld 1.7 的**剧情框架 + 剧本系列**。
> 框架只负责「播放」，故事写成剧本包；加剧本不用改 C#、不用重编译。

---

## 这是什么

边缘行迹不是一个「讲完一个故事就结束」的 mod，而是**一系列故事的载体**。

- **框架本体**：galgame 式固定剧情播放器 —— 信件触发 → 黑屏渐变 → 立绘 / 打字机 / 分支选项 → 实时运镜过场 → 好感度接管
- **剧本包**：每个故事一个目录 `Story/packs/<id>/`，两份文件说清一切
  - `pack.json` ── 元信息：剧本 id、名字、对应哪个开局、**需要哪些 mod / 种族**
  - `story.json` ── 全部台词、分支、演出参数、好感节点
- **选剧本**：每个剧本自带一个「新殖民地 → 选择剧本」条目（ScenarioDef），玩家开局选一段，一个存档专心玩一个故事

**定位一句话**：让玩家在 RimWorld 里，和自己喜欢的创意工坊种族谈一场恋爱 —— 不限作者。
框架本身不绑任何种族；「这个剧本要米莉拉」是由剧本包自己声明的依赖。

### 已上桌的剧本

| 剧本 | 需要的种族 | 原作 |
| --- | --- | --- |
| **天降之物** | 米莉拉（Milira Race） | neta 同名番剧《天降之物》 |

### 在路上

- 更多作者的种族 × 更多剧本
- 框架层继续往 RimWorld 的玩法里咬：关系、派系、事件、殖民地经营，让剧情不只是「看完就走」

---

## 依赖

| 依赖 | 谁需要 | 说明 |
| --- | --- | --- |
| RimWorld **1.7** | 必需 | Waylith 引擎（.NET 10） |
| [Harmony](steam://url/CommunityFilePage/2009463077) | 必需 | 修「选人界面按随机会改掉固定背景」，以及接管好感 |
| [Milira Race](steam://url/CommunityFilePage/3256974620) | 只有「天降之物」需要 | 写在 `pack.json` 的 `requiredMods` 里，属剧本级依赖 |

加载顺序：**Harmony → Humanoid Alien Races → Milira Race → 本 mod**
（`About.xml` 里用 `forceLoadAfter` 写好了，一般不用手动调。没装 Milira 框架照样能加载，只是「天降之物」跑不起来。）

---

## 安装与开局

1. 把整个 `RimWalkers` 文件夹放进 `RimWorld/Mods/`（或订阅创意工坊版本）
2. 在 mod 列表里启用
3. **新建殖民地 → 选择剧本 → 「天降之物」**
4. 旧存档可以直接进：老的单剧本进度会在加载时自动迁移到新结构（见下）

### 界面操作

| 操作 | 效果 |
|---|---|
| 鼠标左键 / 空格 / 回车 | 文字没打完时先补全这一句；打完后进入下一句 |
| 按住 **Ctrl** | 快进，自动往下跳（遇到有选项的分歧点会停下，不会替你做决定） |
| **Esc** | 跳过本段剧情（会弹二次确认；跳到本段结束或下一个分歧点为止） |
| **H** / **Tab** / 鼠标滚轮上滚 | 打开对话回顾，往前翻已播过的台词和自己选过的选项 |

> 跳过和快进都会正常走剧情进度、记访问节点、结算好感，所以不会让存档状态前后矛盾。

---

## 改剧情（不需要编译）

```text
Story/packs/tianjiang/pack.json    剧本元信息（id / 名称 / 开局 / 需要的 mod 与种族）
Story/packs/tianjiang/story.json   全部剧情、分支、台词、演出参数
```

- 字段说明见 [Story/README.txt](Story/README.txt)
- 改完先自查（跳转断链、枚举写错、贴图缺失、占位符拼错、id 重复都能查出来）：

```bash
python tools/check_story.py                          # 遍历 Story/packs/ 校验全部剧本包
python tools/check_story.py --path Story/packs/tianjiang/story.json   # 只查一份
python tools/check_story.py --strict                 # 警告也算失败
```

> 系统里的 `python` 若是微软商店的假别名，请换成真实解释器路径。

---

## 加一个新剧本

1. 复制 `Story/packs/tianjiang/` 为 `Story/packs/<你的 id>/`
2. 改 `pack.json`：`id` 一旦发布**不能改**（它是存档里的键）、`name`、`scenarioDefName`
3. 写 `story.json`
4. 在 `Defs/Scenarios/` 加一个 ScenarioDef，把 `defName` 填回 `pack.json` 的 `scenarioDefName`
5. `python tools/check_story.py` 自查

**不需要碰 C#**。只有想加「新的机制」（新条件类型、新动作）时才动代码。

---

## 存档兼容

存档结构已升级到 `saveVersion = 2`：

```text
saveVersion   当前格式版本
currentPackId 这个存档正在玩哪部剧本
packs         每个剧本各一份进度（互不干扰）
```

老存档（只有 `storyId` / `currentNode` / 里程碑，没有 `packs`）加载时会自动迁移：
把旧进度整个装进 `packs[旧 storyId]`，`currentPackId` 同步指向它，旧字段之后**只读不写回**。
迁移是幂等的，重复读档不会二次搬迁，也不会覆盖新数据。

---

## 自行编译

改了 `Source/**/*.cs` 才需要编译。本项目用 `csc.exe` 直接编，**不走 `dotnet build`** ——
MSBuild 的 Csc 任务在受限环境里经常被拦（`MSB3883 拒绝访问`），脚本头部写了为什么这么绕。

```bash
# 需要：一个 .NET SDK（8/9/10 都行，只为拿它自带的 csc.exe）
bash tools/build.sh            # 产物 -> _build/out/RimWalkers.dll
bash tools/build.sh --deploy   # 顺便拷进本 mod 的 Assemblies/
```

路径探测不到的机器上，用环境变量指定：

```bash
RIMWORLD_DIR="D:/Games/RimWorld" \
HARMONY="D:/Games/RimWorld/Mods/Harmony/1.7/Assemblies/0Harmony.dll" \
bash tools/build.sh
```

---

## 目录结构

```text
About/          mod 元数据、依赖、加载顺序
Defs/           剧本入口(Scenarios) / 角色模板 / 背景 / 信件 / 记忆
Languages/      简中 + 英文字符串
Patches/        关掉会抢镜头的原版事件
Source/         C# 源码（剧情解释器本体）
Story/
  packs/        剧本包（一剧一目录）
  Story_Milira.json  旧路径回退（兼容用，别再往里写东西）
Textures/       贴图（缺图不会崩，只是黑屏 / 没立绘）
  Story/          剧情贴图：背景 / CG / 立绘 + 表情差分
docs/           设计文档：架构、文案、美术、版本管理、进度备忘
tools/          构建 / 校验 / 美术清单脚本
_build/         编译中间产物（已 gitignore）
```

---

## 开发进度

| 能力 | 状态 |
| --- | --- |
| 多剧本包读取（一剧一目录，注册表扫描） | ✅ |
| 存档按剧本分桶 + 旧存档自动迁移 | ✅ |
| 种族依赖降为剧本级（框架不绑 Milira） | ✅ |
| 校验器遍历全部剧本包 + 校验 pack.json | ✅ |
| 开局选剧本（靠 ScenarioDef） | ✅ |
| 立绘表情差分（一句一个表情，缺图回退底图） | ✅ 框架 + 36 节点已标注 |
| 美术需求清单自动生成 | ✅ |
| 缺 `requiredMods` 时置灰并提示 | 🚧 只解析、未接入 UI |
| 第二个剧本 | 🚧 |
| 美术资源（背景 / CG / 立绘 / 差分，共 23 张） | 🚧 一张都还没有 |

详细设计与断点见 [docs/多剧本架构方案.md](docs/多剧本架构方案.md)、[docs/进度备忘.md](docs/进度备忘.md)。

---

## 许可

本项目采用 **[CC BY-NC-SA 4.0](LICENSE)**（署名 — 非商业性使用 — 相同方式共享）。

用大白话说：

- ✅ 随便玩、随便改、随便改完再发
- ✅ 想接手继续做？欢迎，只要标注来源、并且同样用非商业协议
- ❌ 不许拿去卖钱，也不许塞进付费整合包 / Patreon 独占内容

## 致谢

- 米莉拉种族、世界观与设定：**Ancot** 及 Milira Race 团队
- Harmony：[pardeike](https://github.com/pardeike/Harmony)
- 场景 / 演出参考了 RimWorld 原版的信件与过场写法
