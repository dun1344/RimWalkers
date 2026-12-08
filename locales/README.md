# locales/ 目录说明

## 这里放什么

本模组的全部语言文件。目录结构：

```
locales/
  ChineseSimplified/
    Keyed/          # 界面/信件/提示等 Keyed 文本的 .xml
    DefInjected/    # 覆盖 defs/ 里 Def 的 label / description
  English/
    Keyed/
    DefInjected/
```

`术语表.md` 是译名的唯一来源，不是语言文件，不参与打包。

## ⚠️ 打包时必须改名

**RimWorld 只认模组根目录下的 `Languages/`，不认 `locales/`。**

也就是说，发行前这一步必须做：

```
locales/ChineseSimplified/  →  Languages/ChineseSimplified/
locales/English/            →  Languages/English/
```

`locales/` 这个名字是为了和 `src/ defs/ textures/` 并列好读。目录所有权规则里写的是 `locales/`，所以工作期间都写在 `locales/`，**打包脚本负责搬**。

这一条在打包前如果没人处理，模组进游戏会完全没有中文 —— 且不会报错，只是静默显示英文。**别在发布前忘了。**

## DefInjected 的键名规则

`DefInjected` 里的文件名 = Def 的类型名（`ThingDefs`、`Hediffs` 等，注意是**复数**），内容形如：

```xml
<?xml version="1.0" encoding="utf-8"?>
<LanguageData>
  <MyThing.label>物品名</MyThing.label>
  <MyThing.description>描述文本。</MyThing.description>
</LanguageData>
```

`defs/` 里给 Def 写的 `label` / `description` 是**英文原文**（也是英文版的默认值），`English/DefInjected/` 因此通常只在需要覆盖时才写。

具体 defName 等 [需求.md](../Shared/需求.md) 定了再填，现在目录是空的。
