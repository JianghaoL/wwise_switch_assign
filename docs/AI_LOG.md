# AI 协作记录（工具类第 1 题）

按时间顺序记录 AI 给出的错误或不可靠的方向，以及我是怎么发现的。
（前几条是搭骨架时已经发现并修掉的，后面实测时继续往下记。）

| # | AI 的说法 / 写法 | 实际情况 | 怎么发现的 | 怎么处理 |
|---|---|---|---|---|
| 1 | HTTP 客户端用 `PostAsJsonAsync` 发请求 | .NET 默认用 chunked 传输、不带 Content-Length，测试服务器解析失败，无法确定 Wwise 内置 HTTP 服务器能否接受 | 用假 WAAPI 服务器跑端到端，请求全部失败 | 改为 `StringContent` 发定长请求 |
| 2 | 直接用 `@SwitchGroupOrStateGroup` 引用里的 `type` 判断建 Switch 还是 State | 引用属性返回的对象不一定带 `type` 字段 | 复查 Adapter 代码时发现：type 为空时会默认建 Switch，State Group 的情况会出错 | 拿到 Group 的 GUID 后再查一次完整对象。**2024.1.3 实测确认**：引用属性只返回 `id` 和 `name` |
| 3 | 名字合法性检查放在匹配之前 | 子对象叫 `Grass `（尾随空格）时被判为非法名，但它其实应该算“大小写/空格不一致”的宽松匹配 | 写 `TrailingSpace_IsLooseMatchNotInvalidName` 测试时发现 | 调整顺序：先找已有 Switch，只有需要新建时才检查名字是否合法 |
| 4 | 同一秒内的预览和执行写到同一个报告文件 | 报告被覆盖 | 端到端测试时看到两次运行打印了同一个文件名 | 文件名加毫秒和 dryrun/apply 后缀 |
| 5 | 设计“空分配”检查时，把 Group 下所有子对象一视同仁 | State Group 永远自带一个 `None` State，还会被自动设为容器的 Default。按原逻辑它会被误报为“空分配” | 2024.1.3 探针：`state/14_group_children` 里出现了 `None` | 排除 type 为 State、名字为 `None` 的对象，加测试 `StateGroupBuiltInNone_IsNotReportedAsEmpty` |
| 6 | 假设 WAQL 查询不存在的对象会返回空数组 | 实际是 HTTP 500 + `ak.wwise.query.invalid_query`，message 里写 “Object not found” | 探针 `nogroup/13~15`（用全零 GUID 查询） | `WaapiException` 解析错误结构，`GetObjectAsync` 遇到 not found 时返回 null |
| 7 | 执行失败时只调用 `endGroup`（代码注释还写“保证撤销栈不处于打开状态”） | 这样已经完成的写入会留在工程里，结果是做了一半 | 复查探针 `getFunctions` 时看到 `undo.undo` 和 `undo.cancelGroup`，回头审视失败路径 | 改成：结束 group 后，如果已经写入过就执行一次 undo，做到全有或全无；加 `--debug-fail-after N` 用于测试 |
| 8 | 测试场景里假设 Wwise 允许同一个父对象下有两个同名子对象 `Mud` | 2024.1 不允许：把第二个对象改名为 `Mud` 时，Wwise 报错并退回原名 | 手工搭测试工程时发现（记在 Journal.md）；探针 `footsteps/11_children` 也只有 6 个子对象 | Planner 不用改（它本来就按“归一化 + 去前缀”后的名字判断重名）。改测试场景：用大小写变体和去前缀撞名来测重名；README 的“假设”一节说明完全同名在 Wwise 里不可能出现 |
| 9 | 默认“区分大小写”，只差大小写的（`stone` / `Stone`）只报告不分配 | Wwise 的对象名不区分大小写（`mud` 存在时不能建 `MUD`），所以 `stone` 和 `Stone` 在 Wwise 看来是同一个名字，也不可能再建出 `stone`。默认不分配反而和 Wwise 的规则相矛盾 | 手工测试 `MUD` 时 Wwise 报“已存在”（Journal.md） | 改为默认不区分大小写，分配并给警告；保留 `--strict-case` 作为严格模式 |
| 10 | 每个容器的计划各自执行，各自新建 Switch | 多选的两个容器共用同一个 Group、又都需要新建同名 Switch 时（例如都有子对象 `Ice`），第二次新建会因重名失败，导致整次执行被回滚 | 复查 2024 实测的多选报告（Footstep_Switch + Bodyfall_Switch 共用 Surface）时推演出来；这次的数据碰巧没触发 | 执行时记录本次已新建的 Switch（按 Group + 归一化名字），后面的容器直接复用；用假服务器复现并验证 |
| 11 | 修第 5 条时，直接把 State Group 自带的 `None` 从空分配检查里排除 | 和 Wwise 自己的判断不一致：2025 的 WAQL `hasEmptySwitchStateAssignment` 会把空的 `None` 算作空分配 | 用这条 WAQL 交叉验证时，`State_Switch` 被列出来了，可工具报告里它没有任何问题。在 Wwise 里把 `Alive` 也分配给 `None` 之后重跑，`State_Switch` 从结果里消失了，确认原因就是 `None` | 改为报“信息”级别（不报警告、也不隐藏），加测试 `StateGroupBuiltInNone_IsReportedAsInfoNotWarning`、`StateGroupNone_WithAssignment_IsNotReported` |

