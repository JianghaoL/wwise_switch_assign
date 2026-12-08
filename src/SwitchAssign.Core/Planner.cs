using System.Text.RegularExpressions;

namespace SwitchAssign.Core;

/// <summary>
/// 纯函数：Snapshot + Options → Plan。不做任何 I/O。
/// 所有“该不该改、为什么不改”的决定都在这里，方便单元测试和在 README 里解释。
/// </summary>
public static class Planner
{
    // Switch 名会出现在生成的头文件/代码里，只接受字母、数字、下划线（假设，写进 README）。
    private static readonly Regex ValidSwitchName = new("^[A-Za-z0-9_]+$", RegexOptions.Compiled);

    /// <summary>匹配用的归一化：去首尾空格 + 忽略大小写。</summary>
    public static string Normalize(string s) => s.Trim().ToUpperInvariant();

    public static Plan Build(Snapshot snap, PlannerOptions? options = null)
    {
        var opt = options ?? new PlannerOptions();
        var plan = new Plan { Container = snap.Container };

        // ---------- 1. 决定用哪个 Group ----------
        if (!ResolveGroup(snap, plan)) return plan;

        // ---------- 2. 建索引 ----------
        var switchesByExact = snap.Switches.ToDictionary(s => s.Name, StringComparer.Ordinal);
        var switchesByNorm = snap.Switches
            .GroupBy(s => Normalize(s.Name))
            .ToDictionary(g => g.Key, g => g.First());
        var switchById = snap.Switches.ToDictionary(s => s.Id);
        var removed = new HashSet<(string, string)>();

        // 每个子对象 → 它想要的 Switch 名（去前缀后）
        var wanted = snap.Children
            .Select(c => (Child: c, Target: StripPrefix(c.Name, opt.StripPrefix)))
            .ToList();

        // ---------- 3. 重名检测（按归一化后的名字分组） ----------
        var groups = wanted.GroupBy(w => Normalize(w.Target)).ToList();
        var matchedSwitchIds = new HashSet<string>();

        foreach (var g in groups)
        {
            var items = g.ToList();
            if (items.Count > 1)
            {
                plan.Issues.Add(new Issue(IssueKind.DuplicateChildName, Severity.Error,
                    $"有 {items.Count} 个子对象对应同一个 Switch 名 \"{items[0].Target.Trim()}\"，全部跳过",
                    items.Select(i => i.Child.Name).ToList()));
                // 即使跳过，也算这个 Switch “有人认领”，避免再报一条 EmptyAssignment 造成噪音
                if (switchesByNorm.TryGetValue(g.Key, out var dupSw)) matchedSwitchIds.Add(dupSw.Id);
                continue;
            }

            var (child, target) = items[0];

            // ---------- 4. 找 Switch（先精确，再宽松） ----------
            WObj? sw;
            if (switchesByExact.TryGetValue(target, out sw))
            {
                // 精确匹配
            }
            else if (switchesByNorm.TryGetValue(Normalize(target), out sw))
            {
                plan.Issues.Add(new Issue(IssueKind.LooseMatch, Severity.Warning,
                    opt.AllowLooseMatch
                        ? $"\"{child.Name}\" 与 Switch \"{sw.Name}\" 仅大小写/空格不同（Wwise 视为同名），已分配，建议统一命名"
                        : $"\"{child.Name}\" 与 Switch \"{sw.Name}\" 仅大小写/空格不同，--strict-case 模式下未分配",
                    new[] { child.Name, sw.Name }));
                matchedSwitchIds.Add(sw.Id);
                if (!opt.AllowLooseMatch) continue;
            }
            else
            {
                sw = null;
            }

            // ---------- 5. 生成动作 ----------
            if (sw is null)
            {
                // 只有需要新建时才检查名字合法性
                if (!ValidSwitchName.IsMatch(target))
                {
                    plan.Issues.Add(new Issue(IssueKind.InvalidName, Severity.Error,
                        $"子对象名 \"{child.Name}\" 去前缀后为 \"{target}\"，不是合法的 Switch 名（仅允许字母/数字/下划线），未新建也未分配",
                        new[] { child.Name }));
                    continue;
                }
                CheckExtraAssignments(snap, opt, plan, child, null, switchById, removed);
                plan.Actions.Add(new CreateSwitch(target));
                plan.Actions.Add(new Assign(child, target, null));
                continue;
            }

            matchedSwitchIds.Add(sw.Id);
            if (snap.Assignments.Contains((child.Id, sw.Id)))
                plan.AlreadyOk.Add((child, sw));
            else
                plan.Actions.Add(new Assign(child, sw.Name, sw.Id));
            CheckExtraAssignments(snap, opt, plan, child, sw.Id, switchById, removed);
        }

        // ---------- 7. 空分配（游戏里会静音） ----------
        foreach (var s in snap.Switches.Where(s => !matchedSwitchIds.Contains(s.Id)))
        {
            if (snap.Assignments.Any(a => a.SwitchId == s.Id && !removed.Contains(a))) continue;

            if (IsBuiltInNoneState(s))
            {
                // State Group 永远自带 "None"（实测：还会被自动设为 Default）。它留空通常是有意的（表示静音），
                // 所以只报“信息”。但不完全隐藏：实测 2025 的 WAQL hasEmptySwitchStateAssignment 也把它算作空分配，
                // 报出来能和 Wwise 自己的检查保持一致。
                plan.Issues.Add(new Issue(IssueKind.EmptyAssignment, Severity.Info,
                    "State \"None\" 没有分配对象（通常是有意留空，表示静音；Wwise 的空分配检查也会把它算进去）",
                    new[] { s.Name }));
                continue;
            }

            plan.Issues.Add(new Issue(IssueKind.EmptyAssignment, Severity.Warning,
                $"Switch \"{s.Name}\" 没有同名子对象，也没有任何分配 → 运行时切到它会没声音",
                new[] { s.Name }));
        }

        // ---------- 8. 新建 Switch 对共用 Group 的其他容器的影响 ----------
        var created = plan.ActionsOf<CreateSwitch>().Select(c => c.Name).ToList();
        if (created.Count > 0 && snap.OtherGroupUsers.Count > 0)
        {
            plan.Issues.Add(new Issue(IssueKind.SharedGroupImpact, Severity.Warning,
                $"新建的 Switch [{string.Join(", ", created)}] 在其他 {snap.OtherGroupUsers.Count} 个使用同一 Group 的容器里会是空分配",
                snap.OtherGroupUsers.Select(o => o.Name).ToList()));
        }

        // ---------- 9. Default Switch ----------
        if (snap.DefaultSwitch is null)
            plan.Issues.Add(new Issue(IssueKind.NoDefaultSwitch, Severity.Info,
                "容器没有设置 Default Switch，游戏没有设过 Switch 时会使用默认值，建议检查",
                new[] { snap.Container.Name }));

        return plan;
    }

    private static bool ResolveGroup(Snapshot snap, Plan plan)
    {
        if (snap.Group is not null)
        {
            if (snap.GroupOverride is not null && snap.GroupOverride.Id != snap.Group.Id)
            {
                plan.Issues.Add(new Issue(IssueKind.GroupMismatch, Severity.Error,
                    $"容器已绑定 \"{snap.Group.Name}\"，与 --group \"{snap.GroupOverride.Name}\" 不一致，为安全起见跳过",
                    new[] { snap.Container.Name }));
                return false;
            }
            plan.Group = snap.Group;
            return true;
        }

        if (snap.GroupOverride is not null)
        {
            plan.Group = snap.GroupOverride;
            plan.Actions.Add(new SetGroup(snap.GroupOverride));
            return true;
        }

        plan.Issues.Add(new Issue(IssueKind.NoGroup, Severity.Error,
            "容器没有绑定 Switch Group，且未指定 --group，跳过",
            new[] { snap.Container.Name }));
        return false;
    }
    
    private static void CheckExtraAssignments(
        Snapshot snap, PlannerOptions opt, Plan plan,
        WObj child, string? targetSwitchId,          // 新建的 Switch 传 null
        Dictionary<string, WObj> switchById, HashSet<(string, string)> removed)
    {
        foreach (var assignment in snap.Assignments)
        {
            if (!assignment.ChildId.Equals(child.Id)) continue;
            if (assignment.SwitchId.Equals(targetSwitchId)) continue;

            if (!switchById.TryGetValue(assignment.SwitchId, out var o)) continue;

            if (opt.Exclusive)
            {
                plan.Actions.Add(new Unassign(child, o));
                plan.Issues.Add(new Issue(IssueKind.ExtraAssignment, Severity.Info, $"--exclusive：移除 \"{child.Name}\" 在 \"{o.Name}\" 上的分配", [child.Name, o.Name]));
                removed.Add(assignment);
            }
            else
            {
                plan.Issues.Add(new Issue(IssueKind.ExtraAssignment, Severity.Warning, $"\"{child.Name}\" 还被分配到 Switch \"{o.Name}\"，可能是复用也可能是遗留，请确认（加 --exclusive 可移除）", [child.Name, o.Name]));
            }
        }
    }

    public static bool IsBuiltInNoneState(WObj s) => s.Type == "State" && s.Name == "None";

    public static string StripPrefix(string name, string prefix) =>
        !string.IsNullOrEmpty(prefix) && name.StartsWith(prefix, StringComparison.Ordinal)
            ? name[prefix.Length..]
            : name;
    
}
