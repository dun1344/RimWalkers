# 边缘行迹 RimWalkers

RimWorld 1.7 的 **galgame 式固定剧情框架**，为米莉拉（Milira）种族而写。

它不是一个"讲完一个故事"的 mod，而是一个**剧本解释器**：mod 本身几乎不含剧情，
剧情全部写在 `Story/Story_Milira.json` 里。换一个 JSON 就是另一个故事，
**不需要重新编译代码**。

> 设计目标是让不会写代码的人也能改剧情 —— 详见 [Story/README.txt](Story/README.txt)。

---

## 它做什么

- 开局后按里程碑推进一条固定剧情线，达成里程碑弹出**原生画风的信件**
- 点「继续」后暂停游戏，以黑屏渐变切入 galgame 界面
- 支持实时运镜（`StoryCutscene`）、分支选项、好感度/意见联动

## 依赖

| 依赖 | 说明 |
| --- | --- |
| RimWorld **1.7** | Waylith 引擎（.NET 10） |
| [Harmony](steam://url/CommunityFilePage/2009463077) | 修「选人界面按随机会把固定背景改掉」的问题，必须装 |
| [Milira Race](steam://url/CommunityFilePage/3256974620) | 米莉拉种族本体，剧情围绕它展开 |

加载顺序：**Harmony → Humanoid Alien Races → Milira Race → 本 mod**
（`About.xml` 里已经用 `forceLoadAfter` 写好，一般不用手动调。）

## 安装

1. 把整个 `RimWalkers` 文件夹放进 `RimWorld/Mods/`
   （或者订阅创意工坊版本）
2. 在 mod 列表里启用，排在 Milira Race 之后
3. 建议开新档 —— 剧情组件挂在中途加入的存档上，里程碑状态从「未开始」起算

## 改剧情（不需要编译）

```bash
Story/Story_Milira.json    # 全部剧情、分支、台词都在这里
```

- 字段说明见 [Story/README.txt](Story/README.txt)
- 改完可以用校验脚本自查（跳转是否断链、枚举是否写错、贴图路径是否存在）：

```bash
python tools/check_story.py
```

## 自行编译

改了 `Source/**/*.cs` 才需要编译。本 mod 用 `csc.exe` 直接编译，
**不走 `dotnet build`** —— Waylith 引擎不带 SDK，而且 MSBuild 的 Csc 任务
在受限环境里经常被拦（`MSB3883 拒绝访问`）。脚本头部写了为什么这么绕。

```bash
# 需要：一个 .NET SDK（8/9/10 都行，只为了拿它自带的 csc.exe）
bash tools/build.sh            # 产物 -> _build/out/RimWalkers.dll
bash tools/build.sh --deploy   # 顺便拷进本 mod 的 Assemblies/
```

路径探测不到的机器上，用环境变量指定：

```bash
RIMWORLD_DIR="D:/Games/RimWorld" \
HARMONY="D:/Games/RimWorld/Mods/Harmony/1.7/Assemblies/0Harmony.dll" \
bash tools/build.sh
```

## 目录结构

```
About/           mod 元数据
Defs/            LetterDef / ThoughtDef
Languages/       简中 + 英文字符串
Patches/         关掉会抢镜头的原版事件
Source/          C# 源码（剧情解释器本体）
Story/           剧情 JSON、设计文档、校验脚本
Textures/        贴图（缺图不会崩，只会黑屏）
tools/           构建 / 打包脚本
_build/          编译中间产物（已 gitignore）
```

## 许可

本项目采用 **[CC BY-NC-SA 4.0](LICENSE)**（署名 — 非商业性使用 — 相同方式共享）。

用大白话说：

- ✅ 随便玩、随便改、随便改完再发
- ✅ 想接手继续做？欢迎，只要标注来源、并且同样用非商业协议
- ❌ 不许拿去卖钱，也不许塞进付费整合包 / Patreon 独占内容

> 注意：CC 官方**并不推荐**把 CC 协议用在软件上（专利授权、源码形式那几块
> 拿捏得不如 MIT/GPL 精确）。这里仍然选它，是因为你唯一在意的是"禁止商用" ——
> 而 MIT、GPL、Apache 全都不禁止商用，想禁就只能用 NC 这一系。
> 对一个免费 RimWorld mod 来说，实际风险可以忽略。

## 致谢

- 米莉拉种族、世界观与设定：**Ancot** 及 Milira Race 团队
- Harmony：[pardeike](https://github.com/pardeike/Harmony)
- 场景/演出参考了 RimWorld 原版的信件与过场写法
