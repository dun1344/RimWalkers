# RimWalkers CG / 素材位置清单

用途：以稳定节点 ID 和资源路径锁定素材位置。当前剧情只是工程框架稿，后续由用户精修文本；正式素材全部由用户准备。

## 使用规则

1. `节点 ID` 是位置锚点，润色、补图时不要随意改动。
2. JSON 资源路径相对 `Textures`，不带 `.png`；例如 `Story/cg_treatment` 对应 `Textures/Story/cg_treatment.png`。
3. 用户补图时按本表文件名放入对应目录。保持路径不变，即可保留节点绑定；若改路径，必须同步修改本清单与 `Story/Story_Milira.json`。
4. 以下节点均按实际 JSON 登记，不再沿用设计稿中尚未创建的节点范围。CG 作为 `background` 显示，不额外叠加立绘。
5. 所有状态当前均为“用户待补”，不是已生成的占位图片。缺图时窗口退化为黑底/无立绘，不等于资源已完成。
6. 图结构可达性与游戏内章节顺序是不同检查；静态通过不能代替推迟信件、存读档及新档实测。

## 背景 / 立绘实际绑定

> 每行列出全部实际引用节点，便于脚本双向核对。不要用不存在的计划范围替代。

| 类型 | 资源路径 | 实际文件 | 当前绑定节点 | 状态 |
| --- | --- | --- | --- | --- |
| 背景 | `Story/bg_tianjiang_village` | `Textures/Story/bg_tianjiang_village.png` | `pro_01`, `pro_02`, `pro_03`, `pro_04`, `pro_05`, `pro_06`, `pro_07`, `pro_08`, `pro_09`, `pro_10`, `pro_29`, `pro_30`, `pro_31`, `pro_32`, `pro_33`, `pro_34`, `pro_35`, `pro_36` | 用户待补 |
| 背景 | `Story/bg_tianjiang_wild` | `Textures/Story/bg_tianjiang_wild.png` | `pro_11`, `pro_12`, `pro_13`, `pro_14`, `pro_15`, `pro_16`, `pro_17`, `pro_18`, `pro_19`, `pro_20`, `pro_21`, `pro_22`, `pro_23`, `pro_24`, `pro_25`, `pro_26`, `pro_27`, `pro_28`, `act2_01`, `act2_02`, `act2_03`, `act2_04`, `act2_05`, `act2_06`, `act2_07`, `act2_08`, `act2_rain_01`, `act2_rain_02`, `act2_rain_03`, `act2_rain_04`, `act2_rain_05`, `choice_act2_rain`, `act2_rain_stay`, `act2_rain_team`, `act2_end` | 用户待补 |
| 背景 | `Story/bg_tianjiang_night` | `Textures/Story/bg_tianjiang_night.png` | `pro_37`, `pro_38`, `pro_39`, `pro_40`, `pro_41`, `pro_42`, `pro_43`, `pro_44`, `pro_45`, `pro_46`, `pro_47`, `pro_48`, `pro_49`, `meet_1`, `meet_2`, `act3_night_01`, `act3_night_02`, `act3_night_03`, `act3_night_04`, `choice_act3_eve`, `act3_eve_future`, `act3_eve_light`, `act3_end` | 用户待补 |
| 背景 | `Story/bg_tianjiang_wing` | `Textures/Story/bg_tianjiang_wing.png` | `meet_3`, `meet_4`, `meet_5`, `meet_6`, `meet_choice`, `route_ground`, `route_ground_2`, `route_care`, `route_care_2` | 用户待补 |
| 背景 | `Story/bg_tianjiang_cabin` | `Textures/Story/bg_tianjiang_cabin.png` | `act1_01`, `act1_02`, `act1_03`, `act1_04`, `choice_act1_soup`, `act1_soup_soft`, `act1_soup_firm`, `act1_cure_01`, `act1_cure_02`, `act1_cure_03`, `act1_05`, `act1_06`, `act1_07`, `act1_end` | 用户待补 |
| 背景 | `Story/bg_tianjiang_beacon` | `Textures/Story/bg_tianjiang_beacon.png` | `act3_01`, `act3_02`, `act3_03`, `act3_04`, `act3_05`, `act4_01`, `act4_02`, `act4_03`, `choice_climax`, `be1_start`, `be1_01`, `be1_02`, `be1_04`, `be1_05`, `be1_end`, `be2_start`, `be2_01`, `be2_02`, `be2_04`, `be2_05`, `be2_end`, `ge_start`, `ge_01`, `ge_02`, `ge_03`, `ge_04`, `ge_06`, `ge_07`, `ge_end` | 用户待补 |
| 立绘 | `Story/heroine_sailin` | `Textures/Story/heroine_sailin.png` | `pro_20`, `pro_21`, `pro_22`, `pro_23`, `pro_24`, `pro_25`, `pro_26`, `pro_27`, `pro_28`, `meet_3`, `meet_4`, `meet_5`, `meet_6`, `meet_choice`, `route_ground`, `route_ground_2`, `route_care`, `route_care_2`, `act1_03`, `act1_cure_03`, `act1_06`, `act1_07`, `act2_02`, `act2_06`, `act2_rain_02`, `act2_rain_04`, `act3_02`, `act3_05`, `act3_night_01`, `act3_night_03`, `act3_night_04`, `act4_02`, `be2_01`, `ge_01`, `ge_06`, `ge_07` | 用户待补 |

## CG 实际绑定

> 六张 CG 当前均已在 JSON 绑定；“已绑定”仅指位置，不代表图片已存在。剧情用途是临时稿说明，用户可以润色；保留锚点和路径即可。

| CG ID | 类型 | 资源路径 | 实际文件 | 绑定节点 ID | 触发条件 | 剧情用途 | 状态 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `CG_01_treatment` | CG | `Story/cg_treatment` | `Textures/Story/cg_treatment.png` | `act1_cure_04` | 第一幕进入该节点即显示；热汤选择两分支均汇合至此 | 救治、包扎断翼与初次信任 | 用户待补 |
| `CG_02_rain_hold` | CG | `Story/cg_rain_hold` | `Textures/Story/cg_rain_hold.png` | `act2_rain_06` | 第二幕进入该节点即显示，位于 `choice_act2_rain` 之前 | 雨夜挽留 | 用户待补 |
| `CG_03_promise` | CG | `Story/cg_promise` | `Textures/Story/cg_promise.png` | `act3_night_05` | 第三幕进入该节点即显示，位于 `choice_act3_eve` 之前 | 月下誓约、信物交付 | 用户待补 |
| `CG_BE1_hero_death` | CG | `Story/cg_be1_hero_death` | `Textures/Story/cg_be1_hero_death.png` | `be1_end_03` | `choice_climax` 第一项进入 `be1_start` 后沿链路到达 | 男主死亡坏结局 CG；真正的段落终点是 `be1_end` | 用户待补 |
| `CG_BE2_heroine_fade` | CG | `Story/cg_be2_heroine_fade` | `Textures/Story/cg_be2_heroine_fade.png` | `be2_end_03` | `choice_climax` 第二项进入 `be2_start` 后沿链路到达 | 女主死亡坏结局 CG；真正的段落终点是 `be2_end` | 用户待补 |
| `CG_GE_dawn` | CG | `Story/cg_ge_dawn` | `Textures/Story/cg_ge_dawn.png` | `ge_end_05` | `choice_climax` 第三项进入 `ge_start` 后沿链路到达 | 好结局 / 剧情通关 CG；真正的段落终点是 `ge_end` | 用户待补 |

## 自检与交付边界

运行：`python Story/audit_framework.py`（需要可用的 Python 3）。

- 检查 JSON 重复键、目标节点存在、从入口/里程碑根节点的静态覆盖、环路、终局三支各自终点。
- 检查清单中全部素材的绑定节点集合与 JSON 双向一致，以及六张 CG 的固定锚点。
- 报告 13 项资源文件存在性；当前全部为用户待补，不能称作已补图。
- 核对三个幕间里程碑的前置节点和 7/14/20 天门槛；重复里程碑、节点或信件中的字面量 `\n` 会报错；报告换行编码统计。
- 这个脚本不启动 RimWorld，不能证明游戏内章节时序、渲染或存读档正确；这些需要另行测试。
- 三结局目前是剧情文本与 CG 演出链路；没有据此实现真实 Pawn 死亡、原版胜利或游戏结束。
