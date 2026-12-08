# Wwise Switch Container 自动分配工具（工具类 · 第 1 题）

> 已在 **Wwise 2024.1.3.8749** 和 **Wwise 2025.1.10.9233** 上实测通过（见第 4 节）。

选中一个或多个 Switch Container，把子对象按名字分配给同名的 Switch；Switch 不存在就在 Group 下新建。
默认只预览（dry-run），确认后再执行；整个执行过程在 Wwise 里只需一次 Ctrl+Z 即可撤销。
名字对不上、重名、会造成空分配等情况都会写进报告。

---

## 1. 怎么运行

### 环境
- Wwise 2024.1.x 或 2025.1.x，打开工程，在 **Project > User Preferences** 里启用 Wwise Authoring API（HTTP 端口默认 8090）
- 运行：直接用发布好的 `SwitchAssign.exe`（自包含，不需要装 .NET）
- 从源码构建：.NET 8 SDK

```bash
# 构建 + 单元测试
dotnet build
dotnet test

# 发布单文件 exe
dotnet publish src/SwitchAssign.Cli -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o dist
```

### 方式 A：Wwise 右键菜单（推荐）
1. 把 `dist/SwitchAssign.exe` 放到 `C:/Tools/SwitchAssign/`（或者修改 `addon/SwitchAssign.json` 里的 `program` 路径）
2. 把 `addon/SwitchAssign.json` 拷到 `%APPDATA%\Audiokinetic\Wwise\Add-ons\Commands\`
3. 重启 Wwise
4. 在 Switch Container 上右键 → **Switch Assign → 预览 / 执行分配**（可多选）。控制台输出会显示在 Wwise 的 Logs 视图（`redirectOutputs`），完整报告同时写入 `--report-dir` 指定的目录

### 方式 B：命令行
```
SwitchAssign [GUID ...] [--apply] [--group <GUID|路径>] [--strip-prefix <前缀>] [--strict-case] [--exclusive] [--port 8090] [--report-dir <目录>]
```
- 不传 GUID：使用 Wwise 当前选中的对象
- 不加 `--apply`：只预览，不修改工程
- 退出码：0 成功｜1 有错误级别的问题｜2 连接/WAAPI 调用失败，或执行失败已回滚｜3 参数错误
- `--debug-fail-after N`：仅用于测试，在第 N 次写入成功后模拟一次失败，用来验证自动回滚

---

## 2. 假设（题目没写清楚的地方）

| 问题 | 我的处理 |
|---|---|
| “指定的 Switch Group” 是什么 | 默认使用容器自己绑定的 Group。容器没有绑定时，可以用 `--group` 指定，工具会先帮容器绑定；如果容器已经绑定了另一个 Group，为安全起见拒绝覆盖 |
| 名字怎么算“相同” | 跟随 Wwise 的规则：实测 Wwise 2024.1 的对象名**不区分大小写**（`mud` 存在时，再建 `MUD` 会报“已存在”）。所以默认忽略大小写和首尾空格来匹配：只差大小写的（如子对象 `stone` 和 Switch `Stone`）照常分配，但在报告里给一条警告，建议统一命名。加 `--strict-case` 则只报告、不分配。可用 `--strip-prefix` 去掉子对象的统一前缀 |
| 多个子对象同名 | 实测 Wwise 2024.1 不允许同一父对象下有同名的子对象，而且判断时不区分大小写，所以实际只会在去前缀后撞名（如 `FS_Metal` 和 `Metal` 在 `--strip-prefix FS_` 下都变成 `Metal`）。Planner 仍按“归一化 + 去前缀”后的名字检查重名，不依赖 Wwise 的这条约束。这时不知道该选哪个，所以全部不分配，在报告里列为错误 |
| “名称对不上” | 拆成三类报告：① 子对象名不能当 Switch 名 ② Group 里的 Switch 没有对应子对象（空分配，运行时会静音） ③ 子对象还被分到另一个不同名的 Switch |
| 子对象已被分到别的 Switch | 默认保留，只报告；`--exclusive` 时移除 |
| Switch 名的合法字符 | 只接受字母、数字、下划线（因为 Switch 名会进入生成的头文件）。不合法的名字不新建 |
| State Group | 容器绑定的是 State Group 时，按同样逻辑新建 State 并分配。State Group 自带的 `None` State 如果没有分配对象，只报“信息”级别，不报警告：它留空通常是有意的（表示静音）。之所以不完全隐藏，是因为 2025 的 WAQL `hasEmptySwitchStateAssignment` 实测也把空的 `None` 算作空分配，工具和 Wwise 自己的检查保持一致 |
| Music Switch Container | 不支持（分配机制不同），选中时报错并跳过 |

---

## 3. 关键设计取舍

**分层：纯函数 Planner + 副作用 Applier。**
`Snapshot`（只读数据）→ `Planner.Build`（纯函数，不碰 Wwise）→ `Plan`（要做哪些动作、有哪些问题）→ `WwiseAdapter.ApplyAsync`（执行）。
所有“该不该改”的决定都在 Planner 里，可以离线单元测试，也方便以后接 GUI（GUI 只需要展示 Plan）。

**默认预览，执行可整体撤销，失败自动回滚。** 写操作包在 `ak.wwise.core.undo.beginGroup/endGroup` 里，在 Wwise 里按一次 Ctrl+Z 即可撤销；没有任何改动时不开 undo group。执行到一半失败时，如果已经写入过，就结束 group 后立即执行一次 `undo.undo`，保证结果是全有或全无。`--debug-fail-after N` 可以模拟第 N+1 次写入失败，用来验证这条路径。

**2024 / 2025 兼容。**
- 2025.1 把顶层层级改了名（`\Actor-Mixer Hierarchy` → `\Containers` 等），Actor-Mixer 对象也改了名。本工具**全程只用 GUID**，不拼路径、不依赖这些类型名，从根上避开这类差异。
- 启动时用 `ak.wwise.core.getInfo` 读版本，用 `ak.wwise.waapi.getFunctions` 检查依赖的函数是否都在，缺了就直接报错退出，而不是执行到一半才失败。
- 所有 WAAPI 调用集中在 `WwiseAdapter` 一个类里。
- WAAPI 出错时返回 HTTP 500 + `{uri, message, details}`（2024.1.3 实测），统一解析成 `WaapiException`；“对象不存在”单独识别。
- **实测结论（2024.1.3 ↔ 2025.1.10，用 `tools/probe.ps1` 对比）**：本工具依赖的所有 WAAPI 接口，参数结构、返回格式、错误格式都完全相同；2025 只是在 schema 里补了 `description`、`onNameConflict` 的写法从 `enum` 改成 `oneOf`（取值不变），并新增了一些本工具不用的函数。工程迁移到 2025 后，对象 GUID 保持不变。所以兼容性风险集中在路径和类型名上，而“全程用 GUID”这个策略正好避开了它们。原始数据在 `probe_out/`，对比记录在 `docs/TEST_PLAN.md` 第 4 节。
- **用 Wwise 自己的检查交叉验证**：2025 新增的 WAQL `hasEmptySwitchStateAssignment` 能找出有空分配的容器。测试工程中，它返回的容器名单和工具报告里有空分配/重名问题的容器完全一致（见 `docs/TEST_PLAN.md`）。

**用 HTTP 而不是 WAMP。** 本工具只需要“调用”，不需要“订阅”，HTTP（`POST /waapi`）不依赖任何第三方库。以后 GUI 要跟随 Wwise 的选中变化时，再加一个 WAMP 客户端实现同一个 `IWaapiClient` 接口。

**为什么选 C#，而不是更常见的 Python。**
- **熟悉度决定迭代速度。** 我日常写的是Unity/C#和JUCE/C++，Python不算熟练。Python的优势主要是有现成的 `waapi-client`；但WAAPI本身和语言无关，本工具只需要“调用”，用.net自带的 `HttpClient` 走HTTP接口就够了，不需要任何第三方库。所以在这道题上，Python对我没有决定性的优势。
- **交付给音频设计师更省事。** `dotnet publish`能生成自包含的单文件 exe，使用者不需要安装Python或.NET的环境，Command Add-on直接指向这个exe即可。
- **为 GUI 留好位置。** Core是一个纯C#类库，CLI只是其中一个入口。之后可以做Avalonia预览窗口，直接引用Core即可，不用重写任何逻辑。
- **类型帮忙守住设计。** `Plan` 里的动作（`CreateSwitch` / `Assign` / `Unassign` / `SetGroup`）和问题类型（`IssueKind`、`Severity`）都是 record 和 enum，执行器、报告、测试都按类型处理，写错时编译器或测试会马上指出来。
- **代价**：自包含的exe有几十 MB；C#的WAAPI社区生态比py小。这次只用到HTTP调用，没有受影响；如果以后需要订阅Wwise事件（比如跟随选中对象），要自己接一个WAMP客户端。

**新建 Switch 会影响其他容器。** 同一个 Switch Group 可能被多个 Switch Container 共用，在一个容器里新建 Switch，会让其他容器出现空分配，所以报告里会单独列出受影响的容器。

---

## 4. 我是怎么验证的

### 离线单元测试（`tests/SwitchAssign.Tests`，不需要 Wwise）
| 场景 | 测试 |
|---|---|
| Switch 都存在，按名分配 | `AllSwitchesExist_AssignsEachChildToSameName` |
| Switch 缺失 → 新建并分配 | `MissingSwitch_IsCreatedThenAssigned` |
| 已正确分配 → 不改动 | `AlreadyAssigned_ProducesNoActions` |
| 幂等：执行后再跑一次无改动 | `RunningTwice_SecondRunHasNoChanges` |
| 去前缀匹配 | `StripPrefix_MatchesSwitchWithoutPrefix` |
| 重名 / 归一化后重名 / 不重复新建 | `DuplicateChildNames_*`、`NamesThatCollideOnlyAfterNormalization_*`、`DuplicateMissingSwitch_*` |
| 尾随空格算宽松匹配，不算非法名 | `TrailingSpace_IsLooseMatchNotInvalidName` |
| 非法名字 | `InvalidName_IsNotCreated` |
| 空分配 / 手动复用不算空 | `SwitchWithoutChild_*`、`SwitchWithoutSameNameChild_ButManuallyAssigned_*` |
| Group 缺失 / 覆盖 / 冲突 | `NoGroup_*`、`GroupOverride_*` |
| 共用 Group 的影响 | `CreatingSwitch_InSharedGroup_*` |
| 去前缀后撞名（Wwise 唯一可能出现重名的途径） | `StripPrefix_CollisionWithUnprefixedSibling_IsDuplicate` |
| 大小写：默认分配并警告 / `--strict-case` 只报告 | `CaseMismatch_DefaultAssignsToExistingSwitchWithWarning`、`CaseMismatch_WithStrictCase_*` |
| State Group 自带的 `None`：空时报信息，有分配时不报 | `StateGroupBuiltInNone_IsReportedAsInfoNotWarning`、`StateGroupNone_WithAssignment_IsNotReported` |
| 没有 Default Switch | `NoDefaultSwitch_IsInfo` |
| 额外分配：默认只报告；已正确分配、需要新建 Switch 时也能发现 | `ExtraAssignment_DefaultOnlyReports`、`ExtraAssignment_WhenAlreadyCorrectlyAssigned_*`、`ExtraAssignment_WhenSwitchIsNew_*` |
| `--exclusive`：移除额外分配；移空的 Switch 要报空分配；不加时不算空 | `ExtraAssignment_ExclusiveRemovesIt`、`Exclusive_RemovingLastAssignment_ReportsEmptySwitch`、`WithoutExclusive_SwitchWithOnlyExtraAssignment_IsNotEmpty` |

共 28 个测试，全部通过。

### 端到端（假 WAAPI 服务器）
`tools/fake_waapi_server.py` 模拟了一个包含上面所有边界情况的容器（返回格式已按 2024.1.3 实测对齐），用来离线验证 JSON 收发、报告输出、退出码、预览→执行→再执行（第二次无改动）、“没有改动时不开 undo group”、`--debug-fail-after` 触发的自动回滚（只有写入过才 undo），以及多选容器共用 Group 时同名 Switch 只建一次。

### 真实 Wwise（2024.1.3.8749 与 2025.1.10.9233 各一遍）
测试工程结构、每种情况的预期结果和检查清单见 `docs/TEST_PLAN.md`。2025 用的是同一个测试工程复制一份后迁移过去的，两边的起点完全一致。

| 验证项 | 2024.1.3 | 2025.1.10 | 证据 |
|---|---|---|---|
| WAAPI 接口探针（参数、返回、错误格式） | ✅ | ✅ 与 2024 完全一致 | `probe_out/`，`docs/TEST_PLAN.md` 第 4 节 |
| 预览：Footstep / NoGroup / Not_A_Switch / State / 去前缀 / 多选 | ✅ 与预期一致 | ✅ 6 份报告与 2024 **逐字相同**（只差时间和版本号） | `reports/`，截图 `*_4.1.png` |
| 失败自动回滚（`--debug-fail-after`） | ✅ | ✅ | 截图 `*_4.3.png`：Edit 菜单显示 “Can't Undo” + “Redo Auto-assign…” |
| 执行 → Contents Editor 核对 | ✅ | ✅ | 截图 `*_4.4.png` |
| 幂等：再执行一次无改动 | ✅ | ✅ | `reports/` |
| 一次 Ctrl+Z 全部撤销 | ✅ | ✅ | 截图 `*_4.6.png` |
| State / 去前缀 / `--group` 执行 | — | ✅ | 截图 `2025_4.7_*.png` |
| 额外分配与 `--exclusive`（`Gravel` 同时挂在 `Dirt` 上） | — | ✅ 报告、移除、`Dirt` 移空后的空分配警告都符合预期 | `reports/` |
| Command Add-on 右键菜单 | ✅ | ✅ | |
| 与 Wwise 自身检查交叉验证（WAQL `hasEmptySwitchStateAssignment`） | 不适用 | ✅ 5 个容器结论一致 | `docs/TEST_PLAN.md` |

实测中发现并修正的问题（State Group 的 `None`、Wwise 名字不区分大小写、错误格式、失败回滚、多选重复新建等）都记录在 `docs/AI_LOG.md`。

---

## 5. 已知局限
- 不支持 Music Switch Container
- Switch 名只接受 `[A-Za-z0-9_]`，可能比实际项目的命名规范更严格
- 重名时整组跳过，不会尝试猜测
- 工具假设“子对象名 = Switch 名”这一命名约定。如果共用同一个 Group 的容器命名风格不一致，会把 Group 弄乱：例如 2024 实测中，`Bodyfall_Switch` 的子对象 `Body_Grass` 会被新建成 Switch `Body_Grass`，同时报告 Grass/Stone/Snow/Dirt 四个空分配。这种情况应该先用 `--strip-prefix Body_` 预览，报告里的 SharedGroupImpact 警告就是用来提前发现这类问题的
- 多选且共用 Group 时，报告汇总里的“新建 Switch”数是按每个容器的计划累加的；实际执行时同名 Switch 只建一次（执行日志里显示“复用”）
- 依赖 WAAPI HTTP 端口；Wwise 关闭或未启用 WAAPI 时直接报错退出
- 执行失败并回滚时，只在控制台输出失败原因和回滚情况，不生成报告文件
- 多选时，所有容器的计划都基于执行前的快照计算，所以报告里 SharedGroupImpact 的提示不会考虑同一批次里其他容器的改动
- 回滚依赖 `ak.wwise.core.undo.undo` 撤销的正好是本次 undo group，这一点已在两个版本上实测确认；如果 Wwise 以后改变撤销栈的行为，需要重新验证
- `addon/SwitchAssign.json` 里 exe 的路径写死为 `C:/Tools/SwitchAssign/`，安装到其他位置时需要手动修改

---

## 6. AI 在哪里写错过、我是怎么发现的
完整记录见 `docs/AI_LOG.md`（目前共 11 条）。发现问题的途径主要有三种：

- **单元测试和假服务器**：例如 HTTP 请求默认用 chunked 传输、名字合法性检查放错了位置、报告文件互相覆盖
- **真实 Wwise 探针和实测**：例如引用属性不带 `type`、查询不存在的对象时直接报错、State Group 自带 `None`、Wwise 的对象名不区分大小写、不允许同名的兄弟对象
- **复查报告、做交叉验证**：例如多选容器时会重复新建同名 Switch；用 2025 的 WAQL 做对照实验后发现，直接排除 `None` 和 Wwise 自己的判断不一致

AI 给出的大多数WAAPI假设是对的，但凡是涉及“Wwise实际会怎么做”的细节，都要靠实测确认（可能因版本、社区讨论等因素的影响）。所以我先让AI做了探针脚本，把每个假设都对照真实返回检查一遍，再进入功能测试。
