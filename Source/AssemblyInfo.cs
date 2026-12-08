// ═══════════════════════════════════════════════════════════════════════
//  AssemblyInfo.cs — 程序集级别的元数据
// ═══════════════════════════════════════════════════════════════════════
//
//  【这个文件为什么存在】
//  本项目的编译方式是「直接用 Roslyn 的 csc.exe 手动引用游戏目录里的 DLL」，
//  没有走 MSBuild，所以编译器**不会自动生成** TargetFrameworkAttribute。
//
//  而 RimWorld 1.7 换成了 Waylith 引擎（.NET 10 运行时，
//  见 RimWorld.runtimeconfig.json 里的 "tfm": "net10.0"），
//  创意工坊里所有 1.7 的 mod DLL 都带一句：
//      [assembly: TargetFramework(".NETCoreApp,Version=v10.0", ...)]
//
//  没有这句标记，程序集在元数据层面就是个"不知道属于哪个框架"的裸 DLL。
//  Waylith 有一大堆 Lax*（宽容）开关，实际上多半也能加载，
//  但没必要冒险 —— 手动补上这句，让我们的 DLL 和工坊里的 1.7 mod
//  在元数据上**完全一致**，避免将来某个更严格的版本把我们挡在门外。
//
//  【给接手的人】
//  如果你改用正常的方式编译（写 .csproj + dotnet build），
//  那 MSBuild 会自动生成这个 attribute，这时本文件会导致
//  "重复定义"的编译错误 —— 到那时把这个文件删掉即可。
//
//  ═══════════════════════════════════════════════════════════════════════

using System.Runtime.Versioning;

// 声明本程序集面向 .NET 10（Waylith 引擎的运行时）。
// FrameworkDisplayName 只是给人看的名字，不影响加载。
[assembly: TargetFramework(".NETCoreApp,Version=v10.0", FrameworkDisplayName = ".NET 10.0")]
