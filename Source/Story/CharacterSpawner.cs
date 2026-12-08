// ═══════════════════════════════════════════════════════════════════════
//  CharacterSpawner.cs — 女主（米莉拉）的生成器
// ───────────────────────────────────────────────────────────────────────
//  【这个类是干什么的】
//  在剧情推进到"她出现"那一刻，实际地把这个人**造出来**、塞进殖民地，
//  并且保证她每次都是同一个样子。
//
//  【为什么要专门写代码，XML 不够吗】
//  PawnKindDef 能钉死的东西有限。实测结论：
//     能钉：性别、年龄区间、背景故事、强制穿的衣服、发型(HairDef)、发色
//     不能钉：头型 headType、体型 bodyType、以及**米莉拉的发型**
//
//  最后这一条是本次最大的坑：
//  ★ 米莉拉的发型根本不是 HairDef，而是 HAR（Humanoid Alien Races）的
//    bodyAddon 贴图变体。她的 HairDef 只有一个叫 Milira_Null 的"空气发型"，
//    真正的 15 款头发画在 Race_Milira.xml 的 <bodyAddons> 里，
//    由 AlienComp.addonVariants[i] 这个整数数组决定用第几张图。
//    所以 forcedHair 对米莉拉完全无效，只能反射改 addonVariants。
//
//  【反射的手法是从哪抄的】
//  工坊 mod 3741401546 的 SpecialCharacterIdentityUtility.cs 干的就是同一件事，
//  它的注释原话："pin HAR body-addon hair (Wolfein draws hair via alien addons;
//  HairDef should stay HairNull)" —— 和我们遇到的情况一模一样。
//
//  【给接手的人】
//  · 想换女主的发型      → 改 HAIR_VARIANT_INDEX（0~14）
//  · 想换头型            → 改 HEAD_TYPE_NAME（MiliraHead0 ~ MiliraHead5）
//  · 想换发色            → 改 HAIR_COLOR
//  · 想换女主的装备      → 改 HEROINE_GEAR 数组（这些是"造型"，锁定不可换）
//  · 想换男主的出门装备  → 改 HERO_GEAR 数组（不锁定，玩家后期可换更好的）
//  · 想改女主的固定特性  → 改 HEROINE_FIXED_TRAITS 表
//  · 想改男主的固定特性  → 改 HERO_FIXED_TRAITS 表
//  · 两张特性表 / 两张装备表互不影响，按 kindDef 分流（见 xxxByKind 方法）
//  · 想改她的技能兴趣（单火/双火）
//                        → 改 HEROINE_FIXED_PASSIONS（女主）
//                          或 HERO_FIXED_PASSIONS（男主），两张表互不影响
//  · 想改她的技能等级    → 改 Defs/BackstoryDefs/Backstory_TianJiang.xml
//                          里的 <skillGains>（那是 XML，不用重编译）
//  · 想改出场时的伤势    → 改 ApplyMechlinkAndWounds() 顶上那几个常量
//  · 换了别的种族当女主  → 整个类的反射部分都要改（见 PinAlienAppearance）
// ═══════════════════════════════════════════════════════════════════════

using System;
using System.Collections.Generic;
using System.Reflection;
using Verse;
using RimWorld;
using UnityEngine;   // Color（发色）在这个命名空间里

namespace MiliraStory.Story
{
    /// <summary>
    /// 女主（米莉拉）生成器。全部是静态方法，没有状态 —— 因此不存在"串档"问题。
    /// </summary>
    public static class CharacterSpawner
    {
        // ══════════════════════════════════════════════════════════════
        //  女主的"长相参数" —— 想改她长什么样，改这几个常量
        // ══════════════════════════════════════════════════════════════

        /// <summary>女主的角色模板（定义在 Defs/PawnKindDefs/PawnKind_TianJiang.xml）</summary>
        public const string HEROINE_KIND = "TianJiang_Heroine";

        /// <summary>名字三段：名 / 昵称 / 姓。米莉拉是希腊风命名，这里取"塞琳·拉菲埃尔"</summary>
        public const string HEROINE_NAME_FIRST = "塞琳";
        public const string HEROINE_NAME_NICK  = "塞琳";
        public const string HEROINE_NAME_LAST  = "拉菲埃尔";

        /// <summary>
        /// 头型。米莉拉本体提供 MiliraHead0 ~ MiliraHead5 六种。
        /// MiliraHead0 是最标准的一号脸，换别的只要改这个字符串。
        /// </summary>
        public const string HEAD_TYPE_NAME = "MiliraHead0";

        /// <summary>
        /// 发型变体序号。米莉拉的头发贴图有 15 套（MiliraHair、MiliraHair1~14），
        /// 序号从 0 开始，所以合法范围是 0~14。
        /// 这里选 3 号 —— 长发、带一点垂到肩侧的层次，配精灵感比较合适。
        /// </summary>
        public const int HAIR_VARIANT_INDEX = 3;

        /// <summary>
        /// 呆毛（ahoge）变体序号。贴图有 Ahoge1~3，序号 0~2。
        /// 设成 -1 表示不动它（保持随机生成的结果）。
        /// </summary>
        public const int AHOGE_VARIANT_INDEX = 1;

        /// <summary>发色：极浅的冷银紫，接近米莉拉在设定里的白发感</summary>
        public static readonly Color HAIR_COLOR = new Color(0.93f, 0.90f, 0.96f);

        /// <summary>
        /// ★ 2026-11-01 补：【头型变体号】—— 这才是 HAR 真正用来选脸的字段。
        ///
        /// 【踩过的坑，务必看懂】
        ///   之前只设了 pawn.story.headType = "MiliraHead0"，以为脸就固定了。
        ///   这对米莉拉**无效**。原因：HAR 的种族如果在 alienPartGenerator 里
        ///   写了 &lt;headTypes&gt; 列表（米莉拉写了 MiliraHead0~5 六个），
        ///   那么渲染时用的是 AlienComp.headVariant 这个**整数下标**，
        ///   直接去 headTypes 列表里取，**完全不看 story.headType**。
        ///   结果就是：story.headType 被我们改了，脸上却还是随机那一个。
        ///
        ///   MiliraHead0 在 Race_Milira.xml 的 &lt;headTypes&gt; 里排第 0 个，
        ///   所以这里填 0。要换脸就改这个数字（0~5）。
        /// </summary>
        public const int HEAD_VARIANT_INDEX = 0;

        /// <summary>
        /// ★ 2026-11-01 补：光环变体号。贴图有 16 套
        /// （MiliraHalo 基础款 + MiliraHalo1~15），序号 0~15。
        /// 光环本来是随机的，跑起来会看到头顶那圈东西忽大忽小、花纹忽变。
        /// </summary>
        public const int HALO_VARIANT_INDEX = 0;

        /// <summary>
        /// ★ 2026-11-01 补：光环颜色。
        /// 米莉拉的 halo 色通道有 5 组随机选项
        /// （靓蓝 RGB(218,254,252) / 浅黄 RGB(255,247,161) /
        ///   RGB(218,210,220)~RGB(218,255,255) / RGB(210,210,150)~RGB(255,255,150) /
        ///   RGB(240,140,150)~RGB(255,210,150)），
        /// 不钉的话每次开局光环颜色都不一样。这里选冷银白，配她的银紫发。
        /// </summary>
        public static readonly Color HALO_COLOR = new Color(0.86f, 0.94f, 1.00f);

        // ══════════════════════════════════════════════════════════════
        //  女主的装备清单 —— 完全按用户提供的截图来
        // ══════════════════════════════════════════════════════════════
        //  每一项：defName / 中文说明 / 品质（null = 无品质概念）/ 是否用日盘钢材质
        //
        //  【关于材质】只有 <stuffCategories> 里写了 Metallic 的装备才能指定金属材质。
        //  截图里"日盘钢米莉拉代达罗斯之冠/战甲"就是这个意思 —— 用日盘钢打造。
        //  其他几件没有材质概念，传了反而会出错，所以写 false。

        private class GearEntry
        {
            public string defName;
            public string note;
            public QualityCategory? quality;

            /// <summary>
            /// 制作材质的 defName（例如日盘钢 Milira_SunPlateSteel、玻璃钢 Plasteel）。
            /// 写 null = 这件装备没有材质概念。
            ///
            /// ⚠ 不是所有装备都能指定材质：只有 def 的 &lt;stuffCategories&gt; 里
            ///   列了对应大类（Metallic / Fabric / Leathery …）才能指定，
            ///   否则 ThingMaker.MakeThing 会直接抛异常。
            /// </summary>
            public string stuffDefName;

            public GearEntry(string defName, string note, QualityCategory? quality, string stuffDefName)
            {
                this.defName = defName;
                this.note = note;
                this.quality = quality;
                this.stuffDefName = stuffDefName;
            }
        }

        /// <summary>
        /// 女主的装备清单 —— **锁定**的（玩家后期无法手动换掉）。
        /// 造型要对得上立绘，所以这些衣服穿上就锁死了。
        /// </summary>
        private static readonly GearEntry[] HEROINE_GEAR = new GearEntry[]
        {
            // ── 衣着（order 重要：先穿里面的，再穿外面的，避免被 Wear 顶掉）──

            // 战甲：覆盖 Torso/Legs/Arms/Neck/Shoulders/Feet/Hands/翅膀，最里面一层
            new GearEntry("Milira_DaedalusArmor", "日盘钢代达罗斯战甲", QualityCategory.Legendary, SUN_PLATE_STEEL_DEF),
            // 之翼：Belt 层，覆盖 Torso
            new GearEntry("Milira_DaedalusWings", "代达罗斯之翼", null, null),
            // 挂坠：Middleware 层，覆盖颈部
            new GearEntry("Milira_PsychicDefensePendant", "心灵防护挂坠", null, null),
            // 超算背包：Belt 层，覆盖 Waist（和翅膀不同部位，可以共存）
            new GearEntry("Milira_SupercomputingPack", "超算背包", null, null),
            // 通感仪：覆盖 UpperHead
            new GearEntry("Milira_SynesthesiaHeadset", "机械通感仪", null, null),
            // 之冠：覆盖 FullHead（和通感仪不同部位组，可以共存）
            new GearEntry("Milira_DaedalusHelmet", "日盘钢代达罗斯之冠", QualityCategory.Legendary, SUN_PLATE_STEEL_DEF),
            // 浮游平台：特殊渲染节点，不是普通衣服，但同样是 ThingDef
            new GearEntry("Milira_CombatDrone_MechControlUnit", "浮游平台：机控单元", null, null),

            // ── 武器 ──
            new GearEntry("Milira_PlasmaRifle", "离子步枪", QualityCategory.Legendary, null),
        };

        /// <summary>
        /// 男主的出门装备 —— **不锁定**（locked: false）。
        /// 他的造型不需要对任何立绘，玩家后期完全可以换更好的，所以这里只是"开局送一套"。
        ///
        /// 【清单来源】用户 2026-11-04 给的截图，六件全是传奇级：
        ///   玻璃钢防弹头盔 / 敲击兽皮衬衫 / 防弹背心 / 防弹夹克 / 烟罐背包 / 防弹裤
        ///
        /// 【为什么顺序是这样】
        ///   RimWorld 的衣服按"层"叠穿，同一个部位同层的会互相顶掉。
        ///   所以必须从里往外穿：OnSkin（衬衫、裤子）→ Middle（背心）
        ///   → Shell（夹克）→ Belt（背包）→ Overhead（头盔）。
        ///   顺序写反了，后面那件 Wear 会把前面那件挤下来。
        /// </summary>
        private static readonly GearEntry[] HERO_GEAR = new GearEntry[]
        {
            // 衬衫：OnSkin 层，布料/皮革材质 → 敲击兽皮（Leather_Thrumbo）
            new GearEntry("Apparel_CollarShirt", "敲击兽皮衬衫", QualityCategory.Legendary, "Leather_Thrumbo"),
            // 防弹裤：OnSkin + Middle 层，覆盖 Legs（和衬衫不同部位，可以共存）
            new GearEntry("Apparel_FlakPants", "防弹裤", QualityCategory.Legendary, null),
            // 防弹背心：Middle 层，覆盖 Torso/Neck
            new GearEntry("Apparel_FlakVest", "防弹背心", QualityCategory.Legendary, null),
            // 防弹夹克：Shell 层，覆盖 Torso/Neck/Shoulders/Arms
            new GearEntry("Apparel_FlakJacket", "防弹夹克", QualityCategory.Legendary, null),
            // 烟罐背包：Belt 层，覆盖 Waist
            new GearEntry("Apparel_SmokepopBelt", "烟罐背包", QualityCategory.Legendary, null),
            // 防弹头盔：Overhead 层，金属材质 → 玻璃钢（Plasteel）
            new GearEntry("Apparel_AdvancedHelmet", "玻璃钢防弹头盔", QualityCategory.Legendary, "Plasteel"),
        };

        /// <summary>战甲要用的材质 Def（日盘钢）</summary>
        public const string SUN_PLATE_STEEL_DEF = "Milira_SunPlateSteel";


        // ══════════════════════════════════════════════════════════════
        //  女主的固定特性 —— 想改她的性格/天赋，改这张表
        // ══════════════════════════════════════════════════════════════
        //
        //  【这一段在解决什么问题】
        //  游戏生成一个角色时，会按概率随机塞几个特性（Traits）进来，
        //  每次开新档抽到的都不一样。我们要的是**她永远是这 9 个特性，
        //  一个不多一个不少**。
        //
        //  【为什么不用 XML 里的 forcedTraits】
        //  PawnKindDef 有 <forcedTraits> 字段，但它只负责"额外塞进去"，
        //  **不会阻止游戏再随机补几个其他特性**。实测还会出现
        //  "随机抽到一个和强制特性冲突的，两个都没加上"的情况。
        //  所以这里改成代码处理：先把随机出来的全清掉，再挨个装上去。
        //  这是唯一能保证"一定生成、且不会多出别的"的做法。
        //
        //  【每一行的意思】
        //  第一个参数 = TraitDef 的 defName（游戏内部的名字，别改成中文）
        //  第二个参数 = 等级（degree）。原版有种特性分好几个档，
        //               比如"美貌"有 pretty(1) / beautiful(2)，
        //               "意志"有 steadfast(1) / iron-willed(2)。
        //               不分档的特性写 0 就行。
        //  第三个参数 = 中文名，只是为了出错时日志好读，不参与游戏逻辑。
        //
        //  【想加/删特性】直接增删下面这行 new FixedTrait(...)，中文名随便写，
        //                defName 和 degree 必须对。
        //  【某个 DLC 没装怎么办】放心，找不到的 Def 会打一条警告然后跳过，
        //                不会让整个生成流程崩掉。
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// 一条固定特性：Def 名字 + 等级 + 中文备注。
        ///
        /// 【为什么要包一层小结构体】直接用字符串数组不好表达"等级"，
        /// 这里把三样东西绑在一起，下面那张表看起来就像一张清单。
        /// </summary>
        public struct FixedTrait
        {
            /// <summary>TraitDef 的 defName，例如 "Tough"（坚韧）</summary>
            public readonly string defName;

            /// <summary>等级。不分档的特性写 0；"乐天派"这种分档的写 2</summary>
            public readonly int degree;

            /// <summary>中文名，只用于日志和报错提示</summary>
            public readonly string displayName;

            public FixedTrait(string defName, int degree, string displayName)
            {
                this.defName = defName;
                this.degree = degree;
                this.displayName = displayName;
            }
        }

        /// <summary>
        /// 女主**必须**拥有的特性，按显示顺序排（游戏里特性栏的顺序和这里一致）。
        ///
        /// 【当前设定 —— 2026-11-04 按用户给的截图换了这一套】
        ///   PerfectMemory  博闻强识  —— 技能永不衰退
        ///                               （Anomaly 异象 DLC 的特性，没装会跳过）
        ///   Beauty         沉鱼落雁  —— 容貌出众（degree 2 是最高档）
        ///   SpeedOffset    疾步如飞  —— 移动速度加成（degree 2）
        ///   FastLearner    速学者    —— 学习速度加成
        ///   HAR_Xenophobia Xenophile —— "亲外"，人类外星种族框架（HAR）提供的特性，
        ///                               degree -1 才是亲外那一档（-1=xenophile，1=xenophobe）
        ///   Abrasive       直来直去  —— 想到什么说什么，社交上不讨喜
        ///                               （配合"冷漠高傲的天使"这个设定）
        ///
        /// ⚠ 别按中文名去找 defName —— 汉化文件和 defName 是两回事。
        ///   想加新特性：进游戏开开发者模式，或者翻 Defs/TraitDefs 里的
        ///   <defName> 标签。
        /// </summary>
        public static readonly FixedTrait[] HEROINE_FIXED_TRAITS = new FixedTrait[]
        {
            new FixedTrait("PerfectMemory",  0, "博闻强识"),
            new FixedTrait("Beauty",         2, "沉鱼落雁"),
            new FixedTrait("SpeedOffset",    2, "疾步如飞"),
            new FixedTrait("FastLearner",    0, "速学者"),
            new FixedTrait("HAR_Xenophobia", -1, "Xenophile（亲外）"),
            new FixedTrait("Abrasive",       0, "直来直去"),
        };

        /// <summary>
        /// 男主**必须**拥有的特性，按显示顺序排。
        ///
        /// 【当前设定 —— 2026-11-04 按用户给的截图】
        ///   HAR_Xenophobia  Xenophile   —— 亲外（degree -1 才是亲外那一档）
        ///   Kind            善良       —— 待人温和
        ///   Tough           坚韧       —— 受到的伤害减半
        ///   Nerves          意志如钢   —— 心理承受力极强（degree 2 最高档）
        ///   Industriousness 工作狂     —— 工作速度 +35%（degree 2 最高档）
        ///   QuickSleeper    高效睡眠   —— 睡得少、回得快
        ///   Immunity        超免疫者   —— 抗病强（⚠ degree **1** 才是 super-immune，
        ///                                  -1 是 sickly 体弱多病，别写反）
        ///   Recluse         隐居者     —— Biotech DLC 的特性，独处更舒服（没装会跳过）
        ///   Ascetic         苦行者     —— 不在乎物质享受
        ///   NaturalMood     乐天派     —— 心情天生比别人好（degree 2 最高档）
        ///
        /// 【和女主那张表什么关系】
        ///   两张表完全独立。分流在 SetFixedTraitsByKind(Pawn) 里，
        ///   没有把名字写死在别处 —— 新剧本换角色时只在 switch 里加 case。
        /// </summary>
        public static readonly FixedTrait[] HERO_FIXED_TRAITS = new FixedTrait[]
        {
            new FixedTrait("HAR_Xenophobia",  -1, "Xenophile（亲外）"),
            new FixedTrait("Kind",             0, "善良"),
            new FixedTrait("Tough",            0, "坚韧"),
            new FixedTrait("Nerves",           2, "意志如钢"),
            new FixedTrait("Industriousness",  2, "工作狂"),
            new FixedTrait("QuickSleeper",     0, "高效睡眠"),
            new FixedTrait("Immunity",         1, "超免疫者"),
            new FixedTrait("Recluse",          0, "隐居者"),
            new FixedTrait("Ascetic",          0, "苦行者"),
            new FixedTrait("NaturalMood",      2, "乐天派"),
        };


        // ══════════════════════════════════════════════════════════════
        //  主入口：把女主造出来并放进殖民地
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// 生成女主并加入玩家殖民地。
        /// 返回生成出来的 Pawn；失败时返回 null（并打日志，不会崩游戏）。
        /// </summary>
        /// <param name="map">放在哪张地图。传 null 则用玩家主基地</param>
        /// <param name="near">落点附近的位置（一般传男主的位置，让她出现在主角身边）</param>
        public static Pawn SpawnHeroine(Map map, IntVec3? near = null)
        {
            if (map == null) map = Find.AnyPlayerHomeMap;
            if (map == null)
            {
                Log.Error("[MiliraStory] 生成女主失败：找不到玩家地图。");
                return null;
            }

            // ── 第 1 步：找到角色模板 ──
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail(HEROINE_KIND);
            if (kind == null)
            {
                Log.Error("[MiliraStory] 生成女主失败：找不到 PawnKindDef '" + HEROINE_KIND
                        + "'。请确认 Defs/PawnKindDefs/PawnKind_TianJiang.xml 已加载，"
                        + "且米莉拉（Ancot.MiliraRace）已启用。");
                return null;
            }

            // ── 第 2 步：生成 ──
            // PawnGenerationRequest 的参数说明：
            //   kind                 角色模板
            //   faction              生成时就归玩家派系
            //   PawnGenerationContext.NonPlayer
            //                        用 NonPlayer 是因为"玩家派系的人"也算 NonPlayer 上下文；
            //                        用 Player 上下文会走开局小人的特殊生成路径（不合适）
            //   tile                 地块（影响异种/装备的随机，这里跟着地图走）
            //   forceGenerateNewPawn 强制新建，不复用对象池
            PawnGenerationRequest req = new PawnGenerationRequest(
                kind,
                Faction.OfPlayer,
                PawnGenerationContext.NonPlayer,
                map.Tile,
                forceGenerateNewPawn: true,
                // ★ 2026-11-01 修：日志里出现
                //   ERROR Tried 300 times to generate age for 塞琳
                //   原因是"随机年龄"这条路在她的种族/异种约束下凑不出合法值，
                //   游戏会重试 300 次然后放弃。直接把年龄定死就绕过了整段逻辑。
                //
                // ★ 2026-11-01 再修：年龄从 92 改成 150。
                //   米莉拉是长寿种族（本体 ageGenerationCurve 的分布峰值在
                //   150~200 岁，75 岁才开始被生成，300 岁是上限），
                //   在她们的尺度里 92 岁相当于人类"刚成年没几年"。
                //   这条剧情线后面要写亲密关系，把女主放在
                //   "已经活了一百五十年、当过多年巡天者"的位置上，
                //   叙事和设定都更站得住。
                //
                // 【想改年龄就改这里 + XML】这里和
                // Defs/PawnKindDefs/PawnKind_TianJiang.xml 里 TianJiang_Heroine
                // 的 minGenerationAge(145) / maxGenerationAge(160) 要一起改，
                // 这个数字必须落在那两个之间，否则又会回到"重试 300 次"的老问题。
                fixedBiologicalAge: 150f,
                fixedChronologicalAge: 150f);

            Pawn pawn = null;
            try
            {
                pawn = PawnGenerator.GeneratePawn(req);
            }
            catch (Exception e)
            {
                Log.Error("[MiliraStory] 生成女主时抛异常：" + e);
                return null;
            }

            if (pawn == null)
            {
                Log.Error("[MiliraStory] 生成女主失败：PawnGenerator 返回 null。");
                return null;
            }

            // ── 第 3 步：改名 ──
            // 注意：**必须在生成之后立刻改**，否则后面的对话框里引用到的是随机名。
            pawn.Name = new NameTriple(HEROINE_NAME_FIRST, HEROINE_NAME_NICK, HEROINE_NAME_LAST);

            // ── 第 4、5 步（外观/装备）挪到 Spawn 之后，见下方 ──
            // ★ 2026-11-01 修：原来是在 Spawn 之前调 PinAppearance，
            //   日志里报「AlienComp.addonVariants 为 null，发型无法固定」。
            //   原因：HAR 的 AlienComp 要等到小人被放进地图
            //   （PostSpawnSetup）之后才会把 addonVariants 列表填出来，
            //   Spawn 之前这个字段还是 null，反射拿到的就是 null。
            //   所以顺序改成：先 Spawn，再改外观、再穿装备。

            // ── 第 6 步：放进地图 ──
            // 落点策略：优先放在男主身边 3 格内；找不到就放地图中心。
            IntVec3 spot = map.Center;
            if (near.HasValue && near.Value.IsValid)
            {
                IntVec3 found;
                if (CellFinder.TryFindRandomReachableNearbyCell(
                        near.Value, map, 3f, TraverseParms.For(TraverseMode.PassDoors),
                        null, null, out found))
                {
                    spot = found;
                }
                else if (near.Value.InBounds(map))
                {
                    // 退而求其次：就放在指定格子上（哪怕有点挤）
                    spot = near.Value;
                }
            }

            try
            {
                GenSpawn.Spawn(pawn, spot, map, Rot4.Random);
            }
            catch (Exception e)
            {
                Log.Error("[MiliraStory] 女主出场（Spawn）时抛异常：" + e);
                return null;
            }

            // ── 第 4 步：固定外观（必须在 Spawn 之后，理由见上）──
            PinAppearance(pawn);

            // ── 第 5 步：穿装备 ──
            // 【2026-11-01 修】这一行之前在一次改动里被误删了，
            // 日志里表现为「女主生成了但身上什么都没有」（衣服、武器全不见）。
            // 千万不要再删掉它。
            ApplyGear(pawn);

            // ── 第 5.5 步：固定特性（2026-11-02 新增）──
            // 【为什么放在穿装备之后】不影响结果，但这里离"她还是个白板"最近：
            //   越早把随机特性洗掉，后面任何逻辑都不会读到"她莫名其妙很暴躁"
            //   这种和人物设定不符的随机值。
            // 【会做什么】清空游戏随机塞给她的特性，然后按 FIXED_TRAITS
            //   一张不落地装上去。详见 SetFixedTraits 的注释。
            SetFixedTraits(pawn);

            // ── 第 5.6 步：固定技能兴趣（2026-11-03 新增）──
            // 【和上一步的区别】
            //   第 5.5 步管的是"特性"（乐天派、坚韧这些标签）；
            //   这一步管的是"技能的兴致"（智识双火、手工单火、射击单火）。
            //   两件事在游戏里完全是两套系统，互不影响。
            // 【为什么在这里】和特性同理 —— 越早洗掉游戏随机点出来的火，
            //   后面就不存在"她怎么突然对格斗双火"这种跑偏。
            // 【注意】这一步只改兴趣，**不改技能等级**；
            //   等级是 Defs/BackstoryDefs/Backstory_TianJiang.xml 里的
            //   <skillGains> 给的，两边分工不同，别混。
            SetFixedPassions(pawn);

            // ── 第 6.5 步：机控中枢 + 倒地伤口（2026-11-02 新增）──
            // 【这一步在干什么】让她出场时就"躺在地上"：
            //   脑部一个机控中枢、双腿全是割伤（走不动 → 游戏判定倒地）、
            //   躯干和翅膀上再补几处伤。
            // 【为什么必须放在 Spawn 之后】倒地的判定和 Moving 容量都依赖
            //   一个已经"在地图上"的小人；Spawn 之前 health 缓存还没建好，
            //   读到的容量不准。
            // 【想调伤势轻重】改 ApplyMechlinkAndWounds 上面那几个常量。
            ApplyMechlinkAndWounds(pawn);

            // ── 第 6.6 步：按背景补齐技能等级（2026-11-03 新增）──
            // 【这一步在干什么】把 Defs/BackstoryDefs/Backstory_TianJiang.xml 里
            //   写的 <skillGains>（智识 +5/+6、射击 +3/+5 这些）真正落到她身上。
            // 【为什么不能省】背景里的技能加成只在角色生成那一瞬间应用一次；
            //   可我们是靠补丁"事后强制换背景"的，游戏可能已经按一个错误的
            //   随机背景算完了技能，换完背景等级不会自动跟着变。
            //   这一步是"只补不压"的幂等实现，重复调也不会翻倍。
            // 【想改加多少】改那个 XML 就行，不用动这里的代码。
            EnsureBackstorySkillLevels(pawn);

            // ── 第 7 步：确保归玩家派系 ──
            // 米莉拉的 Milira_Faction 有 <permanentEnemyToEveryoneExcept> 设定，
            // 全局对玩家永久敌对。所以这里显式 SetFaction 一次，绕开那个设定。
            // 否则她会一出生就被自己的新殖民者当成敌人打。
            if (pawn.Faction != Faction.OfPlayer)
            {
                pawn.SetFaction(Faction.OfPlayer, null);
            }

            // ── 第 8 步：给个喜讯，让玩家知道人到了 ──
            Messages.Message(
                "MiliraStory_HeroineArrived".Translate(pawn.LabelShort),
                new LookTargets(pawn),
                MessageTypeDefOf.PositiveEvent,
                false);

            Log.Message("[MiliraStory] 女主已生成并加入殖民地：" + pawn.Name.ToStringFull
                      + "（" + pawn.GetUniqueLoadID() + "）");

            return pawn;
        }


        // ══════════════════════════════════════════════════════════════
        //  外观固定
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// 把她钉成同一个样子：头型、发型、发色。
        ///
        /// 【为什么体型不用管】米莉拉的 alienPartGenerator 里 bodyTypes 只有
        /// Female / Baby / Child 三个，成年米莉拉天然就是 Female，无需干预。
        ///
        /// 【为什么肤色不用管】米莉拉的 skin 色通道第一个选项就是
        /// RGBA(255,255,255)，权重 100，实际上永远是纯白。
        /// </summary>
        public static void PinAppearance(Pawn pawn)
        {
            if (pawn == null || pawn.story == null) return;

            // ── 头型 ──
            // 米莉拉有 MiliraHead0 ~ MiliraHead5 六种脸，随机生成会变。
            // 这里硬钉成 HEAD_TYPE_NAME。
            HeadTypeDef head = DefDatabase<HeadTypeDef>.GetNamedSilentFail(HEAD_TYPE_NAME);
            if (head != null)
            {
                pawn.story.headType = head;
            }
            else
            {
                Log.Warning("[MiliraStory] 找不到头型 '" + HEAD_TYPE_NAME
                          + "'，她的脸会保持随机。可能是米莉拉版本变了。");
            }

            // ── 发色 ──
            // story.HairColor 只影响"逻辑上的发色"，米莉拉的头发是 bodyAddon
            // 画的，还得同步给 HAR 的 hair 色通道（见下面 PinAlienAppearance）。
            pawn.story.HairColor = HAIR_COLOR;

            // ── 发型（HAR bodyAddon 变体）──
            // 这是最关键的一步，米莉拉的发型不走 HairDef。
            PinAlienAppearance(pawn);

            // ── 刷新贴图 ──
            // 改完外观必须让渲染器重建贴图，否则屏幕上还是旧样子，
            // 要等下一次换装/受伤才会刷新。
            if (pawn.Drawer != null && pawn.Drawer.renderer != null)
            {
                pawn.Drawer.renderer.SetAllGraphicsDirty();
            }
        }

        /// <summary>
        /// 通过反射改 HAR 的 AlienComp，把发型/呆毛钉成固定变体，并同步发色通道。
        ///
        /// 【为什么要反射】我们的 mod 不引用 HAR 的程序集（AlienRace.dll）——
        /// 引用了就变成"必须装 HAR 才能启动"，而米莉拉本身已经帮我们保证了 HAR 存在。
        /// 用反射可以在没有 HAR 的情况下安全地什么都不做。
        ///
        /// 【HAR 的相关成员】（已核实存在于 AlienRace.dll 1.7 版）
        ///   类型      AlienRace.AlienPartGenerator+AlienComp
        ///   字段      addonVariants            List&lt;int&gt;，每个 bodyAddon 一个整数
        ///   方法      RegenerateAddonsForced() 改完变体后必须调用它重建
        ///   方法      OverwriteColorChannel(string, Color?, Color?)
        /// </summary>
        private static void PinAlienAppearance(Pawn pawn)
        {
            // 找 AlienComp —— 它是挂在 Pawn 的 comp 列表上的，不是继承关系
            ThingComp alienComp = FindAlienComp(pawn);
            if (alienComp == null)
            {
                // 没有 HAR → 米莉拉根本不会存在，能走到这里说明是自定义种族。
                // 不是错误，静静跳过即可。
                return;
            }

            Type alienCompType = alienComp.GetType();

            // ── ① 拿 addonVariants 字段 ──
            FieldInfo variantsField = alienCompType.GetField(
                "addonVariants",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            if (variantsField != null)
            {
                // 取出 List<int>。注意要用 IList 接，因为泛型参数类型在运行时才知道
                System.Collections.IList variants =
                    variantsField.GetValue(alienComp) as System.Collections.IList;

                // ★ 2026-11-01 加兜底：正常情况（Spawn 之后）这里不会是 null，
                //   但万一 HAR 的某个版本懒初始化，就自己造一个等长列表填 0。
                //   不做这一步的话下面的"为 null 就跳过"等于宣布发型固定失效。
                if (variants == null)
                {
                    int addonCount = GetBodyAddonCount(alienCompType, alienComp);
                    if (addonCount > 0)
                    {
                        List<int> fresh = new List<int>(addonCount);
                        for (int i = 0; i < addonCount; i++) fresh.Add(0);
                        variantsField.SetValue(alienComp, fresh);
                        variants = fresh;
                        Log.Message("[MiliraStory] addonVariants 原本为 null，"
                                  + "已按 bodyAddons 数量(" + addonCount + ")新建。");
                    }
                }

                if (variants != null)
                {
                    // ── ② 按名字找到每个 bodyAddon 的下标 ──
                    // 米莉拉的 bodyAddons 顺序是：
                    //   0 = milira halo      （光环，不可自定义）
                    //   1 = milira highlight （战斗高光）
                    //   2 = milira ahoge     （呆毛，可自定义）
                    //   3 = milira hair      （头发，可自定义）
                    //   4 = milira hair BG   （发背层，自动跟随 3）
                    // 用名字匹配而不是硬编码下标，这样米莉拉以后加字段也不会错位。
                    int hairIndex  = FindBodyAddonIndex(alienCompType, alienComp, variants.Count, "milira hair");
                    int ahogeIndex = FindBodyAddonIndex(alienCompType, alienComp, variants.Count, "milira ahoge");
                    // ★ 2026-11-02 补：光环也有 16 套贴图，是随机的，要一起钉
                    int haloIndex  = FindBodyAddonIndex(alienCompType, alienComp, variants.Count, "milira halo");

                    // ── ③ 写入想要的变体号 ──
                    if (hairIndex >= 0 && hairIndex < variants.Count)
                    {
                        variants[hairIndex] = ClampVariant(HAIR_VARIANT_INDEX, variants[hairIndex]);
                    }
                    if (ahogeIndex >= 0 && ahogeIndex < variants.Count && AHOGE_VARIANT_INDEX >= 0)
                    {
                        variants[ahogeIndex] = ClampVariant(AHOGE_VARIANT_INDEX, variants[ahogeIndex]);
                    }
                    if (haloIndex >= 0 && haloIndex < variants.Count && HALO_VARIANT_INDEX >= 0)
                    {
                        variants[haloIndex] = ClampVariant(HALO_VARIANT_INDEX, variants[haloIndex]);
                    }

                    // 写回去（IList 是引用类型，理论上不写回也生效，
                    // 但为了保险起见显式 SetValue 一次）
                    variantsField.SetValue(alienComp, variants);
                }
                else
                {
                    Log.Warning("[MiliraStory] AlienComp.addonVariants 为 null，发型无法固定。");
                }
            }
            else
            {
                Log.Warning("[MiliraStory] 在 AlienComp 上找不到 addonVariants 字段，"
                          + "发型无法固定。可能是 HAR 更新改了字段名。");
            }

            // ── ③-b 钉「脸」：HAR 的 headVariant 字段 ──
            // 【为什么需要这一步】上面 PinAppearance 已经设了 pawn.story.headType，
            //   但 HAR 渲染时根本不看它 —— 它用 AlienComp.headVariant 这个整数下标
            //   去 Race_Milira.xml 的 <headTypes> 有序列表里取脸。
            //   不写这个字段的话，story.headType 改了也没用，脸上还是随机那张，
            //   于是「眼睛/瞳孔颜色」看起来每次都不同（其实眼睛颜色是画在头型贴图里的）。
            PinHeadVariant(alienComp, alienCompType);

            // ── ④ 让它按新变体重建贴图 ──
            MethodInfo regen = alienCompType.GetMethod(
                "RegenerateAddonsForced",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null,
                Type.EmptyTypes,   // 无参数重载
                null);

            if (regen != null)
            {
                try
                {
                    regen.Invoke(alienComp, null);
                }
                catch (Exception e)
                {
                    Log.Warning("[MiliraStory] 调用 RegenerateAddonsForced 失败：" + e.Message);
                }
            }

            // ── ⑤ 同步发色到 HAR 的 hair 色通道 ──
            // 不这么做的话，头发画的还是随机出来那个颜色，
            // 只有游戏内 UI 上显示的发色是我们设的，会不一致。
            TryOverwriteColorChannel(alienComp, alienCompType, "hair", HAIR_COLOR);

            // ── ⑥ 同步光环颜色 ──
            // halo 通道有 5 组随机配色（靓蓝/浅黄/紫白渐变/黄白渐变/粉橙渐变），
            // 不钉的话每次开局头顶那圈光颜色都不一样。
            TryOverwriteColorChannel(alienComp, alienCompType, "halo", HALO_COLOR);
        }

        /// <summary>
        /// 钉住 HAR 的「第几张脸」—— 反射写 AlienComp.headVariant（int）。
        ///
        /// 【这是「瞳孔颜色不固定」的真正原因】
        ///   MiliraHead0~5 六张脸是六张**不同的贴图**，眼睛（虹膜+瞳孔）是画死在
        ///   贴图里的颜色，不是运行时上色。所以只要脸是随机的，眼睛的颜色/形状
        ///   就跟着随机。HAR 用 headVariant 选脸，完全无视 story.headType，
        ///   因此必须直接写这个字段。
        /// </summary>
        private static void PinHeadVariant(object alienComp, Type alienCompType)
        {
            FieldInfo f = alienCompType.GetField(
                "headVariant",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            if (f == null)
            {
                Log.Warning("[MiliraStory] AlienComp 上没有 headVariant 字段，"
                          + "女主的脸会保持随机。可能是 HAR 更新改了字段名。");
                return;
            }

            try
            {
                f.SetValue(alienComp, HEAD_VARIANT_INDEX);
            }
            catch (Exception e)
            {
                Log.Warning("[MiliraStory] 写入 headVariant 失败（不影响运行）：" + e.Message);
            }
        }

        /// <summary>把一个变体号夹到合法范围内（防止米莉拉以后减少发型数量导致越界）</summary>
        private static int ClampVariant(int wanted, object current)
        {
            if (wanted < 0) return 0;
            // 上一层的值可能是任意正整数，这里只做"非负"保护。
            // 真正的越界保护由 HAR 的 GetPathFromVariant 内部处理（它会取模）。
            return wanted;
        }

        /// <summary>
        /// 反射 OverwriteColorChannel(string channel, Color? first, Color? second)。
        ///
        /// 【坑】参数类型是 Color?（可空 Color），不是 Color。
        /// 反射装箱时如果传的是 Color 而不是 Color?，Invoke 会抛
        /// ArgumentException（类型不匹配）。所以这里显式转成 Color? 再装箱。
        /// </summary>
        private static void TryOverwriteColorChannel(object alienComp, Type alienCompType,
                                                    string channel, Color color)
        {
            MethodInfo m = null;
            MethodInfo[] methods = alienCompType.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name != "OverwriteColorChannel") continue;
                ParameterInfo[] ps = methods[i].GetParameters();
                if (ps.Length == 3 && ps[0].ParameterType == typeof(string))
                {
                    m = methods[i];
                    break;
                }
            }

            if (m == null) return;   // HAR 版本不同，没有这个方法就跳过

            try
            {
                // ★ 关键：先转成 Color? 再装箱，见方法注释
                object[] args = new object[]
                {
                    channel,
                    (Color?)color,     // first
                    (Color?)null       // second（渐变终点，null = 纯色）
                };
                m.Invoke(alienComp, args);
            }
            catch (Exception e)
            {
                Log.Warning("[MiliraStory] 同步发色通道失败（不影响运行）：" + e.Message);
            }
        }

        /// <summary>
        /// 在 Pawn 的 comp 列表里找 HAR 的 AlienComp。
        ///
        /// 【为什么不能让 HAR 的 AlienComp 直接出现在代码里】
        /// 因为我们没引用 AlienRace.dll。用名字匹配类型，才能在"没装 HAR"时
        /// 安静地返回 null 而不是启动就 TypeLoadException。
        /// </summary>
        private static ThingComp FindAlienComp(Pawn pawn)
        {
            if (pawn == null || pawn.AllComps == null) return null;

            for (int i = 0; i < pawn.AllComps.Count; i++)
            {
                ThingComp comp = pawn.AllComps[i];
                if (comp == null) continue;
                // 类型全名判断，避免误抓同名的别人的类
                string fullName = comp.GetType().FullName;
                if (fullName == "AlienRace.AlienPartGenerator+AlienComp")
                {
                    return comp;
                }
            }
            return null;
        }

        /// <summary>
        /// 取 bodyAddons 列表的长度（也就是 addonVariants 应该有几个元素）。
        /// 反射链和 FindBodyAddonIndex 一样，任何一环失败返回 0。
        /// </summary>
        private static int GetBodyAddonCount(Type alienCompType, object alienComp)
        {
            try
            {
                System.Collections.IList addonList = GetBodyAddonList(alienCompType, alienComp);
                return addonList == null ? 0 : addonList.Count;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// 反射拿到 bodyAddons 列表本体。
        /// 反射链：AlienProps → alienRace → generalSettings → alienPartGenerator → bodyAddons
        /// </summary>
        private static System.Collections.IList GetBodyAddonList(Type alienCompType, object alienComp)
        {
            PropertyInfo propsProp = alienCompType.GetProperty(
                "AlienProps",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (propsProp == null) return null;

            object alienProps = propsProp.GetValue(alienComp);
            if (alienProps == null) return null;

            object alienRace = GetMemberValue(alienProps, "alienRace");
            if (alienRace == null) return null;

            object genSettings = GetMemberValue(alienRace, "generalSettings");
            if (genSettings == null) return null;

            object partGen = GetMemberValue(genSettings, "alienPartGenerator");
            if (partGen == null) return null;

            return GetMemberValue(partGen, "bodyAddons") as System.Collections.IList;
        }

        /// <summary>
        /// 找到指定名字的 bodyAddon 在变体数组里的下标。
        /// 返回 -1 表示没找到（米莉拉改结构了）。
        ///
        /// 反射链：AlienComp.AlienProps → alienRace.generalSettings.alienPartGenerator.bodyAddons
        /// 这一层比较绕，任何一环取不到就返回 -1，不会抛异常。
        /// </summary>
        private static int FindBodyAddonIndex(Type alienCompType, object alienComp,
                                              int variantCount, string addonName)
        {
            try
            {
                System.Collections.IList addonList = GetBodyAddonList(alienCompType, alienComp);
                if (addonList == null) return -1;

                // ── 遍历，按 name 字段匹配 ──
                for (int i = 0; i < addonList.Count && i < variantCount; i++)
                {
                    object addon = addonList[i];
                    if (addon == null) continue;

                    object nameVal = GetMemberValue(addon, "name");
                    string name = nameVal as string;
                    if (name == null) continue;

                    if (string.Equals(name.Trim(), addonName, StringComparison.OrdinalIgnoreCase))
                    {
                        return i;
                    }
                }
            }
            catch (Exception e)
            {
                Log.Warning("[MiliraStory] 解析 bodyAddon 下标失败：" + e.Message);
            }

            return -1;
        }

        /// <summary>
        /// 通用"先找字段、再找属性"的取值助手。
        /// HAR 的数据结构里，同一个值在不同版本可能是字段也可能是属性，
        /// 所以这里两种都试。
        /// </summary>
        private static object GetMemberValue(object obj, string memberName)
        {
            if (obj == null) return null;
            Type t = obj.GetType();

            FieldInfo f = t.GetField(memberName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f != null) return f.GetValue(obj);

            PropertyInfo p = t.GetProperty(memberName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (p != null) return p.GetValue(obj);

            return null;
        }


        // ══════════════════════════════════════════════════════════════
        //  穿装备
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// 给**女主**穿装备 —— 等价于 ApplyGearTable(pawn, HEROINE_GEAR, locked: true)。
        ///
        /// 【locked: true 是什么意思】
        /// Pawn_ApparelTracker.Wear(apparel, dropReplacedApparel, locked) 的第三个参数。
        /// 设成 true 之后，玩家**没法在游戏里手动脱掉/替换**这件衣服，
        /// 衣柜界面里会显示一把锁。这样她的造型就永远对得上立绘。
        /// （黑龙 mod 的 CompOutfitPreset 用的就是这个参数。）
        /// </summary>
        public static void ApplyGear(Pawn pawn)
        {
            ApplyGearTable(pawn, HEROINE_GEAR, true, "女主");
        }

        /// <summary>
        /// 给**男主**穿装备 —— 不锁定，玩家后期随时能换。
        /// 由 StoryProgress.EnforceBackstoryOnPawn 调用（选人界面每帧兜底那条路）。
        /// </summary>
        public static void ApplyHeroGear(Pawn pawn)
        {
            ApplyGearTable(pawn, HERO_GEAR, false, "男主");
        }

        /// <summary>
        /// 按某张清单给小人穿装备。女主、男主共用这一段，只是传的表和 locked 不同。
        ///
        /// 【参数】
        ///   table    —— 用哪张清单（HEROINE_GEAR / HERO_GEAR）
        ///   locked   —— true = 玩家无法手动脱掉（女主造型要固定）；
        ///               false = 普通穿戴，玩家想换就换（男主）
        ///   whoLabel —— 只用于日志的人称
        ///
        /// 【"已经穿好就别再穿"的判断】
        /// 清单里每一件都检查一遍：衣服看 WornApparel 里有没有同 def 的，
        /// 武器看 Primary 是不是同 def。全都有就直接返回，不造东西、不打日志。
        /// 之所以要这一步，是因为男主的装备是从"选人界面每帧兜底"那个补丁里穿的，
        /// 不加这层判断就会每帧造一套新衣服。
        /// </summary>
        private static void ApplyGearTable(Pawn pawn, GearEntry[] table, bool locked, string whoLabel)
        {
            if (pawn == null || table == null || table.Length == 0) return;

            // ── 第一步：全都有了就别动（绝大多数帧走这一支）──
            if (HasAllGear(pawn, table)) return;

            for (int i = 0; i < table.Length; i++)
            {
                GearEntry entry = table[i];
                ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(entry.defName);
                if (def == null)
                {
                    Log.Warning("[MiliraStory] 找不到装备 '" + entry.defName
                              + "'（" + entry.note + "），已跳过。"
                              + "可能是原版/米莉拉版本更新改了 defName。");
                    continue;
                }

                // 已经穿上了就跳过（下面 Wear 会把它顶掉重穿，没必要）
                if (IsGearEquipped(pawn, def)) continue;

                try
                {
                    // ── 决定材质 ──
                    // 只有当 def 自己声明了 stuffCategories 时才能指定材质，
                    // 否则 MakeThing 传了 stuff 会抛异常。
                    ThingDef stuff = null;
                    if (!string.IsNullOrEmpty(entry.stuffDefName)
                        && def.stuffCategories != null && def.stuffCategories.Count > 0)
                    {
                        stuff = DefDatabase<ThingDef>.GetNamedSilentFail(entry.stuffDefName);
                        if (stuff == null)
                        {
                            Log.Warning("[MiliraStory] 找不到材质 '" + entry.stuffDefName
                                      + "'（用于 " + entry.note + "），改用默认材质。");
                        }
                    }

                    // ── 造出来 ──
                    Thing thing = ThingMaker.MakeThing(def, stuff);
                    if (thing == null) continue;

                    // ── 设品质 ──
                    // CompQuality 不是所有装备都有（比如无品质的衣服就没这个 comp）。
                    if (entry.quality.HasValue && thing.TryGetComp<CompQuality>() != null)
                    {
                        CompQuality q = thing.TryGetComp<CompQuality>();
                        q.SetQuality(entry.quality.Value, ArtGenerationContext.Colony);
                    }

                    // ── 分类处理：武器 / 衣服 ──
                    if (thing is Apparel apparel)
                    {
                        pawn.apparel.Wear(apparel, dropReplacedApparel: true, locked: locked);
                    }
                    else if (thing.def.IsWeapon && pawn.equipment != null)
                    {
                        // 武器：先卸掉同槽位的旧武器再装
                        pawn.equipment.AddEquipment(thing as ThingWithComps);
                    }
                }
                catch (Exception e)
                {
                    Log.Warning("[MiliraStory] 给" + whoLabel + "穿 '" + entry.defName
                              + "' 时出错（不影响其他装备）：" + e.Message);
                }
            }
        }

        /// <summary>这一件装备该小人身上是不是已经有了。（衣服查穿戴，武器查手持）</summary>
        private static bool IsGearEquipped(Pawn pawn, ThingDef def)
        {
            if (pawn == null || def == null) return false;

            // 衣服：看身上穿的
            if (pawn.apparel != null && pawn.apparel.WornApparel != null)
            {
                for (int i = 0; i < pawn.apparel.WornApparel.Count; i++)
                {
                    Apparel worn = pawn.apparel.WornApparel[i];
                    if (worn != null && worn.def == def) return true;
                }
            }

            // 武器：看手上拿的
            if (pawn.equipment != null && pawn.equipment.Primary != null
                && pawn.equipment.Primary.def == def)
            {
                return true;
            }

            return false;
        }

        /// <summary>清单里每一件是不是都已经穿戴好了。</summary>
        private static bool HasAllGear(Pawn pawn, GearEntry[] table)
        {
            if (pawn == null || table == null) return false;
            for (int i = 0; i < table.Length; i++)
            {
                ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(table[i].defName);
                // 找不到的 Def 不算"缺"，否则某些 DLC 没装时会永远判定为缺
                if (def == null) continue;
                if (!IsGearEquipped(pawn, def)) return false;
            }
            return true;
        }


        // ══════════════════════════════════════════════════════════════
        //  固定特性（2026-11-02 新增）
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// 把女主身上的特性改成 FIXED_TRAITS 里那一套：**一个不多、一个不少**。
        ///
        /// 【为什么要"先清空再装"】
        /// 游戏在生成角色时会按概率随机塞 2~3 个特性。哪怕我们在 XML 里
        /// 写了 forcedTraits，那也只是"额外再加"，随机的照样还在。
        /// 唯一能保证结果固定不变的做法就是：把随机出来的全删掉，再按表装上。
        ///
        /// 【有没有风险】
        /// 有几个地方要小心，代码里都做了处理：
        ///   · 由**基因**决定的特性（sourceGene != null）不删 ——
        ///     那种特性删掉会和基因对不上，游戏会反复重新同步。
        ///   · 某个 DLC / HAR 没装，找不到 TraitDef → 打一条警告跳过，
        ///     绝不让整个"生成女主"流程崩掉。
        ///   · 万一张表里的两个特性互相冲突（以后加特性时可能发生）→
        ///     用 GainTrait(trait, suppressConflicts: true) 装，
        ///     后装的那个会被标记为"被压制"而不是装不进去。
        ///
        /// 【装完会不会又被随机加回来】
        /// 不会。随机加特性只发生在"生成角色"那一个瞬间（PawnGenerator），
        /// 我们是在生成完成、已经放进地图之后才动手，之后没有任何代码
        /// 会往她身上再塞特性 —— 除非玩家自己用开发者工具加。
        /// </summary>
        public static void SetFixedTraits(Pawn pawn)
        {
            SetFixedTraitsFor(pawn, HEROINE_FIXED_TRAITS, "女主");
        }

        /// <summary>
        /// 按角色模板分流，给对应的人装对应那一套特性。
        ///
        /// 【这是"新剧本接口"的一部分】
        /// 只看 pawn.kindDef.defName，不认名字：
        ///   TianJiang_Hero     → HERO_FIXED_TRAITS
        ///   TianJiang_Heroine  → HEROINE_FIXED_TRAITS
        ///   其它 → 一个字都不动
        /// 以后做新剧本，加新的 PawnKind 时只在这个 switch 里加一个 case。
        ///
        /// 【调用点】
        ///   · 女主：CharacterSpawner.SpawnHeroine 里调（她是我们自己造的）
        ///   · 男主：StoryProgress.EnforceBackstoryOnPawn 里调
        ///     （男主是游戏生成 + 玩家在选人界面能按随机的，只能挂补丁）
        /// </summary>
        public static void SetFixedTraitsByKind(Pawn pawn)
        {
            if (pawn == null || pawn.kindDef == null) return;

            switch (pawn.kindDef.defName)
            {
                case "TianJiang_Hero":
                    SetFixedTraitsFor(pawn, HERO_FIXED_TRAITS, "男主");
                    break;
                case "TianJiang_Heroine":
                    SetFixedTraitsFor(pawn, HEROINE_FIXED_TRAITS, "女主");
                    break;
                default:
                    // 不是我们的角色，别动
                    break;
            }
        }

        /// <summary>
        /// 真正干活的版本：把 pawn 的特性变成 table 里那一套，**一个不多一个不少**。
        ///
        /// 【参数】
        ///   table    —— 用哪张表（HERO_FIXED_TRAITS / HEROINE_FIXED_TRAITS）
        ///   whoLabel —— 只用于日志的人称
        ///
        /// 【第一步为什么要做"已经正确就直接返回"】
        /// 男主的这条是从"选人界面每帧兜底"那个补丁里调进来的，
        /// 如果每帧都清空重装，会疯狂刷日志、而且可能和玩家的手动操作打架。
        /// 所以先比一遍：当前特性集合和表里完全一致（数量、def、degree 都对）
        /// 就立刻返回，一个字段都不写。
        /// </summary>
        public static void SetFixedTraitsFor(Pawn pawn, FixedTrait[] table, string whoLabel)
        {
            if (pawn == null || pawn.story == null || pawn.story.traits == null)
            {
                Log.Warning("[MiliraStory] 特性固定被跳过：Pawn 或 Traits 组件为空。");
                return;
            }
            if (table == null || table.Length == 0) return;

            TraitSet traits = pawn.story.traits;

            // ── 第 0 步：已经正好是目标状态就什么都不做 ──
            if (TraitsAlreadyMatch(traits, table)) return;

            // ── 第一步：清掉游戏随机塞进来的特性 ──
            // 倒着遍历，这样 RemoveAt 不会打乱还没检查的下标。
            int removedCount = 0;
            for (int i = traits.allTraits.Count - 1; i >= 0; i--)
            {
                Trait old = traits.allTraits[i];

                // 空的脏数据直接扔掉
                if (old == null)
                {
                    traits.allTraits.RemoveAt(i);
                    continue;
                }

                // 基因带来的特性不能删（删了会和基因定义打架）
                if (old.sourceGene != null) continue;

                traits.allTraits.RemoveAt(i);
                removedCount++;
            }

            // ── 第二步：按表装上去 ──
            int addedCount = 0;
            for (int i = 0; i < table.Length; i++)
            {
                FixedTrait entry = table[i];

                // 按内部名字找 Def（找不到 = 对应 DLC/mod 没装）
                TraitDef def = DefDatabase<TraitDef>.GetNamedSilentFail(entry.defName);
                if (def == null)
                {
                    Log.Warning("[MiliraStory] 找不到特性 '" + entry.defName
                              + "'（" + entry.displayName + "），已跳过。"
                              + "多半是对应的 DLC 或 HAR 没有启用。");
                    continue;
                }

                // 已经有这个特性就别重复加（重复加会变成两条一样的）
                if (traits.HasTrait(def)) continue;

                try
                {
                    // degree 是"等级"：美貌 2 = 沉鱼落雁、意志 2 = 意志如钢。
                    // 不分档的特性 degree 就是 0，这里传 0 也完全正确。
                    Trait newTrait = new Trait(def, entry.degree);

                    // suppressConflicts: true = 万一和已有特性冲突，
                    // 把它标成"被压制"而不是整个拒绝掉。
                    traits.GainTrait(newTrait, true);
                    addedCount++;
                }
                catch (Exception e)
                {
                    // 单个特性出错不影响其他特性，更不影响他已经生成出来
                    Log.Warning("[MiliraStory] 给" + whoLabel + "安装特性 '" + entry.defName
                              + "'（" + entry.displayName + "）失败：" + e.Message);
                }
            }

            // 重新算一次"哪些特性因冲突被压制"，保证界面显示正确
            try
            {
                traits.RecalculateSuppression();
            }
            catch (Exception e)
            {
                Log.Warning("[MiliraStory] 重算特性抑制状态时出错（不影响游戏）：" + e.Message);
            }

            // ── 第三步：把最终结果写进日志，方便你核对 ──
            // 这一段纯粹是"给接手的人看"，删掉也不影响功能。
            List<string> finalNames = new List<string>();
            for (int i = 0; i < traits.allTraits.Count; i++)
            {
                Trait t = traits.allTraits[i];
                if (t == null || t.def == null) continue;
                finalNames.Add(t.LabelCap);
            }

            Log.Message("[MiliraStory] " + whoLabel + "特性已固定：清掉 " + removedCount
                      + " 个、新增 " + addedCount + " 个，当前共 " + traits.allTraits.Count + " 个 → "
                      + string.Join("、", finalNames.ToArray()));
        }

        /// <summary>
        /// 当前特性集合是不是**正好**等于 table 里那一套。
        ///
        /// 【判"相等"的标准】三条都要满足：
        ///   ① 数量一样（表里找得到 def 的条目数 == 身上非基因特性数）
        ///   ② 表里每一条都能在身上找到同 def、同 degree 的
        ///   ③ 身上没有表之外的非基因特性
        /// 找不到 def 的条目（DLC 没装）不计入数量，否则会永远判"不相等"。
        /// </summary>
        private static bool TraitsAlreadyMatch(TraitSet traits, FixedTrait[] table)
        {
            if (traits == null || table == null) return false;

            // 身上现有的、非基因带来的特性数量
            int ownedCount = 0;
            for (int i = 0; i < traits.allTraits.Count; i++)
            {
                Trait t = traits.allTraits[i];
                if (t == null || t.def == null) continue;
                if (t.sourceGene != null) continue;
                ownedCount++;
            }

            int expectedCount = 0;
            for (int i = 0; i < table.Length; i++)
            {
                FixedTrait entry = table[i];
                TraitDef def = DefDatabase<TraitDef>.GetNamedSilentFail(entry.defName);
                if (def == null) continue;   // 这个 DLC 没装，不算进目标集合
                expectedCount++;

                // 身上必须有同 def 同 degree 的那一个
                bool found = false;
                for (int j = 0; j < traits.allTraits.Count; j++)
                {
                    Trait t = traits.allTraits[j];
                    if (t == null || t.def == null) continue;
                    if (t.def != def) continue;
                    if (t.Degree != entry.degree) continue;
                    found = true;
                    break;
                }
                if (!found) return false;
            }

            return ownedCount == expectedCount;
        }


        // ══════════════════════════════════════════════════════════════
        //  女主的定点技能兴趣（单火 / 双火）—— 想改她的天赋倾向，改这张表
        // ══════════════════════════════════════════════════════════════
        //
        //  【"单火/双火"是什么】
        //  游戏里每个技能的图标底下有一团小火苗：
        //    没有火（Passion.None）  = 练得最慢
        //    一团火（Passion.Minor） = 单火，学习速度 ×1.0
        //    两团火（Passion.Major） = 双火，学习速度 ×1.5，而且心情好的时候才涨得快
        //  双火的技能在角色面板上还会显示成暖色高亮。
        //
        //  【为什么必须用代码设，不能写 XML】
        //  BackstoryDef 只有 <skillGains> 这一个技能相关字段，它只加**等级**，
        //  没有任何地方能声明"这个技能给几团火"。
        //  实测原版 Assembly-CSharp.dll 里 BackstoryDef 类没有任何 passion 字段，
        //  所以兴趣只能在角色生成完之后由我们手动写。
        //
        //  【和 XML 里 skillGains 的分工，别搞混】
        //    · Defs/BackstoryDefs/Backstory_TianJiang.xml 的 <skillGains>
        //      → 管**等级**（智识 +5 +6 这种），游戏生成角色时自动应用
        //    · 下面这张表
        //      → 只管网**兴趣**（几团火），不碰等级
        //  两边互不干扰，也不需要保持一致。
        //
        //  【每一行的意思】
        //  第一个参数 = 技能的 defName（游戏内部名字，别改成中文）
        //  第二个参数 = 兴趣档位，用下面 PASSION_* 三个常量之一
        //  第三个参数 = 中文名，只用于日志，不参与游戏逻辑
        //
        //  【想改】直接增删下面这行 new FixedPassion(...)。
        //         不在这张表里的技能，兴趣会被统一清成"没有火"。
        // ══════════════════════════════════════════════════════════════

        /// <summary>兴趣档位的三种取值（直接来自游戏自己的 Passion 枚举，别写数字）</summary>
        public const Passion PASSION_NONE = Passion.None;
        public const Passion PASSION_MINOR = Passion.Minor;   // 单火
        public const Passion PASSION_MAJOR = Passion.Major;   // 双火

        /// <summary>
        /// 一条"定点兴趣"：技能 Def 名字 + 兴趣档位 + 中文备注。
        /// （和上面的 FixedTrait 是同一个套路，只是换个字段）
        /// </summary>
        public struct FixedPassion
        {
            /// <summary>SkillDef 的 defName，例如 "Intellectual"（智识）</summary>
            public readonly string defName;

            /// <summary>兴趣档位：PASSION_NONE / PASSION_MINOR / PASSION_MAJOR</summary>
            public readonly Passion passion;

            /// <summary>中文名，只用于日志和报错提示</summary>
            public readonly string displayName;

            public FixedPassion(string defName, Passion passion, string displayName)
            {
                this.defName = defName;
                this.passion = passion;
                this.displayName = displayName;
            }
        }

        /// <summary>
        /// 女主**指定**的技能兴趣。没列在这里的技能，兴趣会被清成"没有火"。
        ///
        /// 【当前设定】
        ///   智识（Intellectual）双火 —— 她是科研梯队出来的
        ///   手工（Crafting）  单火 —— 会修东西、会做小装置
        ///   射击（Shooting）  单火 —— 会用折跃装置和热束武器
        ///
        /// 【为什么要"清掉其他的"而不是只加这三个】
        /// 游戏生成角色时会随机给几个技能点上火（随机兴趣）。
        /// 如果只加不清，她可能随机带一个"格斗双火"，
        /// 和"科研型天空精灵"的设定对不上，而且玩家一眼能看出来是随机出来的。
        /// 先全清再按表加，才能保证"就这三个，一个不多一个不少"。
        /// （和上面特性表用的是同一种思路）
        /// </summary>
        public static readonly FixedPassion[] HEROINE_FIXED_PASSIONS = new FixedPassion[]
        {
            new FixedPassion("Intellectual", PASSION_MAJOR, "智识（双火）"),
            new FixedPassion("Crafting",     PASSION_MINOR, "手工（单火）"),
            new FixedPassion("Shooting",     PASSION_MINOR, "射击（单火）"),
        };

        /// <summary>
        /// 男主**指定**的技能兴趣（2026-11-03 新增）。
        ///
        /// 【当前设定】
        ///   烹饪（Cooking）     双火 —— 十年野外生存练出来的，最拿手
        ///   驯兽（Animals）     双火 —— 打猎、驯马都靠它
        ///   建造（Construction）单火 —— 会搭庇护所
        ///   医疗（Medicine）    单火 —— 十年里自己处理伤口练出来的
        ///
        /// 【和女主那张表什么关系】
        ///   两张表完全独立，谁都不影响谁。改成 New 剧本换角色时按 kindDef 分流即可，
        ///   分流逻辑在 SetFixedPassionsByKind(Pawn) 里，没有把名字写死在别处。
        /// </summary>
        public static readonly FixedPassion[] HERO_FIXED_PASSIONS = new FixedPassion[]
        {
            new FixedPassion("Cooking",      PASSION_MAJOR, "烹饪（双火）"),
            new FixedPassion("Animals",      PASSION_MAJOR, "驯兽（双火）"),
            new FixedPassion("Construction", PASSION_MINOR, "建造（单火）"),
            new FixedPassion("Medicine",     PASSION_MINOR, "医疗（单火）"),
        };

        /// <summary>
        /// 兼容旧调用：只设女主的兴趣（SpawnHeroine 里用的就是它）。
        /// </summary>
        public static void SetFixedPassions(Pawn pawn)
        {
            SetFixedPassionsFor(pawn, HEROINE_FIXED_PASSIONS, "女主");
        }

        /// <summary>
        /// 【给接手的人用的入口】按角色种类自动挑表，把兴趣固定下来。
        ///
        /// 【谁会调用它】
        ///   · StoryProgress.EnforceBackstoryOnPawn —— 男主在选人界面生成时走这里
        ///     （男主不是我们用 SpawnHeroine 生成的，所以必须在那条路上也设一次）
        ///   · 以后要是加了新角色，在这个 switch 里加一个 case 就行
        ///
        /// 【为什么不写死名字】
        ///   分流只看 kindDef.defName（角色种类），不看小人叫什么名字。
        ///   玩家把角色改名、或者做新剧本换角色，这里都不用动。
        /// </summary>
        public static void SetFixedPassionsByKind(Pawn pawn)
        {
            if (pawn == null || pawn.kindDef == null) return;

            switch (pawn.kindDef.defName)
            {
                case "TianJiang_Hero":
                    SetFixedPassionsFor(pawn, HERO_FIXED_PASSIONS, "男主");
                    break;

                case "TianJiang_Heroine":
                    SetFixedPassionsFor(pawn, HEROINE_FIXED_PASSIONS, "女主");
                    break;

                default:
                    // 不是我们的角色 → 一个字都不动（别的 mod 的小人照原版随机兴趣）
                    break;
            }
        }

        /// <summary>
        /// 真正干活的方法：把 <paramref name="pawn"/> 的技能兴趣
        /// 按 <paramref name="table"/> 固定下来。
        ///
        /// 【做什么】
        ///   第一步：把他/她所有技能的兴趣清成 None（洗掉随机兴趣）
        ///   第二步：按表把指定的技能点上火
        ///   第三步：把结果写进日志，方便核对
        ///
        /// 【不动什么】
        ///   完全不碰技能等级。等级是 XML 背景里的 skillGains 给的，
        ///   这里改等级会把背景给的那些加成覆盖掉。
        ///
        /// 【出错会怎样】
        ///   某个技能 defName 写错了 → 打一条警告跳过，其他照常设置，
        ///   绝不让整个"生成角色"流程崩掉。
        /// </summary>
        /// <param name="pawn">要设置的小人</param>
        /// <param name="table">用哪张兴趣表（HERO_FIXED_PASSIONS / HEROINE_FIXED_PASSIONS）</param>
        /// <param name="whoLabel">只用于日志的人称，例如"女主""男主"</param>
        public static void SetFixedPassionsFor(Pawn pawn, FixedPassion[] table, string whoLabel)
        {
            if (pawn == null || pawn.skills == null)
            {
                Log.Warning("[MiliraStory] " + whoLabel + "技能兴趣固定被跳过：Pawn 或 Skills 组件为空。");
                return;
            }

            Pawn_SkillTracker tracker = pawn.skills;
            if (tracker.skills == null)
            {
                Log.Warning("[MiliraStory] " + whoLabel + "技能兴趣固定被跳过：技能列表为空。");
                return;
            }

            if (table == null) table = new FixedPassion[0];

            // ── 第 1.5 步：先看"是不是已经设对了" ──
            // 【为什么需要这一步】这个方法会被选人界面每帧调用（通过背景强制补丁），
            // 如果每次都不问青红皂白地"清空 + 重设"，虽然结果一样，但：
            //   · 每帧都要遍历一遍技能表，白费性能；
            //   · 日志会每帧刷一条，看不出真正发生了什么。
            // 所以先比对一次：现在的点火状态和表里要求的一致，就一个字都不动。
            bool alreadyCorrect = true;
            for (int i = 0; i < tracker.skills.Count; i++)
            {
                SkillRecord rec = tracker.skills[i];
                if (rec == null || rec.def == null) continue;

                // 这个技能在表里期望是什么档位？（不在表里 = 期望 None）
                Passion wanted = Passion.None;
                for (int j = 0; j < table.Length; j++)
                {
                    if (table[j].defName == rec.def.defName)
                    {
                        wanted = table[j].passion;
                        break;
                    }
                }

                if (rec.passion != wanted)
                {
                    alreadyCorrect = false;
                    break;
                }
            }

            if (alreadyCorrect) return;   // 已经是目标状态，收工

            // ── 第二步：把所有技能的兴趣清成"没有火" ──
            // 注意遍历的是 tracker.skills（全部技能记录），不是只遍历表里的那几个。
            int clearedCount = 0;
            for (int i = 0; i < tracker.skills.Count; i++)
            {
                SkillRecord rec = tracker.skills[i];
                if (rec == null) continue;
                if (rec.passion == Passion.None) continue;

                rec.passion = Passion.None;
                clearedCount++;
            }

            // ── 第三步：按表点火 ──
            int setCount = 0;
            for (int i = 0; i < table.Length; i++)
            {
                FixedPassion entry = table[i];

                // 按内部名字找 SkillDef（写法错了会找不到）
                SkillDef def = DefDatabase<SkillDef>.GetNamedSilentFail(entry.defName);
                if (def == null)
                {
                    Log.Warning("[MiliraStory] 找不到技能 '" + entry.defName
                              + "'（" + entry.displayName + "），已跳过。"
                              + "多半是 defName 拼错了 —— 注意是英文内部名，不是中文名。");
                    continue;
                }

                try
                {
                    SkillRecord rec = tracker.GetSkill(def);
                    if (rec == null)
                    {
                        Log.Warning("[MiliraStory] 技能 '" + entry.defName + "' 没有对应的技能记录，已跳过。");
                        continue;
                    }

                    rec.passion = entry.passion;
                    setCount++;
                }
                catch (Exception e)
                {
                    // 单个技能出错不影响其他技能
                    Log.Warning("[MiliraStory] 设置技能兴趣 '" + entry.defName
                              + "'（" + entry.displayName + "）失败：" + e.Message);
                }
            }

            // ── 第三步：把最终结果写进日志，方便你核对 ──
            // 这一段纯粹是"给接手的人看"，删掉也不影响功能。
            // 只在真的改动过才打，避免重复调用时刷屏。
            if (clearedCount > 0 || setCount > 0)
            {
                List<string> fired = new List<string>();
                for (int i = 0; i < tracker.skills.Count; i++)
                {
                    SkillRecord rec = tracker.skills[i];
                    if (rec == null || rec.def == null) continue;
                    if (rec.passion == Passion.None) continue;

                    string mark = rec.passion == Passion.Major ? "双火" : "单火";
                    fired.Add(rec.def.LabelCap + "(" + mark + ", Lv" + rec.Level + ")");
                }

                Log.Message("[MiliraStory] " + whoLabel + "技能兴趣已固定：清掉随机兴趣 "
                          + clearedCount + " 个，点火 " + setCount + " 个 → "
                          + (fired.Count > 0 ? string.Join("、", fired.ToArray()) : "（无）"));
            }
        }


        // ══════════════════════════════════════════════════════════════
        //  按背景故事补齐技能等级（2026-11-03 新增）
        // ══════════════════════════════════════════════════════════════
        //
        //  【为什么需要这一段 —— 一个很容易踩的坑】
        //  背景故事里写的 <skillGains>（智识 +5 这种）**只在角色生成的那一瞬间
        //  被应用一次**。技能等级一旦算出来就存进存档变成死数字了，
        //  之后再改 pawn.story.Childhood / Adulthood，等级**不会跟着变**。
        //
        //  而我们的背景是靠补丁"事后强制替换"的（见 Patch_StartingPawns.cs）：
        //  游戏可能先随便抽了个官方背景、按那个背景算完技能，
        //  我们随后把背景改成本 mod 的版本 —— 这时技能等级就停在
        //  "按错误背景算出来的值"上，看起来就像 skillGains 完全没生效。
        //
        //  【这里怎么修】
        //  生成完之后，把女主的两个背景 Def 里的 skillGains 汇总一遍，
        //  逐个技能对比：**只往上补，绝不往下压**。
        //    · 游戏已经正确应用了 → 等级本来就够高，这里什么都不做（幂等）
        //    · 游戏按别的背景算过 → 等级偏低，补到背景要求的水平
        //  因为是"只补不压"，所以就算重复调用也不会翻倍。
        //
        //  【不管什么】
        //   兴趣（单火/双火）不在这一步，见上面的 SetFixedPassions。
        //   这里只碰 rec.Level 这一个字段。
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// 把 <paramref name="pawn"/> 的两个背景 Def 里声明的 skillGains
        /// 汇总后"补齐"到技能等级上（只补不足的，不会叠加、不会降低）。
        ///
        /// 【谁会调用它】
        ///   · CharacterSpawner.SpawnHeroine —— 女主生成后
        ///   · StoryProgress.EnforceBackstoryOnPawn —— 背景被事后替换后
        ///
        /// 【调用多次安全吗】
        ///   安全。它是幂等的：等级已经够高时一个字都不改。
        /// </summary>
        public static void EnsureBackstorySkillLevels(Pawn pawn)
        {
            if (pawn == null || pawn.story == null || pawn.skills == null) return;

            BackstoryDef child = pawn.story.Childhood;
            BackstoryDef adult = pawn.story.Adulthood;
            if (child == null && adult == null) return;

            // ── 第一步：把两个背景的技能加成汇总成"每个技能应该有多少级" ──
            // 用 Dictionary 累加：童年的 +5 和成年的 +6 会合成 +11。
            // 注意这里可能出现负数（比如烹饪 -3），负数表示"这个背景让她更差"，
            // 但负数**不会**把等级压到 0 以下 —— 所以下面只处理"要求 > 0"的情况。
            Dictionary<SkillDef, int> required = new Dictionary<SkillDef, int>();
            AccumulateSkillGains(child, required);
            AccumulateSkillGains(adult, required);

            if (required.Count == 0) return;

            // ── 第二步：逐个技能对比，只补不足的 ──
            List<string> fixedList = new List<string>();
            foreach (KeyValuePair<SkillDef, int> pair in required)
            {
                SkillDef def = pair.Key;
                int want = pair.Value;

                // 负数加成（烹饪 -3 这种）不需要"补齐"，跳过。
                // 那种情况游戏生成时本来就按 0 级起步，无所谓补不补。
                if (want <= 0) continue;

                try
                {
                    SkillRecord rec = pawn.skills.GetSkill(def);
                    if (rec == null) continue;

                    // 已经够高 → 什么都不做（绝大多数情况走这一支）
                    if (rec.Level >= want) continue;

                    // 偏低 → 补到背景要求的水平
                    int before = rec.Level;
                    rec.Level = want;
                    fixedList.Add(def.LabelCap + " " + before + "→" + want);
                }
                catch (Exception e)
                {
                    Log.Warning("[MiliraStory] 补齐技能 '" + (def == null ? "?" : def.defName)
                              + "' 的等级失败：" + e.Message);
                }
            }

            // ── 第三步：有补过才写日志（没补过就安静，避免刷屏）──
            // 补丁 C 在选人界面每帧都会调到这里，所以这一步的日志必须克制。
            if (fixedList.Count > 0)
            {
                Log.Message("[MiliraStory] 已按背景补齐 " + pawn.LabelShort + " 的技能等级 → "
                          + string.Join("、", fixedList.ToArray()));
            }
        }

        /// <summary>
        /// 把一个背景 Def 的 skillGains 累加进 <paramref name="acc"/>。
        /// Def 为 null 时什么都不做（比如小孩没有成年背景）。
        /// </summary>
        private static void AccumulateSkillGains(BackstoryDef def, Dictionary<SkillDef, int> acc)
        {
            if (def == null || def.skillGains == null || acc == null) return;

            for (int i = 0; i < def.skillGains.Count; i++)
            {
                // skillGains 的元素类型是 RimWorld.SkillGain，
                // 里面只有两个字段：skill（SkillDef）和 amount（int 等级数）。
                SkillGain gain = def.skillGains[i];
                if (gain == null || gain.skill == null) continue;

                int old;
                if (acc.TryGetValue(gain.skill, out old))
                {
                    acc[gain.skill] = old + gain.amount;
                }
                else
                {
                    acc[gain.skill] = gain.amount;
                }
            }
        }


        // ══════════════════════════════════════════════════════════════
        //  机控中枢 + 倒地伤口（2026-11-02 新增）
        // ══════════════════════════════════════════════════════════════
        //
        //  【这一段要达成什么】
        //  女主出场时不是站着打招呼，而是**已经倒在地上**：
        //    · 脑部装着机控中枢（MechlinkImplant）—— 她能控制机械体，
        //      但这也意味着"她被别人当成工具用过"；
        //    · 两条腿全是割伤（Cut）—— 走不动，所以趴着，还在流血；
        //    · 躯干、两翼上还有几处伤，让"刚从战场上被捡回来"的味道立得住。
        //
        //  【为什么用"割伤"（Cut）】
        //  第一版用的是钝伤（Bruise，瘀青），理由是不失血、更安全。
        //  但实测暴露了两个问题：
        //    1) 瘀伤把两腿打到接近满伤，人还是不倒（见下面的实测记录）；
        //    2) 剧情上她应该是"被砍伤、流着血"倒在男主面前，不该是一身淤青。
        //  所以改用 Cut：会流血、伤口是刀口，正是这场戏该有的样子。
        //  失血量完全可控 —— Cut 的 bleedRate 是 0.1，一身伤加起来
        //  大约 5 点/天的失血，而人血量约 150 点，放着不管也要十几天才死，
        //  男主及时包扎就没事（这本来也就是要他做的事）。
        //
        //  【倒地是怎么发生的 —— 不需要写任何"倒地"代码】
        //  RimWorld 里"能不能站起来"由 PawnCapacityDefOf.Moving（移动能力）决定：
        //  Moving 低于某个很低的线（实测 0.24 还站着，所以那条线在 0.15 附近）时，
        //  游戏会在她自己的 tick 里把她判定为 Downed（倒地）。而腿伤会直接拉低 Moving。
        //  所以只要把腿伤加到"Moving 足够低"，游戏下一 tick 就会自己让她躺下。
        //  ★ 好处：反过来也自动成立 —— 医生把腿治好、Moving 回到线上，
        //    她就会自己站起来，我们**不需要**写任何"解除倒地"的收尾逻辑。
        //
        //  【为什么不直接调"强制倒地"的开关】
        //  那种开关治好了也不会自动解除，反而要多写一段收尾。
        //  用真实的伤势驱动，才是游戏里其他所有人的同款行为
        //  （玩家也见过殖民者腿断了躺地上、治好了自己爬起来）。
        //
        //  【数值是"摸着容量加"的，不是拍脑袋写死的】
        //  不同种族/体型/已有旧伤，都会影响"多少腿伤 = 多少 Moving"。
        //  所以下面的做法是：一点一点加，每加一次就读一次**真实的** Moving，
        //  压到目标线以下就停手。这样以后换种族也不会翻车。
        //  同时给每个部位设了"最多吃多少血"的上限，防止把腿打坏掉。
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// 倒地目标：Moving 压到这个值以下。
        ///
        /// 【实测修正（2026-11-02）】第一版把目标定在 0.25，结果游戏里
        /// Moving = 0.24 人还站着 —— 说明真正的倒地线远低于 0.3。
        /// 原版身体数据里 PawnCapacityDef "Moving" 的 minForCapable = 0.15，
        /// 游戏判断"是否还能站着"用的就是这个量级。所以这里直接压到 0.08，
        /// 比 0.15 低一大截，不管哪个阈值都稳。
        /// </summary>
        private const float DOWNED_MOVING_TARGET = 0.08f;

        /// <summary>
        /// 每轮给一条腿加多少割伤。
        /// 小步走才能"刚好"压到倒地线以下 —— 一步加太多可能导致伤太重。
        /// </summary>
        private const float WOUND_STEP = 2.5f;

        /// <summary>
        /// 单个部位最多承担它自己血量的百分之多少。
        /// 部位累计伤害达到 hitPoints 时，游戏会判定"这个部位被摧毁了"
        /// （腿没了，是不可逆的），所以必须留一点余量。
        ///
        /// 【为什么是 95%】实测：两条腿各打掉 80% 时 Moving 还有 0.24，人站着。
        /// 想把 Moving 压到 0.1 以下，腿基本得打到 90%~95%。
        /// 5% 的余量（约 1.5 点血）足够保证"现在不会爆"，
        /// 但要注意：出场后她腿上如果再被砍一刀，这条腿就真的断了。
        /// 剧情里她躺在地上等人救，一般不会挨第二刀，可以接受。
        /// </summary>
        private const float MAX_PART_DAMAGE_FRACTION = 0.95f;

        /// <summary>
        /// 给女主装上机控中枢、打出一身伤、并让她倒地。
        /// 由 SpawnHeroine 在 Spawn + ApplyGear 之后调用。
        ///
        /// 【出错怎么办】每一步都可能失败（Def 找不到 / 没有对应身体部位），
        /// 但每个失败都只打日志、不抛异常 —— 剧情卡在一半比缺个伤口更糟。
        /// </summary>
        public static void ApplyMechlinkAndWounds(Pawn pawn)
        {
            if (pawn == null || pawn.health == null) return;

            // ① 机控中枢（装到脑部）
            AddMechlinkImplant(pawn);

            // ② 装饰性伤口（躯干 + 双翼）。
            //    先加它们：它们对 Moving 也有一点点影响，会被 ③ 的测量一起算进去，
            //    于是腿伤可以少打一点，画面上更自然（不是只有两条腿包着绷带）。
            AddDecorativeWounds(pawn);

            // ③ 双腿割伤 → 把 Moving 压到倒地线以下
            DownByLegWounds(pawn);

            // ④ 伤口贴图要立刻重画，否则屏幕上还是"完好的样子"，
            //    要等下一次受伤/换装才会刷新。
            if (pawn.Drawer != null && pawn.Drawer.renderer != null)
            {
                pawn.Drawer.renderer.SetAllGraphicsDirty();
            }
        }

        // ──────────────────────────────────────────────────────────────
        //  ① 机控中枢
        // ──────────────────────────────────────────────────────────────

        /// <summary>
        /// 在脑部装上机控中枢（MechlinkImplant）。
        ///
        /// 【MechlinkImplant 是什么】BioTech DLC 里那个"机械师"植入体。
        /// 原版定义在 Data/Biotech/Defs/HediffDefs/Hediffs_Mechanitor.xml，
        /// 它是一个 Hediff_Implant，必须挂在具体部位上 —— 这里挂脑部。
        /// </summary>
        private static void AddMechlinkImplant(Pawn pawn)
        {
            // ① 找 Def。
            //    HediffDefOf.MechlinkImplant 是 BioTech 提供的快捷字段，
            //    这里改用"按名字查"—— 指向的是**同一个** Def，行为完全一样，
            //    但万一玩家没开 BioTech，也不会因为访问那个字段就抛异常
            //    把整个生成流程炸掉（那样女主根本不会出现）。
            HediffDef mechlinkDef = DefDatabase<HediffDef>.GetNamedSilentFail("MechlinkImplant");
            if (mechlinkDef == null)
            {
                Log.Warning("[MiliraStory] 找不到 HediffDef 'MechlinkImplant'（需要 BioTech），"
                          + "机控中枢这一步已跳过。");
                return;
            }

            // ② 已经装过就别再装一个（重复装会让健康面板里出现两个 mechlink）。
            if (pawn.health.hediffSet.GetFirstHediffOfDef(mechlinkDef) != null)
            {
                return;
            }

            // ③ 找脑部。
            //    米莉拉的身体定义（Milira_Body）里，脑部用的就是原版的 Brain，
            //    但为了换种族时也能用，这里按"部件定义名"去找，不写死类型。
            BodyPartRecord brain = FindFirstPart(pawn, "Brain");
            if (brain == null)
            {
                Log.Warning("[MiliraStory] 找不到脑部（Brain）部件，机控中枢无法安装。");
                return;
            }

            // ④ 造出 Hediff 并挂上去。
            //    MakeHediff = 按 Def 造一个还没进身体的空壳；
            //    AddHediff  = 真正把它装进身体（会触发植入体的各种效果）。
            try
            {
                Hediff mechlink = HediffMaker.MakeHediff(mechlinkDef, pawn, brain);
                pawn.health.AddHediff(mechlink, brain);
                Log.Message("[MiliraStory] 机控中枢已装入脑部：" + pawn.LabelShort);
            }
            catch (Exception e)
            {
                Log.Warning("[MiliraStory] 安装机控中枢失败（不影响剧情）：" + e.Message);
            }
        }

        // ──────────────────────────────────────────────────────────────
        //  ② 躯干 / 翅膀上的装饰伤
        // ──────────────────────────────────────────────────────────────

        /// <summary>
        /// 躯干和翅膀上的几处割伤 —— 让人一眼看出"她刚被砍过、正在流血"。
        ///
        /// 【数值为什么这么小】这伤纯粹为了好看，不承担"让她倒地"的任务。
        /// 而且疼痛是按全身伤口总量算的：腿上为了倒地要打很重，
        /// 这里就得省着点，否则总疼痛冲过 0.8 会让她"疼痛休克"
        /// —— 那就从"受伤倒地"变成"昏死过去"，醒来时间也不一样了。
        /// </summary>
        private static void AddDecorativeWounds(Pawn pawn)
        {
            // ── 躯干：胸口一处、侧腹一处 ──
            // Torso 原版血量 40，4 + 2 加起来才 6，安全，失血也很少。
            BodyPartRecord torso = FindFirstPart(pawn, "Torso");
            if (torso != null)
            {
                AddWound(pawn, torso, 4f);   // 胸口
                AddWound(pawn, torso, 2f);   // 侧腹
            }

            // ── 双翼：每只翅膀各一处 ──
            // 米莉拉的翅膀在 Milira_Body 里叫 Milira_Wing（左/右两个部件），
            // 所以这里拿到的会是两个，两只翅膀各来一下。
            // 翅膀在设定上是"羽翼被划伤"，数值 2 点只是渗血，不会影响飞行判定。
            List<BodyPartRecord> wings = FindAllParts(pawn, "Milira_Wing");
            for (int i = 0; i < wings.Count; i++)
            {
                AddWound(pawn, wings[i], 2f);
            }
            // 说明：有的米莉拉版本翅膀只是贴图、没有真的身体部件。
            // 那种情况这里什么都拿不到，直接跳过 —— 少一处装饰伤不影响任何逻辑。
        }

        /// <summary>
        /// 在指定部位上开一处割伤（Cut），严重度 = severity。
        ///
        /// 【为什么从 Bruise 改成 Cut（2026-11-02 修正）】
        /// 第一版用的是 Bruise（钝伤 / 瘀青），好处是不失血。
        /// 但在游戏里试出来的问题是：瘀伤把两腿都打到 95% 血了，
        /// 人还是站着 —— 而且"她一身淤青、地上没有血"跟剧情（受伤流血、被男主救）
        /// 也对不上。割伤会流血、有伤口，是这场戏该有的伤。
        ///
        /// 失血量是可以接受的：Cut 的 bleedRate 是 0.1，
        /// 一身割伤加起来大约 5~8 点/天的失血速度，而人体血量约 150 点 ——
        /// 放着不管也要十几天才会流死，男主及时包扎就完全没事。
        ///
        /// 【为什么不用 DamageInfo 去打她】
        /// 走 DamageInfo 是完整的受伤流程：可能被护甲挡住、可能被闪避、
        /// 甚至可能打穿部位 —— 结果不可控。而且我们已经用 ApplyGear
        /// 给她穿了一身传奇战甲，走 DamageInfo 大概率全被甲挡掉，
        /// 那就白忙活了。直接 AddHediff 是"结果确定"的做法。
        ///
        /// 【返回什么】成功返回那一条伤口，失败返回 null（调用方要判空）。
        /// </summary>
        private static Hediff_Injury AddWound(Pawn pawn, BodyPartRecord part, float severity)
        {
            if (pawn == null || part == null || severity <= 0f) return null;

            // 【踩过的坑】原版确实有一个叫 Cut 的 HediffDef，但
            // HediffDefOf 生成器**不一定**给每个 Def 都生成快捷字段，
            // 写 HediffDefOf.Cut 可能编译不过（CS0117）。
            // 这里改成按名字查，结果等价，而且换版本也不会突然编译失败。
            HediffDef cutDef = GetCutDef();
            if (cutDef == null)
            {
                Log.Warning("[MiliraStory] 找不到 HediffDef 'Cut'，无法添加割伤。");
                return null;
            }

            try
            {
                Hediff hediff = HediffMaker.MakeHediff(cutDef, pawn, part);
                hediff.Severity = severity;
                pawn.health.AddHediff(hediff, part);
                return hediff as Hediff_Injury;
            }
            catch (Exception e)
            {
                Log.Warning("[MiliraStory] 在 " + part.def.defName + " 上添加割伤失败："
                          + e.Message);
                return null;
            }
        }

        /// <summary>
        /// 懒加载 Cut 这个 HediffDef（第一次用到时才查，查到就缓存）。
        /// Cut = 原版割伤，会流血（bleedRate 0.1），伤口外观是刀口。
        ///
        /// 【为什么要缓存】DefDatabase 的查询本身不贵，但这个方法会在
        /// "每个腿部部位/每个装饰部位"各调一次；缓存一下减少无谓的字典查找。
        /// 【为什么要懒加载】静态字段在类被首次访问时就初始化，
        /// 那个时刻 Def 可能还没加载完 —— 会拿到 null 并且永远缓存成 null。
        /// </summary>
        private static HediffDef cachedCutDef;

        private static HediffDef GetCutDef()
        {
            if (cachedCutDef == null)
            {
                cachedCutDef = DefDatabase<HediffDef>.GetNamedSilentFail("Cut");
            }
            return cachedCutDef;
        }

        // ──────────────────────────────────────────────────────────────
        //  ③ 双腿割伤 → 倒地
        // ──────────────────────────────────────────────────────────────

        /// <summary>
        /// 给双腿加割伤，直到 Moving 容量掉到倒地线以下。
        ///
        /// 【为什么写循环、而不是直接写死"每条腿 15 点"】
        /// "多少伤害 = 多少 Moving"取决于部位血量、身上已有旧伤、身体结构，
        /// 不同种族差别不小。与其算公式，不如直接量：每加一小步就读一次
        /// 真实的 Moving，到线就停 —— 既保证一定倒地，也不会伤得没必要地重。
        /// （第一版把目标写成 0.3、结果 0.24 时人还站着，就是不做实测的后果。）
        /// </summary>
        private static void DownByLegWounds(Pawn pawn)
        {
            // ── 找"腿"这一整条肢体的所有部件 ──
            // 一条腿在身体结构上是一棵树：
            //     Leg（大腿）→ Femur（大腿骨）/ Tibia（小腿骨）→ Foot（脚）→ Toe（脚趾）
            // 这些部件**都**影响 Moving，而且是分别算的：
            //   光把大腿打烂，Moving 只能掉到某个值；
            //   想让 Moving 再往下掉，就得继续伤小腿、脚。
            //
            // 所以这里按"大腿 → 小腿骨 → 脚"的顺序凑一份候选清单：
            // 先、主要打大腿（最像"被打的地方"），不够再由小腿/脚接管。
            // 好处是伤害摊在好几个部位上，单个部件不会被一次打爆 ——
            // 部位一旦"被摧毁"是不可逆的（断腿治不好），必需避免。
            //
            // 注：原版人类身体里 Leg 下没有 Femur/Tibia（米莉拉有），
            //     找不到时 FindAllParts 返回空表，AddRange 空表不会报错，安全。
            List<BodyPartRecord> legs = new List<BodyPartRecord>();
            legs.AddRange(FindAllParts(pawn, "Leg"));     // 大腿：左右各一处，主力
            legs.AddRange(FindAllParts(pawn, "Femur"));   // 大腿骨
            legs.AddRange(FindAllParts(pawn, "Tibia"));   // 小腿骨
            legs.AddRange(FindAllParts(pawn, "Foot"));    // 脚

            if (legs.Count == 0)
            {
                Log.Warning("[MiliraStory] 找不到任何腿部相关部件（Leg/Femur/Tibia/Foot），"
                          + "无法制造倒地的腿伤。");
                return;
            }

            // ── 伤口容器：先全空着，哪个部件真要用了，循环里再给它开一处 ──
            // Cut 在健康面板上按部位显示；一个部件只留**一个** Cut，
            // 靠调它的 Severity 来"加重"（显示成一条 "bruise (left leg)"，
            // 而不是一堆小伤口），面板看着干净。
            //
            // 这里故意不预先给所有候选部件建伤口：
            // 光打大腿就够了的话，小腿/脚上不该凭空多出几道"假伤"。
            Hediff_Injury[] wounds = new Hediff_Injury[legs.Count];

            // ── 循环：轮流给候选部件加伤，直到 Moving 达标 ──
            int turn = 0;     // 下一轮从哪个部件开始加（轮流来，伤得均匀）
            int guard = 0;    // 防呆上限：正常情况下几十轮内就该停了

            // 先让容量缓存失效，保证第一次读到的就是最新的 Moving
            pawn.health.hediffSet.DirtyCache();

            while (pawn.health.capacities.GetLevel(PawnCapacityDefOf.Moving) >= DOWNED_MOVING_TARGET
                   && guard++ < 400)
            {
                bool grew = false;   // 这一轮有没有真的加上伤

                // 从 turn 开始往后找一个"还能加伤"的部件
                for (int k = 0; k < legs.Count; k++)
                {
                    int i = (turn + k) % legs.Count;

                    BodyPartRecord part = legs[i];

                    // 这个部件最多能吃多少伤 = 部位血量 × 安全系数（见 MAX_PART_DAMAGE_FRACTION）
                    float cap = part.def.hitPoints * MAX_PART_DAMAGE_FRACTION;

                    // 这个部件上现有的伤害总量（含她自己身上的旧伤）
                    float already = TotalDamageOnPart(pawn, part);

                    // 再加一步会超过安全上限 → 这个部件不能动了，看下一个
                    if (already + WOUND_STEP > cap) continue;

                    // 这个部件上还没有我们打的伤口 → 现在开一处。
                    // 初始给 0.1 而不是 0：Severity 为 0 的伤口会被游戏当成"已痊愈"立刻删掉。
                    if (wounds[i] == null)
                    {
                        wounds[i] = AddWound(pawn, part, 0.1f);
                        if (wounds[i] == null) continue;   // 建不出来就换下一个部位
                    }

                    // 加重这处伤口
                    wounds[i].Severity += WOUND_STEP;
                    turn = i + 1;      // 下次从下一个部件开始（轮流来，伤得均匀）
                    grew = true;
                    break;
                }

                // 所有候选部件都到安全上限了还没压下去 → 只能收手（下面会打日志）
                if (!grew) break;

                // 伤害变了，容量必须重算，否则下一轮读到的还是旧值
                pawn.health.hediffSet.DirtyCache();
            }

            // ── 收尾：把最终结果写进日志，方便以后调数值 ──
            float moving = pawn.health.capacities.GetLevel(PawnCapacityDefOf.Moving);
            Log.Message("[MiliraStory] 倒地伤口完成：Moving = " + moving.ToString("0.00")
                      + "（目标 < " + DOWNED_MOVING_TARGET.ToString("0.00") + "）");

            if (moving >= DOWNED_MOVING_TARGET)
            {
                Log.Warning("[MiliraStory] 双腿加到安全上限仍没能把 Moving 压到倒地线以下"
                          + "（当前 " + moving.ToString("0.00") + "）。"
                          + "她可能不会立刻倒地 —— 但不影响剧情继续推进。");
            }
        }

        /// <summary>
        /// 统计某个部位上现有的所有伤害（所有伤口 Hediff 的 Severity 之和）。
        /// 用来判断"还能不能再往这条腿上招呼"。
        /// </summary>
        private static float TotalDamageOnPart(Pawn pawn, BodyPartRecord part)
        {
            float total = 0f;
            if (pawn == null || part == null || pawn.health == null) return total;

            List<Hediff> list = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < list.Count; i++)
            {
                Hediff h = list[i];
                if (h == null || h.Part != part) continue;
                if (h is Hediff_Injury) total += h.Severity;
            }
            return total;
        }

        // ──────────────────────────────────────────────────────────────
        //  按"部件定义名"找身体部件（上面几个方法都用它）
        // ──────────────────────────────────────────────────────────────

        /// <summary>
        /// 按部件定义名找身体部件，返回第一个匹配的；找不到返回 null。
        /// 例：FindFirstPart(pawn, "Brain")、FindFirstPart(pawn, "Torso")
        ///
        /// 【为什么不用 BodyPartDefOf.Brain 这种强类型写法】
        /// 因为 alien 种族（米莉拉是 HAR 种族）可以自定义整套 BodyDef，
        /// 用"名字字符串"去找，换种族/换版本时最不容易写死。
        /// </summary>
        private static BodyPartRecord FindFirstPart(Pawn pawn, string partDefName)
        {
            List<BodyPartRecord> all = FindAllParts(pawn, partDefName);
            return all.Count > 0 ? all[0] : null;
        }

        /// <summary>
        /// 按部件定义名找出**所有**匹配的身体部件（比如 Leg 有左右两条）。
        /// 已经缺失/被替换掉的部件不会出现在结果里。
        /// </summary>
        private static List<BodyPartRecord> FindAllParts(Pawn pawn, string partDefName)
        {
            List<BodyPartRecord> result = new List<BodyPartRecord>();
            if (pawn == null || pawn.health == null || pawn.health.hediffSet == null)
            {
                return result;
            }

            // GetNotMissingParts() = 身上目前还在的所有部件（不含已经截掉的）
            // 注意：它返回的是 IEnumerable<BodyPartRecord>（不是 List），
            // 所以这里用 foreach 直接遍历，不要声明成 List。
            foreach (BodyPartRecord part in pawn.health.hediffSet.GetNotMissingParts())
            {
                if (part == null || part.def == null) continue;
                if (part.def.defName == partDefName) result.Add(part);
            }
            return result;
        }


        // ══════════════════════════════════════════════════════════════
        //  给男主穿装备（如果以后需要）
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// 查出这一局的主角（男主）。
        ///
        /// 【判定规则】取"玩家殖民者里 thingIDNumber 最小的那个"。
        /// thingIDNumber 是单调递增分配的，所以开局第一个被造出来的小人
        /// 编号一定最小。剧本里开局只有他一个人，所以这条规则很稳。
        ///
        /// 【返回 null 的情况】所有殖民者都死了 / 都在地图外（远行队里）。
        /// 调用方要处理 null —— 剧情里就用"你"这种不带名字的写法兜底。
        /// </summary>
        public static Pawn FindMainCharacter()
        {
            Map map = Find.AnyPlayerHomeMap;
            if (map == null) return null;

            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
            if (colonists == null || colonists.Count == 0) return null;

            Pawn best = null;
            for (int i = 0; i < colonists.Count; i++)
            {
                Pawn p = colonists[i];
                if (p == null || p.Destroyed || p.Dead) continue;
                if (best == null || p.thingIDNumber < best.thingIDNumber)
                {
                    best = p;
                }
            }
            return best;
        }
    }
}
