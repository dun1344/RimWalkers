#!/usr/bin/env bash
# ═══════════════════════════════════════════════════════════════════════
#  tools/build.sh — 把 Source/ 下的 .cs 编成 RimWalkers.dll
# ───────────────────────────────────────────────────────────────────────
#  【为什么直接用 csc，而不是 dotnet build】
#  RimWorld 1.7（Waylith 引擎）跑在 .NET 10 上，但它不带 SDK；而就算机器上
#  装了 SDK，`dotnet build` 也常常在这类受限环境里翻车（MSBuild 的 Csc 任务
#  要起子进程，被沙箱拦下，报 MSB3883「拒绝访问」）。
#  好消息是 SDK 自带的 csc.exe **直接命令行调用**完全正常 —— 本脚本就是绕开
#  MSBuild，直接喊编译器。
#
#  【用法】
#    bash tools/build.sh                 # 编译，产物放 _build/out/RimWalkers.dll
#    bash tools/build.sh --deploy        # 编译 + 拷进本 mod 的 Assemblies/
#
#    RIMWORLD_DIR="D:/Games/RimWorld" bash tools/build.sh
#    HARMONY=".../0Harmony.dll"  CSC=".../csc.exe" bash tools/build.sh
#
#  【它需要什么】
#    1. 一个 .NET SDK（任意 8/9/10 都行，只是为了拿它自带的 csc.exe）
#    2. 游戏目录（自动探测，探测不到就用 RIMWORLD_DIR 指定）
#    3. Harmony（自动在工坊/本地 Mods 里找，找不到就用 HARMONY 指定）
#
#  【踩过的坑，别改回去】
#  · csc 参数必须用 `-xxx` 减号形式。用 `/nologo` 这种斜杠形式时，
#    Git-Bash 会把它当成盘符路径转换掉，报 "error CS2001: 未能找到源文件"。
#  · 传给 csc.exe 的**文件路径参数**必须是 Windows 形式（D:/...）。
#    写 git-bash 的 /d/... 时它拼不出来，会变成 D:\d\...
#  · 必须设 MSYS2_ARG_CONV_EXCL="*" 和 MSYS_NO_PATHCONV=1，
#    否则 bash 会把 -reference:D:\... 里的反斜杠吃掉。
# ═══════════════════════════════════════════════════════════════════════

set -euo pipefail

export MSYS2_ARG_CONV_EXCL="*"
export MSYS_NO_PATHCONV=1

# ── 路径工具：把 msys 的 /d/... 转成 csc 认的 D:/... ─────────────────────
winpath() {
    if command -v cygpath >/dev/null 2>&1; then
        cygpath -m "$1"
    else
        printf '%s' "$1"
    fi
}

# 仓库根目录 = 本脚本所在目录的上一级
MOD="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DLL_NAME="RimWalkers.dll"
OUT_DIR="$MOD/_build/out"
OUT="$OUT_DIR/$DLL_NAME"

echo "mod: $MOD"

# ── 找游戏目录 ─────────────────────────────────────────────────────────
GAME=""
if [ -n "${RIMWORLD_DIR:-}" ] && [ -f "$RIMWORLD_DIR/Assembly-CSharp.dll" ]; then
    GAME="$RIMWORLD_DIR"
else
    # 情况 A：本仓库就放在 <RimWorld>/Mods/RimWalkers 下面
    candidate="$(cd "$MOD/../.." && pwd)"
    [ -f "$candidate/Assembly-CSharp.dll" ] && GAME="$candidate"
    # 情况 B：常见 Steam 安装位置
    if [ -z "$GAME" ]; then
        for c in \
            "/c/Program Files (x86)/Steam/steamapps/common/RimWorld" \
            "/d/Steam/steamapps/common/RimWorld" \
            "/d/SteamLibrary/steamapps/common/RimWorld" \
            "/e/Steam/steamapps/common/RimWorld" \
            "/e/SteamLibrary/steamapps/common/RimWorld"; do
            if [ -f "$c/Assembly-CSharp.dll" ]; then GAME="$c"; break; fi
        done
    fi
fi
[ -n "$GAME" ] || {
    echo "ERROR: 找不到 RimWorld 游戏目录。" >&2
    echo "  用 RIMWORLD_DIR=\"D:/Steam/steamapps/common/RimWorld\" bash tools/build.sh" >&2
    exit 1
}
GAME_WIN="$(winpath "$GAME")"
echo "game: $GAME_WIN"

# ── 找 csc.exe ─────────────────────────────────────────────────────────
find_csc() {
    if [ -n "${CSC:-}" ] && [ -f "$CSC" ]; then echo "$CSC"; return; fi
    local root
    for root in "/c/Program Files/dotnet/sdk" "/c/Program Files (x86)/dotnet/sdk"; do
        [ -d "$root" ] || continue
        local best
        best=$(ls -1 "$root" 2>/dev/null | sort -V | tail -1)
        [ -n "$best" ] || continue
        local p="$root/$best/Roslyn/bincore/csc.exe"
        [ -f "$p" ] && { echo "$p"; return; }
    done
    return 1
}

CSC_BIN="$(find_csc)" || {
    echo "ERROR: 找不到 csc.exe。" >&2
    echo "  装一个 .NET SDK（https://dotnet.microsoft.com/download），" >&2
    echo "  或者用 CSC=/path/to/csc.exe bash tools/build.sh" >&2
    exit 1
}
echo "csc:  $CSC_BIN"

# ── 找 Harmony ─────────────────────────────────────────────────────────
# Harmony 不在游戏根目录，由 brrainz.harmony 这个 mod 提供；1.7 原生版是
# .NETCoreApp v10.0，不是旧的 net472。工坊 id 2009463077。
find_harmony() {
    if [ -n "${HARMONY:-}" ] && [ -f "$HARMONY" ]; then echo "$HARMONY"; return; fi
    local p
    # 注意 GAME 是 <steamapps>/common/RimWorld，所以工坊要往上两级。
    local workshop="$GAME/../../workshop/content/294100"
    for p in "$workshop/2009463077/1.7/Assemblies/0Harmony.dll" \
             "$GAME/Mods/Harmony/1.7/Assemblies/0Harmony.dll"; do
        [ -f "$p" ] && { echo "$p"; return; }
    done
    # 兜底：扫工坊，优先 1.7 目录（别拿 net472 的顶上，那是旧世代）
    p=$(find "$workshop" -maxdepth 5 -path '*/1.7/*' -name 0Harmony.dll 2>/dev/null | head -1)
    [ -n "$p" ] && { echo "$p"; return; }
    p=$(find "$GAME/Mods" -maxdepth 5 -path '*/1.7/*' -name 0Harmony.dll 2>/dev/null | head -1)
    [ -n "$p" ] && { echo "$p"; return; }
    return 1
}

HARMONY_BIN="$(find_harmony)" || {
    echo "ERROR: 找不到 0Harmony.dll。" >&2
    echo "  订阅 brrainz.harmony（工坊 id 2009463077），" >&2
    echo "  或者用 HARMONY=/path/to/0Harmony.dll bash tools/build.sh" >&2
    exit 1
}
echo "harmony: $(winpath "$HARMONY_BIN")"

# ── 引用列表 ───────────────────────────────────────────────────────────
# 前两组来自游戏根目录（Waylith 引擎自带的 .NET 10 运行时）。
# System.Text.RegularExpressions 是因为 StoryVars.cs 用了 Regex/Match。
REFS=()
MISSING=()
for n in Assembly-CSharp.dll UnityStubs.dll Waylith.dll Waylith.UnityCompat.dll \
         System.Runtime.dll netstandard.dll System.Private.CoreLib.dll \
         System.Collections.dll System.Linq.dll mscorlib.dll System.Xml.dll \
         System.Xml.Linq.dll Microsoft.CSharp.dll \
         System.Text.RegularExpressions.dll; do
    if [ -f "$GAME/$n" ]; then
        REFS+=("-reference:$GAME_WIN/$n")
    else
        MISSING+=("$GAME/$n")
    fi
done
REFS+=("-reference:$(winpath "$HARMONY_BIN")")

if [ ${#MISSING[@]} -gt 0 ]; then
    echo "ERROR: 缺少这些引用：" >&2
    printf '  %s\n' "${MISSING[@]}" >&2
    exit 1
fi
echo "refs: ${#REFS[@]} 个"

# ── 源文件 ─────────────────────────────────────────────────────────────
SRCS=()
while IFS= read -r f; do SRCS+=("$(winpath "$f")"); done < <(find "$MOD/Source" -name '*.cs' | sort)
[ ${#SRCS[@]} -gt 0 ] || { echo "ERROR: Source/ 下没有 .cs" >&2; exit 1; }
echo "sources: ${#SRCS[@]} 个"

# ── 编译 ───────────────────────────────────────────────────────────────
mkdir -p "$OUT_DIR"
echo "--- 编译中 ---"
"$CSC_BIN" -target:library "-out:$(winpath "$OUT")" -nologo -langversion:latest \
            -nostdlib+ -unsafe+ -optimize+ -debug- \
            "${REFS[@]}" "${SRCS[@]}"

[ -f "$OUT" ] || { echo "ERROR: 编译没产出 $OUT" >&2; exit 1; }
echo "BUILD OK -> $OUT ($(stat -c%s "$OUT" 2>/dev/null || echo '?') 字节)"

# ── 部署（可选）────────────────────────────────────────────────────────
if [ "${1:-}" = "--deploy" ] || [ "${1:-}" = "deploy" ]; then
    TARGET="$MOD/Assemblies/$DLL_NAME"
    mkdir -p "$MOD/Assemblies" 2>/dev/null || true
    if cp -f "$OUT" "$TARGET" 2>/dev/null; then
        echo "DEPLOYED -> $TARGET"
    else
        cat >&2 <<EOF
WARN: 没有写 $MOD/Assemblies 的权限（某些沙箱只允许写工作目录）。

手动拷一下：

  cp -f "$OUT" "$TARGET"

EOF
        exit 2
    fi
else
    echo "提示：加 --deploy 参数可顺便拷进本 mod 的 Assemblies/"
fi
