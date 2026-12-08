using System.Text.Json.Nodes;

namespace SwitchAssign.Core.Waapi;

public sealed record WwiseInfo(int Year, int Major, int Minor, int Build, string DisplayName, IReadOnlySet<string> Functions)
{
    public bool Is2025OrNewer => Year >= 2025;
    public bool Has(string fn) => Functions.Count == 0 || Functions.Contains(fn); // 拿不到函数表时乐观处理
    public override string ToString() => $"{DisplayName} ({Year}.{Major}.{Minor}.{Build})";
}

/// <summary>
/// 所有和 Wwise 版本有关的差异都只允许出现在这个类里。
///
/// 已知 2025.1 的变化：顶层层级改名（\Actor-Mixer Hierarchy → \Containers，\Master-Mixer Hierarchy → \Busses），
/// Actor-Mixer 对象改名。策略：全程只用 GUID，不拼路径、不依赖这些类型名，从根上避开。
///
/// 需要在两个版本上实测确认（标了 TODO(验证) 的地方）：
///   - switchContainer.getAssignments / addAssignment / removeAssignment 的参数和返回格式是否一致
///   - WAQL 语句在两个版本上的结果是否一致
/// </summary>
public sealed class WwiseAdapter(IWaapiClient waapi)
{
    // WAAPI 函数名集中放在这里，便于在 README 里列出“依赖了哪些 API”
    public const string FnGetInfo = "ak.wwise.core.getInfo";
    public const string FnGetFunctions = "ak.wwise.waapi.getFunctions";
    public const string FnObjectGet = "ak.wwise.core.object.get";
    public const string FnObjectCreate = "ak.wwise.core.object.create";
    public const string FnSetReference = "ak.wwise.core.object.setReference";
    public const string FnGetAssignments = "ak.wwise.core.switchContainer.getAssignments";
    public const string FnAddAssignment = "ak.wwise.core.switchContainer.addAssignment";
    public const string FnRemoveAssignment = "ak.wwise.core.switchContainer.removeAssignment";
    public const string FnUndoBegin = "ak.wwise.core.undo.beginGroup";
    public const string FnUndoEnd = "ak.wwise.core.undo.endGroup";
    public const string FnUndo = "ak.wwise.core.undo.undo";
    public const string FnGetSelected = "ak.wwise.ui.getSelectedObjects";

    public static readonly string[] Required =
    {
        FnObjectGet, FnObjectCreate, FnGetAssignments, FnAddAssignment, FnUndoBegin, FnUndoEnd, FnUndo,
    };

    public WwiseInfo? Info { get; private set; }

    // ------------------------------------------------------------------ 版本 / 能力探测

    public async Task<WwiseInfo> DetectAsync(CancellationToken ct = default)
    {
        var info = await waapi.CallAsync(FnGetInfo, ct: ct);
        var v = info["version"] as JsonObject;

        var fns = new HashSet<string>();
        try
        {
            var r = await waapi.CallAsync(FnGetFunctions, ct: ct);
            foreach (var f in r["functions"] as JsonArray ?? new JsonArray())
                if (f?.GetValue<string>() is { } s) fns.Add(s);
        }
        catch (WaapiException) { /* 拿不到就算了，Has() 会乐观处理 */ }

        Info = new WwiseInfo(
            Year: Int(v?["year"]), Major: Int(v?["major"]), Minor: Int(v?["minor"]), Build: Int(v?["build"]),
            DisplayName: info["displayName"]?.GetValue<string>() ?? "Wwise",
            Functions: fns);

        var missing = Required.Where(f => !Info.Has(f)).ToList();
        if (missing.Count > 0)
            throw new WaapiException(FnGetFunctions, $"{Info} 缺少本工具依赖的函数：{string.Join(", ", missing)}");

        return Info;
    }

    // ------------------------------------------------------------------ 读取

    public async Task<IReadOnlyList<string>> GetSelectedIdsAsync(CancellationToken ct = default)
    {
        var r = await waapi.CallAsync(FnGetSelected, null, new { @return = new[] { "id" } }, ct);
        return (r["objects"] as JsonArray ?? new JsonArray())
            .Select(o => o?["id"]?.GetValue<string>())
            .OfType<string>()
            .ToList();
    }

    /// <summary>按 GUID 取单个对象；不存在返回 null。</summary>
    public async Task<WObj?> GetObjectAsync(string idOrPath, CancellationToken ct = default)
    {
        try
        {
            var list = await QueryAsync($"$ \"{idOrPath}\"", ct);
            return list.FirstOrDefault();
        }
        catch (WaapiException e) when (e.IsObjectNotFound)
        {
            // 实测 2024.1：对象不存在时 WAQL 不是返回空数组，而是报 invalid_query 错误
            return null;
        }
    }

    /// <summary>读一个 Switch Container 的完整快照。不是 Switch Container 时返回 null。</summary>
    public async Task<Snapshot?> ReadSnapshotAsync(string containerId, string? groupOverride, CancellationToken ct = default)
    {
        var r = await waapi.CallAsync(FnObjectGet,
            new { waql = $"$ \"{containerId}\"" },
            new { @return = new[] { "id", "name", "type", "@SwitchGroupOrStateGroup", "@DefaultSwitchOrState" } }, ct);

        var obj = (r["return"] as JsonArray)?.FirstOrDefault() as JsonObject;
        if (obj is null) return null;

        var container = ToWObj(obj);
        // 只支持普通 Switch Container；Music Switch Container 的分配机制不同（music switch path）
        if (container.Type != "SwitchContainer") return null;

        WObj? group = RefToWObj(obj["@SwitchGroupOrStateGroup"]);
        // 引用属性只带 id/name，不一定带 type；再查一次拿到 SwitchGroup / StateGroup
        if (group is not null) group = await GetObjectAsync(group.Id, ct) ?? group;
        WObj? defaultSwitch = RefToWObj(obj["@DefaultSwitchOrState"]);
        WObj? overrideGroup = groupOverride is null ? null : await GetObjectAsync(groupOverride, ct);
        if (groupOverride is not null && overrideGroup is null)
            throw new WaapiException(FnObjectGet, $"--group 指定的对象不存在：{groupOverride}");

        var effectiveGroup = group ?? overrideGroup;

        var children = await QueryAsync($"$ \"{containerId}\" select children", ct);
        var switches = effectiveGroup is null
            ? new List<WObj>()
            : (await QueryAsync($"$ \"{effectiveGroup.Id}\" select children", ct))
                .Where(o => o.Type is "Switch" or "State").ToList();

        // 共用这个 Group 的其他 Switch Container
        // TODO(验证)：referencesTo 访问器在 2024/2025 上的行为；不可用时可退化为
        //             "$ from type SwitchContainer" 全量查询再按 @SwitchGroupOrStateGroup 过滤。
        var others = effectiveGroup is null
            ? new List<WObj>()
            : (await QueryAsync($"$ \"{effectiveGroup.Id}\" select referencesTo where type = \"SwitchContainer\"", ct))
                .Where(o => o.Id != containerId).ToList();

        var assignments = await GetAssignmentsAsync(containerId, ct);

        return new Snapshot
        {
            Container = container,
            Group = group,
            GroupOverride = overrideGroup,
            Children = children,
            Switches = switches,
            Assignments = assignments,
            OtherGroupUsers = others,
            DefaultSwitch = defaultSwitch,
        };
    }

    public async Task<HashSet<(string, string)>> GetAssignmentsAsync(string containerId, CancellationToken ct = default)
    {
        // TODO(验证)：返回格式预期为 {"return":[{"child":"{guid}","stateOrSwitch":"{guid}"}, ...]}，两个版本都要确认
        var r = await waapi.CallAsync(FnGetAssignments, new { id = containerId }, null, ct);
        var set = new HashSet<(string, string)>();
        foreach (var a in r["return"] as JsonArray ?? new JsonArray())
        {
            var child = a?["child"]?.GetValue<string>();
            var sw = a?["stateOrSwitch"]?.GetValue<string>();
            if (child is not null && sw is not null) set.Add((child, sw));
        }
        return set;
    }

    // ------------------------------------------------------------------ 写入

    /// <summary>
    /// 执行一批 Plan。整个过程包在一个 undo group 里：在 Wwise 里按一次 Ctrl+Z 即可全部撤销。
    /// 中途失败时自动回滚：结束 undo group 后立即执行一次 undo，让工程回到执行前的状态（全有或全无）。
    /// 返回实际执行的动作日志。
    /// </summary>
    /// <param name="debugFailAfter">仅测试用：成功写入 N 次后模拟一次失败，用来验证回滚。</param>
    public async Task<List<string>> ApplyAsync(IReadOnlyList<Plan> plans, int? debugFailAfter = null, CancellationToken ct = default)
    {
        var log = new List<string>();
        var todo = plans.Where(p => p.HasChanges && p.Group is not null).ToList();
        // 没有任何改动时不开 undo group，避免在 Wwise 撤销栈里留下一个空条目
        if (todo.Count == 0) return log;

        var writer = new WriteCounter(debugFailAfter);
        // 本次运行中已新建的 Switch：(GroupId, 归一化名字) → GUID。
        // 多选的容器共用同一个 Group 时，两份计划可能都要新建同名 Switch，第二次直接复用，避免重名失败导致整体回滚。
        var createdInRun = new Dictionary<(string GroupId, string Key), string>();
        await waapi.CallAsync(FnUndoBegin, ct: ct);
        try
        {
            foreach (var plan in todo)
                await ApplyOneAsync(plan, log, writer, createdInRun, ct);
        }
        catch (Exception e) when (e is WaapiException or KeyNotFoundException)
        {
            await waapi.CallAsync(FnUndoEnd, new { displayName = UndoName }, null, ct);
            bool rolledBack = false;
            if (writer.Count > 0)
            {
                // 只有真的写入过才 undo；否则这次 undo 会撤销掉用户在 Wwise 里之前的操作
                // TODO(验证)：用 --debug-fail-after 在 2024/2025 上确认 undo 撤销的正好是本次 undo group
                await waapi.CallAsync(FnUndo, ct: ct);
                rolledBack = true;
            }
            throw new ApplyFailedException(e, log, writer.Count, rolledBack);
        }
        await waapi.CallAsync(FnUndoEnd, new { displayName = UndoName }, null, ct);
        return log;
    }

    public const string UndoName = "Auto-assign Switch Container children";

    /// <summary>统计成功的写操作次数；测试时在第 N 次之后抛出模拟失败。</summary>
    private sealed class WriteCounter(int? failAfter)
    {
        public int Count { get; private set; }
        public void BeforeWrite()
        {
            if (failAfter is int n && Count >= n)
                throw new WaapiException("debug", $"--debug-fail-after {n}：模拟第 {n + 1} 次写入失败");
        }
        public void AfterWrite() => Count++;
    }

    private async Task ApplyOneAsync(Plan plan, List<string> log, WriteCounter writer,
        Dictionary<(string GroupId, string Key), string> createdInRun, CancellationToken ct)
    {
        var c = plan.Container;
        var group = plan.Group!;
        var createdIds = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var sg in plan.ActionsOf<SetGroup>())
        {
            writer.BeforeWrite();
            await waapi.CallAsync(FnSetReference,
                new { @object = c.Id, reference = "SwitchGroupOrStateGroup", value = sg.Group.Id }, null, ct);
            writer.AfterWrite();
            log.Add($"[{c.Name}] 绑定 Group → {sg.Group.Name}");
        }

        foreach (var cs in plan.ActionsOf<CreateSwitch>())
        {
            // Group 是 SwitchGroup 就建 Switch，是 StateGroup 就建 State
            var type = group.Type == "StateGroup" ? "State" : "Switch";
            var key = (group.Id, Planner.Normalize(cs.Name));
            if (createdInRun.TryGetValue(key, out var existingId))
            {
                createdIds[cs.Name] = existingId;
                log.Add($"[{c.Name}] 复用本次运行中已新建的 {type} \"{cs.Name}\"");
                continue;
            }
            writer.BeforeWrite();
            var r = await waapi.CallAsync(FnObjectCreate,
                new { parent = group.Id, type, name = cs.Name, onNameConflict = "fail" }, null, ct);
            writer.AfterWrite();   // 对象已经建出来了，先计数，保证后面任何失败都会触发回滚
            var id = r["id"]?.GetValue<string>() ?? throw new WaapiException(FnObjectCreate, $"创建 {cs.Name} 没有返回 id");
            createdIds[cs.Name] = id;
            createdInRun[key] = id;
            log.Add($"[{c.Name}] 新建 {type} \"{cs.Name}\" 于 {group.Name}");
        }

        foreach (var a in plan.ActionsOf<Assign>())
        {
            var swId = a.SwitchId ?? createdIds[a.SwitchName];
            writer.BeforeWrite();
            await waapi.CallAsync(FnAddAssignment, new { child = a.Child.Id, stateOrSwitch = swId }, null, ct);
            writer.AfterWrite();
            log.Add($"[{c.Name}] 分配 \"{a.Child.Name}\" → {a.SwitchName}");
        }

        foreach (var u in plan.ActionsOf<Unassign>())
        {
            writer.BeforeWrite();
            await waapi.CallAsync(FnRemoveAssignment, new { child = u.Child.Id, stateOrSwitch = u.Switch.Id }, null, ct);
            writer.AfterWrite();
            log.Add($"[{c.Name}] 移除 \"{u.Child.Name}\" ✕ {u.Switch.Name}");
        }
    }

    // ------------------------------------------------------------------ helpers

    private async Task<List<WObj>> QueryAsync(string waql, CancellationToken ct)
    {
        var r = await waapi.CallAsync(FnObjectGet, new { waql }, new { @return = new[] { "id", "name", "type" } }, ct);
        return (r["return"] as JsonArray ?? new JsonArray())
            .OfType<JsonObject>()
            .Select(ToWObj)
            .ToList();
    }

    private static WObj ToWObj(JsonObject o) => new(
        o["id"]?.GetValue<string>() ?? "",
        o["name"]?.GetValue<string>() ?? "",
        o["type"]?.GetValue<string>() ?? "");

    /// <summary>引用属性返回 {"id","name"}；未设置时可能是 null 或全零 GUID。</summary>
    private static WObj? RefToWObj(JsonNode? n)
    {
        if (n is not JsonObject o) return null;
        var id = o["id"]?.GetValue<string>();
        if (string.IsNullOrEmpty(id) || id == "{00000000-0000-0000-0000-000000000000}") return null;
        return new WObj(id, o["name"]?.GetValue<string>() ?? "", o["type"]?.GetValue<string>() ?? "");
    }

    private static int Int(JsonNode? n) => n is null ? 0 : n.GetValue<int>();
}

/// <summary>执行中途失败。Log 是失败前已经完成的动作；RolledBack 表示是否已自动撤销。</summary>
public sealed class ApplyFailedException(Exception inner, IReadOnlyList<string> log, int writes, bool rolledBack)
    : Exception(inner.Message, inner)
{
    public IReadOnlyList<string> Log { get; } = log;
    public int Writes { get; } = writes;
    public bool RolledBack { get; } = rolledBack;
}
