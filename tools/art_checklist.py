#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
art_checklist.py — 从剧本 JSON 反推出「美术要画哪些图」，并生成清单

【为什么要这个脚本】
  剧情是数据驱动的：节点里写 "background": "Story/bg_x"、"portrait": "Story/heroine_y"，
  游戏就去找 Textures/Story/bg_x.png。图没画，游戏不崩，只是纯黑 / 没有人。
  于是「到底还缺哪些图」这件事，只有把 JSON 全扫一遍才知道 —— 靠人肉数会漏、会重。

  这个脚本扫 Story/packs/*/story.json，把每一个引用到的贴图收集起来，
  按「背景 / CG / 立绘底图 / 立绘差分」分组，输出一张带勾选框的清单，
  已经画好的自动打勾，没画的是空框。美术照着清单做完就行。

【用法】
    python tools/art_checklist.py                 # 生成 docs/美术需求清单.md
    python tools/art_checklist.py --stdout        # 只打印，不写文件
    python tools/art_checklist.py --missing       # 只列还没画的文件路径（给脚本用）

【尺寸约定从哪来】
  不是拍脑袋的：见 Textures/命名约定.md 第 6 节「剧情贴图」。
  立绘按窗口实际绘制区域（屏幕高 78%、宽最多 45%）倒推，
  背景 / CG 是铺满全屏（ScaleMode.ScaleAndCrop），所以按 16:9。

【退出码】
    0 = 无论缺不缺图都算正常（这是清单工具，不是校验器）
"""

import argparse
import io
import json
import os
import sys

if hasattr(sys.stdout, "reconfigure"):
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

MOD_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PACKS_DIR = os.path.join(MOD_ROOT, "Story", "packs")
TEXTURES_DIR = os.path.join(MOD_ROOT, "Textures")
OUT_MD = os.path.join(MOD_ROOT, "docs", "美术需求清单.md")

# 尺寸建议（像素）。改这里就等于改给美术的交付标准。
SIZE_BG = "1920×1080（16:9，满屏铺）"
SIZE_CG = "1920×1080（16:9，满屏铺）"
SIZE_PORTRAIT = "1080×1440（3:4，透明背景，脚下留 8% 空白）"

# 分类的判定规则：文件名前缀。CG 和背景在代码里都是 background 字段，
# 只有命名上前缀不同 —— 这样美术一眼能分清「场景要重复用」和「只出现一次的演出图」。
CG_PREFIX = "cg_"


def load_packs():
    """返回 [(pack_id, story_dict), ...]"""
    out = []
    if not os.path.isdir(PACKS_DIR):
        return out
    for name in sorted(os.listdir(PACKS_DIR)):
        pdir = os.path.join(PACKS_DIR, name)
        sj = os.path.join(pdir, "story.json")
        if not os.path.isfile(sj):
            continue
        try:
            data = json.load(io.open(sj, encoding="utf-8"))
        except Exception as ex:
            print("跳过 %s：JSON 解析失败 %s" % (sj, ex), file=sys.stderr)
            continue
        out.append((data.get("id") or name, data))
    return out


def tex_exists(rel_path):
    full = os.path.join(TEXTURES_DIR, *rel_path.split("/")) + ".png"
    return os.path.isfile(full)


def tex_full(rel_path):
    return (os.path.join(TEXTURES_DIR, *rel_path.split("/")) + ".png").replace(os.sep, "/")


def collect(packs):
    """把引用到的贴图按用途分类收集起来。

    返回 {
      "bg":   {rel: {"uses": [...节点 id...]}},
      "cg":   {...},
      "base": {rel: {...}},
      "diff": {(base, expr): {"uses": [...]}},
    }
    """
    bg, cg, base, diff = {}, {}, {}, {}

    def bump(bucket, key, node_id):
        item = bucket.setdefault(key, {"uses": []})
        if node_id not in item["uses"]:
            item["uses"].append(node_id)

    for pack_id, data in packs:
        for nid, node in (data.get("nodes") or {}).items():
            if not isinstance(node, dict):
                continue
            background = node.get("background")
            if background:
                leaf = background.rsplit("/", 1)[-1]
                bucket = cg if leaf.lower().startswith(CG_PREFIX) else bg
                bump(bucket, background, nid)

            portrait = node.get("portrait")
            if portrait:
                bump(base, portrait, nid)
                expr = node.get("expression")
                if expr:
                    expr = str(expr).strip().lower()
                    if expr and expr != "normal":
                        bump(diff, (portrait, expr), nid)

    return {"bg": bg, "cg": cg, "base": base, "diff": diff}


def build_markdown(packs, buckets):
    lines = []
    add = lines.append

    total = 0
    have = 0
    rows_bg, rows_cg, rows_base, rows_diff = [], [], [], []

    for rel in sorted(buckets["bg"]):
        ok = tex_exists(rel)
        total += 1
        have += 1 if ok else 0
        rows_bg.append((rel, ok, buckets["bg"][rel]["uses"]))

    for rel in sorted(buckets["cg"]):
        ok = tex_exists(rel)
        total += 1
        have += 1 if ok else 0
        rows_cg.append((rel, ok, buckets["cg"][rel]["uses"]))

    for rel in sorted(buckets["base"]):
        ok = tex_exists(rel)
        total += 1
        have += 1 if ok else 0
        rows_base.append((rel, ok, buckets["base"][rel]["uses"]))

    for key in sorted(buckets["diff"]):
        rel_base, expr = key
        rel = rel_base + "_" + expr
        ok = tex_exists(rel)
        total += 1
        have += 1 if ok else 0
        rows_diff.append((rel, ok, buckets["diff"][key]["uses"], expr))

    add("# 美术需求清单")
    add("")
    add("> **本文件由 `tools/art_checklist.py` 自动生成，别手改。**")
    add("> 改完剧情（加节点 / 换表情 / 换背景）后重新跑一遍：")
    add("> ")
    add("> ```powershell")
    add("> & \"E:\\pytools\\Python312\\python.exe\" tools\\art_checklist.py")
    add("> ```")
    add("")
    add("## 一句话")
    add("")
    if total == 0:
        add("剧本里目前没有任何贴图引用。")
    elif have == total:
        add("**全部到齐**：%d 张图都在位。" % total)
    else:
        add("**还缺 %d 张 / 共 %d 张**。空着的框就是要画的。"
            % (total - have, total))
    add("")

    add("## 现在缺什么")
    add("")
    missing = []
    for label, rows in (("背景", rows_bg), ("CG", rows_cg),
                        ("立绘底图", rows_base), ("表情差分", rows_diff)):
        miss = [r for r in rows if not r[1]]
        if miss:
            missing.append("**%s**（%d 张）：%s"
                           % (label, len(miss), "、".join("`%s`" % r[0] for r in miss)))
    if missing:
        for m in missing:
            add("- " + m)
    else:
        add("- 没有缺图。")
    add("")

    add("## 尺寸与格式")
    add("")
    add("| 类型 | 尺寸 | 说明 |")
    add("|---|---|---|")
    add("| 背景 | %s | 同一个场景复用到多个节点，优先画 |" % SIZE_BG)
    add("| CG | %s | 一次性演出图（告白、决战、结局），每张只用一次 |" % SIZE_CG)
    add("| 立绘底图 | %s | 全身或半身，人物站在画面偏右，底部对齐对话框 |" % SIZE_PORTRAIT)
    add("| 表情差分 | 与底图**完全同尺寸同构图** | 只换五官；多画一整套身体是浪费 |")
    add("")
    add("格式：PNG，32 位 RGBA。背景/CG 不透明；立绘背景必须透明。")
    add("")

    def dump(title, rows, note=""):
        add("## " + title)
        add("")
        if note:
            add(note)
            add("")
        if not rows:
            add("（无）")
            add("")
            return
        add("| 完成 | 文件 | 用在哪 |")
        add("|---|---|---|")
        for row in rows:
            rel, ok, uses = row[0], row[1], row[2]
            box = "x" if ok else " "
            use_txt = "%d 个节点" % len(uses)
            if len(uses) <= 4:
                use_txt += "（%s）" % "、".join(uses)
            add("| [%s] | `Textures/%s.png` | %s |" % (box, rel, use_txt))
        add("")

    dump("背景（复用率高，先画这些）", rows_bg)
    dump("CG（一次性演出图）", rows_cg)
    dump("立绘底图", rows_base,
         "底图 = `normal` 表情。没有底图，所有表情都显示不出来。")

    # 表情差分按角色分组，顺带统计每个表情出现几次 —— 美术可以按频次排优先级
    add("## 表情差分")
    add("")
    if not rows_diff:
        add("（无）")
        add("")
    else:
        by_base = {}
        for rel, ok, uses, expr in rows_diff:
            by_base.setdefault(rel.rsplit("_", 1)[0], []).append((expr, rel, ok, uses))
        for base in sorted(by_base):
            add("### `%s`" % base)
            add("")
            add("| 完成 | 表情 | 文件 | 出现次数 |")
            add("|---|---|---|---|")
            for expr, rel, ok, uses in sorted(by_base[base], key=lambda x: -len(x[3])):
                add("| [%s] | %s | `Textures/%s.png` | %d |"
                    % ("x" if ok else " ", expr, rel, len(uses)))
            add("")

    add("## 画差分时的三条铁律")
    add("")
    add("1. **同尺寸、同构图。** 差分图必须和底图像素级对齐，只改五官；"
        "尺寸差一个像素，切表情时人物就会跳一下。")
    add("2. **身体、姿势、衣服完全复用。** 表情差分省的就是这部分。"
        "需要换姿势（坐下、受伤倒地）那是另一张底图，不是差分。")
    add("3. **文件名 = `<底图>_<表情>.png`，全小写 ASCII。** 表情词只能用小写字母、"
        "数字、下划线，见 `Source/Story/StoryPortrait.cs` 的 `KNOWN_EXPRESSIONS`。")
    add("")
    add("## 缺图时的表现")
    add("")
    add("- 背景/CG 缺 → 那一屏是**纯黑**，字和对话框正常，剧情照常推进。")
    add("- 立绘底图缺 → **不显示人物**，不崩。")
    add("- 表情差分缺 → **自动回退用底图**，人物还在，只是表情不对。")
    add("")
    add("所以美术可以一张一张交，任何时候游戏都能跑。")
    add("")

    return "\n".join(lines) + "\n", total, have


def main():
    ap = argparse.ArgumentParser(description="从剧本 JSON 生成美术贴图需求清单")
    ap.add_argument("--stdout", action="store_true", help="只打印，不写 docs/美术需求清单.md")
    ap.add_argument("--missing", action="store_true", help="只列还没画的文件路径，一行一个")
    args = ap.parse_args()

    packs = load_packs()
    if not packs:
        print("没找到任何剧本包（Story/packs/*/story.json）", file=sys.stderr)
        return 1

    buckets = collect(packs)
    md, total, have = build_markdown(packs, buckets)

    if args.missing:
        for bucket in ("bg", "cg", "base"):
            for rel in sorted(buckets[bucket]):
                if not tex_exists(rel):
                    print(tex_full(rel))
        for rel_base, expr in sorted(buckets["diff"]):
            rel = rel_base + "_" + expr
            if not tex_exists(rel):
                print(tex_full(rel))
        return 0

    if args.stdout:
        print(md)
        return 0

    os.makedirs(os.path.dirname(OUT_MD), exist_ok=True)
    io.open(OUT_MD, "w", encoding="utf-8", newline="\n").write(md)
    print("剧本包 %d 个 · 贴图需求 %d 张 · 已有 %d 张 · 缺 %d 张"
          % (len(packs), total, have, total - have))
    print("已写入 " + OUT_MD.replace(os.sep, "/"))
    return 0


if __name__ == "__main__":
    sys.exit(main())
