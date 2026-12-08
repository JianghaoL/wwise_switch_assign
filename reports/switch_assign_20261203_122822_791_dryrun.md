# Switch Container 自动分配报告

- 时间：2026-12-03 12:28:22
- Wwise：Wwise (2025.1.10.9233)
- 模式：预览（dry-run，未修改工程）

**汇总**：1 个容器｜新建 Switch 3｜新分配 4｜已正确 1｜错误 1｜警告 4

## Footstep_Switch
Group：Surface

| 动作 | 子对象 | Switch |
|---|---|---|
| 新建 Switch | | Wood |
| 分配 | Wood | Wood（新） |
| 新建 Switch | | mud |
| 分配 | mud | mud（新） |
| 分配 | stone | Stone |
| 移除分配 | Gravel | Dirt |
| 新建 Switch | | Gravel |
| 分配 | Gravel | Gravel（新） |

已正确分配（跳过）：Grass→Grass

| 级别 | 类型 | 说明 | 相关对象 |
|---|---|---|---|
| ❌ 错误 | InvalidName | 子对象名 "Wet Grass" 去前缀后为 "Wet Grass"，不是合法的 Switch 名（仅允许字母/数字/下划线），未新建也未分配 | Wet Grass |
| ⚠️ 警告 | LooseMatch | "stone" 与 Switch "Stone" 仅大小写/空格不同（Wwise 视为同名），已分配，建议统一命名 | stone, Stone |
| ⚠️ 警告 | EmptyAssignment | Switch "Snow" 没有同名子对象，也没有任何分配 → 运行时切到它会没声音 | Snow |
| ⚠️ 警告 | EmptyAssignment | Switch "Dirt" 没有同名子对象，也没有任何分配 → 运行时切到它会没声音 | Dirt |
| ⚠️ 警告 | SharedGroupImpact | 新建的 Switch [Wood, mud, Gravel] 在其他 2 个使用同一 Group 的容器里会是空分配 | Bodyfall_Switch, NoGroup_Switch |
| ℹ️ 信息 | ExtraAssignment | --exclusive：移除 "Gravel" 在 "Dirt" 上的分配 | Gravel, Dirt |
| ℹ️ 信息 | NoDefaultSwitch | 容器没有设置 Default Switch，游戏没有设过 Switch 时会使用默认值，建议检查 | Footstep_Switch |

