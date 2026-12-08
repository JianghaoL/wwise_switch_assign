# Switch Container 自动分配报告

- 时间：2026-12-03 11:14:16
- Wwise：Wwise (2025.1.10.9233)
- 模式：预览（dry-run，未修改工程）

**汇总**：1 个容器｜新建 Switch 1｜新分配 2｜已正确 0｜错误 1｜警告 0

## FS_Prefix_Switch
Group：Material

| 动作 | 子对象 | Switch |
|---|---|---|
| 分配 | FS_Glass | Glass |
| 新建 Switch | | Cloth |
| 分配 | FS_Cloth | Cloth（新） |

| 级别 | 类型 | 说明 | 相关对象 |
|---|---|---|---|
| ❌ 错误 | DuplicateChildName | 有 2 个子对象对应同一个 Switch 名 "Metal"，全部跳过 | FS_Metal, Metal |
| ℹ️ 信息 | NoDefaultSwitch | 容器没有设置 Default Switch，游戏没有设过 Switch 时会使用默认值，建议检查 | FS_Prefix_Switch |

