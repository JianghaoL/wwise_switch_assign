# 真实 Wwise 验证计划（2024.1 / 2025.1）

## 0. 注意事项
- **不要同时开两个版本的 Wwise**，它们会抢同一个 WAAPI 端口（HTTP 8090 / WAMP 8080）。
- 2024 的工程用 2025 打开时会**迁移并改写工程文件**（2025.1 改了工程目录结构）。先在 2024 里建好测试工程，**复制一份**再用 2025 打开。这样同时也验证了“迁移过来的旧工程”这种真实场景。
- 两个版本都在 **Project > User Preferences** 里勾选启用 Wwise Authoring API，HTTP 端口保持 8090。

## 1. 测试工程结构（在 2024.1 里手工建一次，约 10 分钟）

工程名：`SwitchAssignTest`。层级根目录下建一个 Work Unit：`SwitchAssign_Fixture`。

**Switch Group** `Surface`，下面有 4 个 Switch：`Grass`、`Stone`、`Snow`、`Dirt`

| 对象 | 类型 | 设置 | 用来测什么 |
|---|---|---|---|
| `Footstep_Switch` | Switch Container | Group = Surface；**不设** Default Switch | 主测试对象 |
| ├ `Grass` | Sound (SFX) | 手动分配给 Switch `Grass` | 已正确 → 跳过 |
| ├ `Wood` | Sound | 不分配 | 缺 Switch → 新建 + 分配 |
| ├ `mud` | Sound | 不分配 | 缺 Switch → 新建一个小写的 `mud` |
| ├ `stone` | Sound | 不分配 | 大小写不一致 |
| ├ `Wet Grass` | Sound | 不分配 | 非法 Switch 名（含空格） |
| └ `Gravel` | Sound | 手动分配给 Switch `Dirt` | 缺 Switch + 额外分配；同时让 Dirt 不算空分配 |
| `Bodyfall_Switch` | Switch Container | Group = Surface，任意 1 个子对象 | 共用 Group 的影响 |
| `NoGroup_Switch` | Switch Container | **不设** Group，1 个子对象 `Grass` | 无 Group |
| `Not_A_Switch` | Random Container | 任意 | 类型不对 |
| `FS_Prefix_Switch` | Switch Container | Group = Material（Switch：Metal、Glass）；子对象 `FS_Metal`、`FS_Glass`、`FS_Cloth`、**`Metal`**，都不分配 | 去前缀 + 去前缀后撞名 |
| `State_Switch` | Switch Container | Group = State `PlayerState`（Alive、Dead，自带 None）；子对象 `Alive`、`Dead`、`Hurt`，都不分配 | State Group、`None` 不误报 |

> 实测（Journal.md）：2024.1 不允许同一父对象下有同名的子对象，而且不区分大小写（`mud` 存在时建 `MUD` 也报“已存在”）。所以重名只用 `FS_Prefix_Switch` 里的去前缀撞名（`FS_Metal` + `Metal`）来测。

## 2. 预期结果

### 选中 `Footstep_Switch` 预览（dry-run）
| 项 | 预期 |
|---|---|
| 新建 Switch | `Wood`、`Gravel`、`mud` |
| 新分配 | `Wood → Wood`、`Gravel → Gravel`、`mud → mud`、`stone → Stone` |
| 已正确（跳过） | `Grass → Grass` |
| 新建 Switch（补充） | 还会新建 `mud` 并分配 `mud → mud` |
| ❌ InvalidName | `Wet Grass` |
| ⚠️ LooseMatch | `stone` / `Stone`：已分配，提示统一命名 |
| ⚠️ EmptyAssignment | `Snow`（只有它；`Stone` 被 stone 认领、`Dirt` 有 Gravel） |
| ⚠️ SharedGroupImpact | 列出 `Bodyfall_Switch` |
| ⚠️ ExtraAssignment | `Gravel` 还在 `Dirt` 上（**补完 Planner 第 6 步之后**才会出现） |
| ℹ️ NoDefaultSwitch | `Footstep_Switch` |
| 退出码 | 1（有错误级别问题） |

### 其他选中情况
| 选中 | 预期 |
|---|---|
| `NoGroup_Switch` | ❌ NoGroup，无动作 |
| `NoGroup_Switch` + `--group "{Surface 的 GUID}"` | 先绑定 Group，再新建 / 分配 |
| `Not_A_Switch` | ❌ NotASwitchContainer |
| 同时多选 `Footstep_Switch` + `Bodyfall_Switch` | 两个容器分别出报告；Bodyfall 会提议新建 `Body_Grass`（命名约定不一致的例子） |
| 多选两个共用 Group、都要新建同名 Switch 的容器（可选：在 Bodyfall 下临时加一个 `Ice`，Footstep 下也加一个 `Ice`）+ `--apply` | `Ice` 只新建一次，第二个容器的执行日志显示“复用” |
| `--strict-case` | `stone` 不分配，只报 LooseMatch |
| `FS_Prefix_Switch` + `--strip-prefix FS_` | `FS_Glass → Glass`；新建 `Cloth` 并分配；`FS_Metal` 和 `Metal` 去前缀后撞名 → ❌ DuplicateChildName，两个都不分配 |
| `State_Switch` | 新建 State `Hurt`；`Alive`、`Dead`、`Hurt` 分配到同名 State；`None` 不报空分配 |

## 3. 执行检查清单（每个版本各做一遍）

- [ ] `tools\probe.ps1` 跑一遍，存下原始 JSON
- [ ] 预览：报告与上表一致
- [ ] `--apply`：在 Contents Editor / Switch 分配视图里核对，`Wood`、`Gravel` 已建，分配正确
- [ ] 再跑一次 `--apply`：新建 0、新分配 0
- [ ] `--apply --debug-fail-after 1`：报“已自动回滚”，Wwise 里确认没有残留的新 Switch / 分配，撤销历史里也没有多出条目
- [ ] Wwise 里按 **一次** Ctrl+Z：本次所有新建和分配全部撤销；Edit 菜单里的撤销项名字是 `Auto-assign Switch Container children`
- [ ] Command Add-on：右键菜单出现、多选时能正常运行、输出出现在 Logs 视图
- [ ] 截图存到 `docs/screenshots/<版本>_*.png`

## 4. 结果记录

| 检查项 | 2024.1.3.8749 | 2025.1.10.9233 | 差异 / 备注 |
|---|---|---|---|
| 依赖函数都存在 | ✅ 全部存在，另有 `undo.undo`、`undo.cancelGroup`、`log.addItem` | ✅ 全部存在；没有删除任何函数，新增了 10 个（如 `workUnit.load/unload`、`mediaPool.get`），本工具都不用 | |
| `getAssignments` 返回字段名 | ✅ `return[]`，每项 `{child, stateOrSwitch}`（GUID） | ✅ 相同 | |
| `addAssignment` / `removeAssignment` 参数 | ✅ `child`, `stateOrSwitch` | ✅ 相同 | |
| `object.create` 参数 | ✅ `parent`, `type`, `name`；`onNameConflict` ∈ rename / replace / fail / merge | ✅ 参数相同；`onNameConflict` 的 schema 写法从 `enum` 改成 `oneOf`，取值不变 | |
| `setReference` 参数 | ✅ `object`, `reference`, `value`（另有可选 `platform`） | ✅ 相同 | |
| `undo.endGroup` 参数 | ✅ `displayName`（必填） | ✅ 相同 | |
| 引用属性是否带 `type` | ❌ 不带，只有 `id` 和 `name` → 需要再查一次 Group | 相同：不带 | |
| 未设置的引用属性长什么样 | `{"id": "{00000000-…}"}`，没有 `name` | 相同 | |
| State Group 的 Default | 自动设为 `None` | 相同：`None` | |
| State Group 的子对象 | 自带 `None` State → Planner 已排除 | 相同：自带 `None` | |
| `referencesTo` 能否用 | ✅ 返回 Footstep_Switch 和 Bodyfall_Switch | ✅ 相同 | |
| 兜底查询 `$ from type SwitchContainer` | ✅ 可用 | ✅ 相同（返回顺序不同，不影响） | |
| 错误响应的格式 | HTTP 500 + `{uri, message, details}`；对象不存在 = `ak.wwise.query.invalid_query` + "Object not found" | 相同 | |
| 同名子对象 | 不允许，且不区分大小写（`mud` 存在时建 `MUD` 报“已存在”） | 未单独测（工程是从 2024 复制迁移过来的） | |
| 预览结果符合预期 |✅ | ✅ 6 份预览报告与 2024 逐字相同（只差时间和版本号） | |
| 执行 / 幂等 / 撤销 |✅ | ✅ | |
| 失败回滚（`--debug-fail-after 1`） |✅ | ✅ 截图 `2025_4.3.png`：Can't Undo + Redo Auto-assign… | |
| 4.7 其他执行（State / 去前缀 / `--group`） | 未做 | ✅ 截图 `2025_4.7_*.png` | |
| Command Add-on |✅ | ✅ | |
| 交叉验证：2025 WAQL `hasEmptySwitchStateAssignment` | 不适用（2025 新增） | 4.7 之后运行，返回全部 5 个容器；其中 4 个与工具的空分配/重名报告一致。`State_Switch` 的 Alive/Dead/Hurt 都已分配，只剩 `None` 是空的（截图 `2025_4.7_state.png`），当时工具不报它，但 Wwise 报了。控制实验：把 `Alive` 也分配给 `None` 后重跑，`State_Switch` 从结果里消失，确认 Wwise 会把空的 `None` 算作空分配。工具已改为对空 `None` 报“信息”级别，现在 5 个容器和 Wwise 的结论完全一致 | |

**2024 ↔ 2025 探针对比结论**：忽略 JSON 字段顺序和 schema 里新增的 `description` 之后，本工具依赖的所有接口（参数结构、返回格式、错误格式）完全相同。迁移后对象的 GUID 不变（两个版本探针里同一对象的 GUID 一致）。两个版本真正的差异在工程层面（2025 顶层层级改名、工程目录结构迁移），本工具全程使用 GUID，不受影响。
