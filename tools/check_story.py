#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
check_story.py — 剧情 JSON 校验器

【为什么需要这个】
Story_Milira.json 里的节点是**按 id 互相引用**的（next / choices[].next /
milestone.node）。改剧情时最常见的错误就是：
  · 打错一个节点 id → 游戏里走到那里剧情静默断掉，没有报错
  · 删了一个节点，但别处还指着它 → 同上
  · 写了个不存在的 condition.type → 这个里程碑永远不触发
  · 缩进/逗号写错 → 整个 JSON 解析失败，开局就红字

这些都是**运行期才炸**的问题，编译期一点提示都没有。所以单独做一个检查器，
改完剧情跑一下，比进游戏试快得多。

【用法】
    python tools/check_story.py                 # 遍历 Story/packs/*/ 检查全部剧本
    python tools/check_story.py --path <json>   # 只检查单个 story.json（不走 pack 元数据检查）
    python tools/check_story.py --strict        # 警告也当错误（CI / 发版前用）

【默认模式检查什么】
    · pack.json 元数据：id / name / scenarioDefName / story 字段完整、id 全局唯一
    · story 文件存在
    · scenarioDefName 能对到 Defs/Scenarios/ 里的 defName（找不到说明剧本列表里选不到它）
    · 每个 pack 的 story.json 跑一遍下方全部内容检查

【退出码】
    0 = 通过（可能带警告）
    1 = 有错误
"""

import argparse
import io
import json
import os
import re
import sys

# Windows 控制台默认是 GBK，中文会变成乱码。强制 UTF-8 输出。
if hasattr(sys.stdout, "reconfigure"):
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
        sys.stderr.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

MOD_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PACKS_DIR = os.path.join(MOD_ROOT, "Story", "packs")
SCENARIOS_DIR = os.path.join(MOD_ROOT, "Defs", "Scenarios")
DEFAULT_JSON = os.path.join(MOD_ROOT, "Story", "Story_Milira.json")
TEXTURES_DIR = os.path.join(MOD_ROOT, "Textures")

# pack.json 里必填的字符串字段。id 缺失/为空会让 StoryPack.FromJson 直接作废。
PACK_REQUIRED_STR = ("id", "name", "scenarioDefName", "story")
# 允许为空的列表字段（空列表 = 无依赖，合法）
PACK_LIST_FIELDS = ("requiredMods", "requiredRaces")

# 与 StoryData.cs / MilestoneCondition.Evaluate() 保持一致。
# 加新的 condition.type 时，这里和 Evaluate() 要同时改。
VALID_CONDITION_TYPES = {
    "always", "daysPassed", "colonists", "killCount", "itemCount", "hasMiliraPawn",
}
# 与 StoryMilestone.action 的注释保持一致。空/None 也合法（=什么都不做）。
VALID_ACTIONS = {"", "spawnHeroine"}
# 与 StoryOpinion 的 ROLE_* 常量保持一致。
VALID_ROLES = {"main", "heroine"}
# 文本里认识的占位符，见 StoryVars / Window_Galgame 的替换逻辑。
VALID_PLACEHOLDERS = {"主角", "女主"}
# 推荐表情清单 —— 与 StoryPortrait.KNOWN_EXPRESSIONS 逐字对齐。
# 加新表情时两边一起改；不在清单里的词只是**警告**，不是错误（框架不限制）。
KNOWN_EXPRESSIONS = {
    "normal", "smile", "happy", "shy", "sad", "cry",
    "angry", "annoyed", "surprise", "serious", "pain", "tired",
}


class Report:
    def __init__(self):
        self.errors = []
        self.warnings = []

    def err(self, msg):
        self.errors.append(msg)

    def warn(self, msg):
        self.warnings.append(msg)

    def dump(self):
        for m in self.errors:
            print("ERROR  " + m)
        for m in self.warnings:
            print("WARN   " + m)
        n_e, n_w = len(self.errors), len(self.warnings)
        print()
        if n_e == 0 and n_w == 0:
            print("OK — 没有发现任何问题。")
        else:
            print("合计：%d 个错误，%d 个警告。" % (n_e, n_w))
        return 0 if n_e == 0 else 1


def load(path, rep):
    """读 JSON，返回 dict 或 None。"""
    if not os.path.isfile(path):
        rep.err("文件不存在：%s" % path)
        return None
    raw = open(path, "rb").read()
    # BOM 检查：带 BOM 的 UTF-8 会让 MiniJson 在第一个字符就挂掉。
    if raw.startswith(b"\xef\xbb\xbf"):
        rep.err("文件带 UTF-8 BOM，MiniJson 解析会失败。请存成「UTF-8 无 BOM」。")
        raw = raw[3:]
    try:
        text = raw.decode("utf-8")
    except UnicodeDecodeError as e:
        rep.err("不是合法的 UTF-8：%s" % e)
        return None
    try:
        return json.loads(text)
    except json.JSONDecodeError as e:
        rep.err("JSON 语法错误：第 %d 行第 %d 列 — %s" % (e.lineno, e.colno, e.msg))
        # 顺手把出错那行打出来，方便定位
        lines = text.splitlines()
        if 0 < e.lineno <= len(lines):
            rep.err("  >> " + lines[e.lineno - 1].strip()[:120])
        return None


def check_top(d, rep):
    """顶层字段。"""
    for k in ("id", "title"):
        v = d.get(k)
        if not isinstance(v, str) or not v.strip():
            rep.warn("顶层 %s 为空，调试时不好认。" % k)

    if not isinstance(d.get("nodes"), dict) or not d["nodes"]:
        rep.err("顶层 nodes 缺失或为空 —— 剧情不会有任何内容。")
    if not isinstance(d.get("milestones", []), list):
        rep.err("顶层 milestones 应该是数组。")

    # 顶层开关的类型检查。类型写错（比如 "false" 字符串）MiniJson 会当字符串，
    # GetBool 拿不到 bool 就回退默认值，行为会悄悄变掉。
    for k, default in (("autoRomance", True), ("strictOpinion", True),
                       ("requireRace", False)):
        if k in d and not isinstance(d[k], bool):
            rep.err("顶层 %s 应该是 true/false（不带引号），现在写的是 %r。"
                    "写错会静默回退成默认 %r。" % (k, d[k], default))

    pairs = d.get("socialPairs", [])
    if not isinstance(pairs, list):
        rep.err("顶层 socialPairs 应该是数组。")
    else:
        for i, p in enumerate(pairs):
            if not isinstance(p, dict):
                rep.err("socialPairs[%d] 应该是对象 {a, b}。" % i)
                continue
            for side in ("a", "b"):
                role = p.get(side)
                if role is not None and role not in VALID_ROLES:
                    rep.err("socialPairs[%d].%s = %r 不是合法身份别名，只能是 %s。"
                            % (i, side, role, sorted(VALID_ROLES)))


def check_placeholders(text, where, rep):
    """检查 {占位符}。写错的占位符不会被替换，会原样露在对话框里。"""
    if not isinstance(text, str):
        return
    for m in re.finditer(r"\{([^{}]*)\}", text):
        name = m.group(1)
        if name not in VALID_PLACEHOLDERS:
            rep.warn("%s 里有未知占位符 {%s}（认识的只有 {%s}），会原样显示。"
                     % (where, name, "}, {".join(sorted(VALID_PLACEHOLDERS))))


def _norm_tex(rel_path, where, rep):
    """校验贴图路径的写法，返回去掉 .png 后的相对路径；写法不合法则返回 None。"""
    if not rel_path:
        return None
    if os.path.isabs(rel_path) or "\\" in rel_path:
        rep.err("%s 的贴图路径应该是相对 Textures/ 的 POSIX 路径（正斜杠、不带扩展名），"
                "现在是 %r。" % (where, rel_path))
        return None
    if rel_path.endswith(".png"):
        rep.warn("%s 的贴图路径不要带 .png 扩展名，现在是 %r。" % (where, rel_path))
        rel_path = rel_path[:-4]
    return rel_path


def _tex_full(rel_path):
    """相对路径 → 磁盘上的绝对路径（给人看的）。"""
    full = os.path.join(TEXTURES_DIR, *rel_path.split("/")) + ".png"
    return full.replace(os.sep, "/")


def _tex_exists(rel_path):
    """贴图是否存在。返回 None 表示"没法判断"（整个 Textures 目录都没有）。"""
    if not os.path.isdir(TEXTURES_DIR):
        return None
    full = os.path.join(TEXTURES_DIR, *rel_path.split("/")) + ".png"
    return os.path.isfile(full)


def _png_size(path):
    """读 PNG 头拿宽高，不依赖 PIL。

    PNG 布局：8 字节签名 + 4 字节长度 + "IHDR" + 4 字节宽 + 4 字节高 …
    所以宽在 [16:20]、高在 [20:24]，大端序。
    读不出来（不是 PNG / 文件坏了）返回 None，调用方按"没法判断"处理。
    """
    try:
        with open(path, "rb") as f:
            head = f.read(24)
    except OSError:
        return None
    if len(head) < 24 or head[:8] != b"\x89PNG\r\n\x1a\n" or head[12:16] != b"IHDR":
        return None
    return int.from_bytes(head[16:20], "big"), int.from_bytes(head[20:24], "big")


def check_texture(rel_path, where, rep, seen):
    """background 指向 Textures/ 下的贴图。缺图不崩，但会黑屏。

    seen 是一个跨节点共享的集合：同一张缺失的图只报一次，
    否则 60 个节点共用两个背景时会刷满屏。
    """
    rel = _norm_tex(rel_path, where, rep)
    if not rel or rel in seen:
        return
    seen.add(rel)
    if _tex_exists(rel) is False:
        rep.warn("贴图不存在：%s（相对 Textures/，游戏里会是纯黑，不会崩）" % _tex_full(rel))


def check_portrait(node, where, rep, seen):
    """立绘：portrait（角色底图）+ expression（表情差分）。

    回退链与 StoryPortrait.Load 完全一致：
        1. <portrait>_<expression>
        2. <portrait>          ← 差分没画时退回底图
        3. 不显示立绘
    所以「差分图不存在」只是警告，不是错误。

    【底图整张都缺的时候】只报底图一次，不再逐个表情刷屏 ——
    否则一个角色 11 个表情会把控制台灌满，掩盖真正的错误。
    """
    base = node.get("portrait")
    raw_expr = node.get("expression")
    expr = None

    if raw_expr is not None:
        if not isinstance(raw_expr, str):
            rep.err("%s 的 expression 应该是字符串（如 \"smile\"），现在是 %r。"
                    % (where, raw_expr))
        else:
            e = raw_expr.strip().lower()
            if e:
                expr = e
                # 这个值会被拼成文件名，所以字符集要干净
                if not re.match(r"^[a-z0-9_]+$", e):
                    rep.err("%s 的 expression = %r 只能用小写字母/数字/下划线（要当文件名用）。"
                            % (where, expr))
                elif e not in KNOWN_EXPRESSIONS:
                    rep.warn("%s 的 expression = %r 不在推荐清单里（%s）。能跑，"
                             "但美术得知道要画 <底图>_%s.png。"
                             % (where, expr,
                                ", ".join(sorted(KNOWN_EXPRESSIONS)), expr))
        if expr and not base:
            rep.err("%s 写了 expression 却没有 portrait —— 表情没有可以依附的角色底图。"
                    % where)

    rel = _norm_tex(base, where, rep)
    if not rel:
        return

    base_exists = _tex_exists(rel)

    # 底图都没有 → 报一次底图，表情的事就不提了（全是"缺"）
    if base_exists is False:
        key = "base:" + rel
        if key not in seen:
            seen.add(key)
            rep.warn("立绘底图不存在：%s（相对 Textures/，游戏里不显示人物，不会崩）"
                     % _tex_full(rel))
        return

    # 底图分辨率别太小：1920×1080 的窗口里，立绘会被缩放到接近满屏高度，
    # 短边不到 720 的图放上去就是一团糊。这只是提醒，不是错误。
    base_size = _png_size(_tex_full(rel)) if base_exists else None
    if base_size and min(base_size) < 720:
        rep.warn("立绘底图分辨率偏低：%s 是 %d×%d。1920×1080 下会被放大到接近屏幕高，"
                 "建议短边至少 720（横构图 1672×941 或竖构图 1080×1440 都可以）。"
                 % (os.path.basename(_tex_full(rel)), base_size[0], base_size[1]))

    # 底图存在（或没法判断）→ 差分图单独判断
    #
    # normal 要单独放行：StoryPortrait.NormalizeExpression 会把 "normal"
    # 归一成空串，运行时直接读底图，根本不会去找 <底图>_normal.png。
    # 早期这里没排掉 normal，导致每份剧本都凭空多一条"差分缺失"警告，
    # 把真正要画的差分淹没在噪声里。
    if not expr or expr == "normal":
        return
    diff_rel = rel + "_" + expr
    key = "diff:" + diff_rel
    if key in seen:
        return
    seen.add(key)
    if _tex_exists(diff_rel) is False:
        rep.warn("表情差分不存在：%s —— 游戏里会回退用底图（表情暂时不变），不会崩。"
                 % _tex_full(diff_rel))
        return

    # 差分的画布尺寸必须和底图一模一样 —— 运行时是"同一个矩形里整张贴上去"，
    # 宽高比一差，切表情时人物就会跳一下、或者整体变大变小。
    # 这是唯一能提前抓到的美术事故，所以在这里比一次。
    base_size = _png_size(_tex_full(rel))
    diff_size = _png_size(_tex_full(diff_rel))
    if base_size and diff_size and base_size != diff_size:
        rep.warn("表情差分的尺寸和底图不一致：%s 是 %d×%d，底图 %s 是 %d×%d。"
                 "切到这张表情时人物会跳一下。差分请和底图同尺寸同构图。"
                 % (os.path.basename(_tex_full(diff_rel)), diff_size[0], diff_size[1],
                    os.path.basename(_tex_full(rel)), base_size[0], base_size[1]))


def check_nodes(d, rep):
    """节点之间的引用完整性 —— 这是最重要的一块。"""
    nodes = d.get("nodes")
    if not isinstance(nodes, dict) or not nodes:
        return set()

    # 先检查每个节点自身。贴图用一个跨节点共享的 seen，避免同一张缺失图刷屏。
    tex_seen = set()
    for nid, n in nodes.items():
        where = "节点 %s" % nid
        if not isinstance(n, dict):
            rep.err("%s 应该是个对象。" % where)
            continue
        if "text" not in n:
            rep.warn("%s 没有 text，对话框会是空的。" % where)
        check_placeholders(n.get("text"), where, rep)
        check_texture(n.get("background"), where, rep, tex_seen)
        # 立绘单独走一条：它要同时看 portrait 和 expression（表情差分）
        check_portrait(n, where, rep, tex_seen)

        if "opinion" in n and not isinstance(n["opinion"], int):
            rep.err("%s 的 opinion 应该是整数，现在是 %r。" % (where, n["opinion"]))
        for side in ("opinionFrom", "opinionWith"):
            role = n.get(side)
            if role is not None and role not in VALID_ROLES:
                rep.err("%s 的 %s = %r 不是合法身份别名，只能是 %s。"
                        % (where, side, role, sorted(VALID_ROLES)))
        for flag in ("typewriter", "pauseGame"):
            if flag in n and not isinstance(n[flag], bool):
                rep.err("%s 的 %s 应该是 true/false，现在是 %r。" % (where, flag, n[flag]))

        ch = n.get("choices")
        if ch is not None:
            if not isinstance(ch, list):
                rep.err("%s 的 choices 应该是数组。" % where)
            elif len(ch) == 0:
                rep.warn("%s 有 choices 但是空数组，等同于没有。" % where)
            else:
                if n.get("next"):
                    rep.warn("%s 同时有 choices 和 next —— choices 会覆盖 next，"
                             "那个 next 值是被忽略的死数据。" % where)
                for i, c in enumerate(ch):
                    if not isinstance(c, dict):
                        rep.err("%s 的 choices[%d] 应该是对象 {text, next}。" % (where, i))
                        continue
                    if not c.get("text"):
                        rep.err("%s 的 choices[%d] 没有 text，按钮会是空的。" % (where, i))
                    check_placeholders(c.get("text"), "%s choices[%d]" % (where, i), rep)

    # 再检查所有跳转目标是否存在
    def target_ok(tgt, where, kind):
        if not tgt:
            return False
        if tgt not in nodes:
            rep.err("%s 的 %s 指向不存在的节点 %r。" % (where, kind, tgt))
            return False
        return True

    for nid, n in nodes.items():
        if not isinstance(n, dict):
            continue
        where = "节点 %s" % nid
        target_ok(n.get("next"), where, "next")
        ch = n.get("choices")
        if isinstance(ch, list):
            for i, c in enumerate(ch):
                if isinstance(c, dict):
                    target_ok(c.get("next"), where, "choices[%d].next" % i)

    return set(nodes)


def check_milestones(d, nodes, rep):
    """里程碑：引用、条件类型、动作名、id 唯一性。"""
    miles = d.get("milestones", [])
    if not isinstance(miles, list):
        return

    seen_ids = set()
    for i, m in enumerate(miles):
        where = "里程碑 %s" % m.get("id") if isinstance(m, dict) else "里程碑[%d]" % i
        if not isinstance(m, dict):
            rep.err("%s 应该是对象。" % where)
            continue

        mid = m.get("id")
        if not mid:
            rep.err("%s 没有 id —— 存档里无法记录「已触发」，会重复弹出。" % where)
        elif mid in seen_ids:
            rep.err("%s 的 id 重复了。存档按 id 记录，重复会导致少触发一个。" % mid)
        else:
            seen_ids.add(mid)

        if not m.get("letterTitle"):
            rep.warn("%s 没有 letterTitle。" % where)
        if not m.get("letterText"):
            rep.warn("%s 没有 letterText，信封会是空的。" % where)
        check_placeholders(m.get("letterText"), where, rep)

        # 动作名 —— 不认识的动作会打日志跳过，不会崩，但功能也就不生效
        act = m.get("action")
        if act is not None and act not in VALID_ACTIONS:
            rep.err("%s 的 action = %r 不认识，运行时会被跳过。已知：%s"
                    % (where, act, sorted(VALID_ACTIONS)))

        # 跳转节点
        tgt = m.get("node")
        if tgt and isinstance(nodes, dict) and tgt not in nodes:
            rep.err("%s 的 node 指向不存在的节点 %r。" % (where, tgt))

        # 章节前置节点（requireNode）：防止跳章的约束，必须指向存在的节点
        req = m.get("requireNode")
        if req and isinstance(nodes, dict) and req not in nodes:
            rep.err("%s 的 requireNode 指向不存在的节点 %r。" % (where, req))

        # 条件
        cond = m.get("condition")
        if not isinstance(cond, dict):
            rep.err("%s 没有 condition，这个里程碑永远不会触发。" % where)
            continue
        ctype = cond.get("type")
        if ctype not in VALID_CONDITION_TYPES:
            rep.err("%s 的 condition.type = %r 不认识。已知：%s"
                    % (where, ctype, sorted(VALID_CONDITION_TYPES)))
        else:
            # 各类型必须的字段
            if ctype in ("daysPassed", "colonists", "killCount", "itemCount"):
                v = cond.get("value")
                if not isinstance(v, int) or v <= 0:
                    rep.err("%s 的 condition.value 应该是正整数，现在是 %r。"
                            % (where, v))
            if ctype in ("itemCount", "hasMiliraPawn") and not cond.get("defName"):
                rep.warn("%s 是 %s 但没写 defName%s。"
                         % (where, ctype,
                            "，会直接判 false" if ctype == "itemCount"
                            else "，将用默认 Milira_Race"))


def check_reachability(d, rep):
    """从 prologueStart / startNode / 各里程碑入口带能走到的节点。

    走不到的节点通常是改名后忘了连的孤岛 —— 游戏里永远不会出现。
    """
    nodes = d.get("nodes") or {}
    if not isinstance(nodes, dict) or not nodes:
        return

    roots = []
    for k in ("prologueStart", "startNode"):
        v = d.get(k)
        if v:
            if v not in nodes:
                rep.err("顶层 %s 指向不存在的节点 %r。" % (k, v))
            else:
                roots.append((k, v))
    for m in d.get("milestones", []):
        if isinstance(m, dict) and m.get("node"):
            if m["node"] in nodes:
                roots.append(("里程碑 %s" % m.get("id"), m["node"]))

    if not roots:
        rep.err("prologueStart / startNode / 里程碑都没有指定入口节点，剧情无法开始。")
        return

    seen = set()
    stack = [n for _, n in roots]
    while stack:
        cur = stack.pop()
        if cur in seen or cur not in nodes:
            continue
        seen.add(cur)
        n = nodes[cur]
        if not isinstance(n, dict):
            continue
        if n.get("next"):
            stack.append(n["next"])
        for c in (n.get("choices") or []):
            if isinstance(c, dict) and c.get("next"):
                stack.append(c["next"])

    orphans = sorted(set(nodes) - seen)
    if orphans:
        shown = orphans[:15]
        rep.warn("有 %d 个节点走不到（从任何入口都到不了），可能是改 id 后漏连了：%s%s"
                 % (len(orphans), ", ".join(shown),
                    " …等" if len(orphans) > len(shown) else ""))

    # 死路：既没有 next 也没有 choices，通常是写到一半
    for nid in sorted(seen):
        n = nodes.get(nid)
        if isinstance(n, dict) and not n.get("next") and not n.get("choices"):
            rep.warn("节点 %s 是终点（没有 next 也没有 choices）。如果这不是本意，"
                     "剧情会在这一句之后停住。" % nid)


def check_encoding(d, rep):
    """中文字符串里常见的隐形问题：全角标点混进 id、文本里有裸 \\n 之类。"""
    nodes = d.get("nodes") or {}
    if isinstance(nodes, dict):
        for nid in nodes:
            if not re.match(r"^[A-Za-z0-9_\-]+$", nid):
                rep.warn("节点 id %r 含非常规字符，建议只用字母数字下划线，"
                         "免得以后用脚本处理时踩坑。" % nid)


def _scenario_defnames():
    """返回 Defs/Scenarios/ 下所有 .xml 里出现的 <defName>（去重）。"""
    names = set()
    if not os.path.isdir(SCENARIOS_DIR):
        return names
    for fn in sorted(os.listdir(SCENARIOS_DIR)):
        if not fn.lower().endswith(".xml"):
            continue
        try:
            text = open(os.path.join(SCENARIOS_DIR, fn), "rb").read().decode("utf-8")
        except Exception:
            continue
        for m in re.finditer(r"<defName>\s*([^<\s]+)\s*</defName>", text):
            names.add(m.group(1))
    return names


def iter_pack_dirs():
    """按目录名排序地返回 Story/packs/ 下含 pack.json 的子目录。"""
    if not os.path.isdir(PACKS_DIR):
        return []
    out = []
    for name in os.listdir(PACKS_DIR):
        d = os.path.join(PACKS_DIR, name)
        if os.path.isdir(d) and os.path.isfile(os.path.join(d, "pack.json")):
            out.append(d)
    return sorted(out, key=os.path.basename)


def check_pack_meta(pack_dir, scenario_names, rep):
    """校验单个 pack.json 的元数据。返回 (story_path, pack_dict) 或 (None, None)。"""
    pack_file = os.path.join(pack_dir, "pack.json")
    pack = load(pack_file, rep)
    if pack is None:
        return None, None
    if not isinstance(pack, dict):
        rep.err("%s 根节点应该是对象 {…}。" % pack_file.replace(os.sep, "/"))
        return None, None

    pid = pack.get("id")
    where = "pack %s" % (pid if isinstance(pid, str) else os.path.basename(pack_dir))
    for k in PACK_REQUIRED_STR:
        v = pack.get(k)
        if not isinstance(v, str) or not v.strip():
            rep.err("%s 缺少必填字段 %r（非空字符串）。" % (where, k))
    for k in PACK_LIST_FIELDS:
        if k in pack and not isinstance(pack[k], list):
            rep.err("%s 的 %s 应该是数组。" % (where, k))

    # story 文件必须存在，且相对本包目录
    story_file = pack.get("story")
    story_path = None
    if isinstance(story_file, str) and story_file.strip():
        story_path = os.path.join(pack_dir, story_file.strip().replace("/", os.sep))
        if not os.path.isfile(story_path):
            rep.err("%s 的 story 指向不存在的文件：%s"
                    % (where, story_path.replace(os.sep, "/")))
            story_path = None

    # scenarioDefName 必须能对到某个 ScenarioDef，否则剧本列表里选不到它
    sd = pack.get("scenarioDefName")
    if isinstance(sd, str) and sd.strip():
        if sd.strip() not in scenario_names:
            rep.err("%s 的 scenarioDefName=%r 在 Defs/Scenarios/ 里找不到对应 "
                    "<defName>，玩家在剧本列表里选不到这部剧本。" % (where, sd.strip()))
    return story_path, pack


def check_story_file(path, rep, pack_id=None):
    """对单个 story.json 跑全部内容检查。"""
    d = load(path, rep)
    if d is None:
        return
    if not isinstance(d, dict):
        rep.err("根节点应该是对象 {…}，现在顶层是 %s。" % type(d).__name__)
        return
    if pack_id is not None and d.get("id") != pack_id:
        rep.err("%s 的正文 id=%r 与剧本包 id=%r 不一致，无法安全绑定存档。"
                % (path, d.get("id"), pack_id))
    check_top(d, rep)
    check_nodes(d, rep)
    check_milestones(d, d.get("nodes"), rep)
    check_reachability(d, rep)
    check_encoding(d, rep)


def main():
    ap = argparse.ArgumentParser(description="校验 RimWalkers 的剧情 JSON")
    ap.add_argument("--path", default=None,
                    help="只检查这一个 story.json（默认遍历 Story/packs/*/）")
    ap.add_argument("--strict", action="store_true", help="把警告也当失败")
    args = ap.parse_args()

    rep = Report()

    if args.path:
        # 单文件模式：不查 pack 元数据，直接查正文
        print("检查：%s" % args.path)
        print()
        check_story_file(args.path, rep)
    else:
        pack_dirs = iter_pack_dirs()
        if not pack_dirs:
            rep.err("Story/packs/ 下没有任何含 pack.json 的剧本包目录。")
        else:
            print("遍历剧本包 %d 个：" % len(pack_dirs))
            scenario_names = _scenario_defnames()
            bindings = {"id": {}, "scenarioDefName": {}}
            for pack_dir in pack_dirs:
                print()
                print("── %s" % os.path.relpath(pack_dir, MOD_ROOT).replace(os.sep, "/"))
                story_path, pack = check_pack_meta(pack_dir, scenario_names, rep)
                if pack is None:
                    continue
                for field, seen in bindings.items():
                    value = pack.get(field)
                    if not isinstance(value, str) or not value.strip():
                        continue
                    key = value.strip().lower()
                    if key in seen:
                        rep.err("pack %s=%r 重复绑定：%s 和 %s。"
                                % (field, value, seen[key], os.path.basename(pack_dir)))
                    else:
                        seen[key] = os.path.basename(pack_dir)
                if story_path:
                    pid = pack.get("id")
                    check_story_file(story_path, rep, pid.strip() if isinstance(pid, str) else None)

    code = rep.dump()
    if code == 0 and args.strict and rep.warnings:
        print("（--strict：有警告，按失败处理）")
        return 1
    return code


if __name__ == "__main__":
    sys.exit(main())
