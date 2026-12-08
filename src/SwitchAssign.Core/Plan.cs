namespace SwitchAssign.Core;

public enum Severity { Info, Warning, Error }

public enum IssueKind
{
    /// <summary>容器没有绑定 Switch Group，也没传 --group。</summary>
    NoGroup,
    /// <summary>容器已绑定 Group，但 --group 指定了另一个。为安全起见不覆盖。</summary>
    GroupMismatch,
    /// <summary>多个子对象（归一化后）同名，无法决定分给谁。</summary>
    DuplicateChildName,
    /// <summary>子对象名不能作为 Switch 名（空、含非法字符等）。</summary>
    InvalidName,
    /// <summary>只有忽略大小写/空格才对得上。</summary>
    LooseMatch,
    /// <summary>Group 里的 Switch 没有任何同名子对象 → 该 Switch 下为空分配，游戏里会静音。</summary>
    EmptyAssignment,
    /// <summary>子对象还被分配到其他不同名的 Switch。</summary>
    ExtraAssignment,
    /// <summary>新建的 Switch 会让共用这个 Group 的其他容器出现空分配。</summary>
    SharedGroupImpact,
    /// <summary>容器没有设置 Default Switch。</summary>
    NoDefaultSwitch,
    /// <summary>选中的对象不是 Switch Container。</summary>
    NotASwitchContainer,
}

public sealed record Issue(IssueKind Kind, Severity Severity, string Message, IReadOnlyList<string> ObjectNames);

/// <summary>计划中的写操作。按顺序执行：SetGroup → CreateSwitch → Assign → Unassign。</summary>
public abstract record PlanAction;

/// <summary>把 --group 指定的 Group 设到容器上（仅当容器原本没有 Group）。</summary>
public sealed record SetGroup(WObj Group) : PlanAction;

/// <summary>在 Group 下新建 Switch。</summary>
public sealed record CreateSwitch(string Name) : PlanAction;

/// <summary>
/// 把子对象分配给 Switch。SwitchId 为 null 表示这个 Switch 是本次新建的，
/// 执行时按名字解析到 CreateSwitch 返回的 GUID。
/// </summary>
public sealed record Assign(WObj Child, string SwitchName, string? SwitchId) : PlanAction;

/// <summary>移除一个已有分配（仅 Exclusive 模式）。</summary>
public sealed record Unassign(WObj Child, WObj Switch) : PlanAction;

public sealed class Plan
{
    public required WObj Container { get; init; }
    public WObj? Group { get; set; }
    public List<PlanAction> Actions { get; } = new();
    public List<Issue> Issues { get; } = new();

    /// <summary>已经正确分配、无需改动的 (child, switch) 对，用于报告里的“跳过”。</summary>
    public List<(WObj Child, WObj Switch)> AlreadyOk { get; } = new();

    public bool HasChanges => Actions.Count > 0;
    public bool HasErrors => Issues.Any(i => i.Severity == Severity.Error);

    public IEnumerable<T> ActionsOf<T>() where T : PlanAction => Actions.OfType<T>();
}
