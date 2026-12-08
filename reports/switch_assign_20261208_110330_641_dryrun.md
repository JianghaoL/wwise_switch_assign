# Switch Container 自动分配报告

- 时间：2026-12-08 11:03:30
- Wwise：Wwise (2025.1.10.9233)
- 模式：预览（dry-run，未修改工程）

**汇总**：1 个容器｜新建 Switch 1｜新分配 1｜移除分配 0｜已正确 0｜错误 0｜警告 5

## Bodyfall_Switch
Group：Surface

| 动作 | 子对象 | Switch |
|---|---|---|
| 新建 Switch | | Body_Grass |
| 分配 | Body_Grass | Body_Grass（新） |

| 级别 | 类型 | 说明 | 相关对象 |
|---|---|---|---|
| ⚠️ 警告 | EmptyAssignment | Switch "Grass" 没有同名子对象，也没有任何分配 → 运行时切到它会没声音 | Grass |
| ⚠️ 警告 | EmptyAssignment | Switch "Stone" 没有同名子对象，也没有任何分配 → 运行时切到它会没声音 | Stone |
| ⚠️ 警告 | EmptyAssignment | Switch "Snow" 没有同名子对象，也没有任何分配 → 运行时切到它会没声音 | Snow |
| ⚠️ 警告 | EmptyAssignment | Switch "Dirt" 没有同名子对象，也没有任何分配 → 运行时切到它会没声音 | Dirt |
| ⚠️ 警告 | SharedGroupImpact | 新建的 Switch [Body_Grass] 在其他 2 个使用同一 Group 的容器里会是空分配 | NoGroup_Switch, Footstep_Switch |
| ℹ️ 信息 | NoDefaultSwitch | 容器没有设置 Default Switch，游戏没有设过 Switch 时会使用默认值，建议检查 | Bodyfall_Switch |

