这里放的是「临时诊断工具」，不是 mod 的功能代码。
========================================================================

【为什么它们在这里，而不是 Source/ 里】

2026-11-01 修「选人界面按『随机』会把男主背景/身份换掉」这个 bug 时，
我连续猜错了四轮（改 XML、拦 PawnGenerator、拦属性 setter、界面兜底），
最后改用「让游戏自己吐答案」：往几个候选入口各挂一个只观察、不改行为的
Harmony 补丁，谁被调用就在日志里留一行。跑一次就看出了真相是
StartingPawnUtility.RandomizeInPlace(Pawn) 返回了一个全新的 Colonist。

bug 已于 2026-11-02 修好（见 Source/Story/Patch_FixRandomize.cs），
这两个文件也就没用了，而且：

  · 它们会在选人界面往日志里写 [MiliraStory-DIAG] 内容，白白刷屏
  · 它们挂的 Harmony 补丁每次都执行一遍，纯浪费性能

所以把它们从 Source/ 移到这里。csc 编译只收 Source/ 下的 .cs，
放在这里就不会被编进 DLL。它们留在 mod 目录里只是**给后来接手的人看**，
说明当时是怎么把问题定位出来的。

【以后遇到类似的「不知道游戏走了哪条代码路径」怎么办】

把这两个文件拷回 Source/Story/，重新编译即可：
    bash /e/DSH WorkShop/_tools/build_milira.sh

然后把 DiagDump.cs 里的 DIAG_ENABLED 确认是 true，
进游戏操作一遍，日志里搜 [MiliraStory-DIAG]。
查完记得再挪出来。

【日志位置】
C:\Users\<用户名>\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Logs\Player.log
