namespace SwitchAssign.Core;

/// <summary>Wwise 对象的最小表示：GUID + 名字 (+ 类型)。</summary>
public sealed record WObj(string Id, string Name, string Type = "");

/// <summary>
/// 一个 Switch Container 在某一时刻的只读快照。
/// Planner 只看这个数据结构，不连接 Wwise，所以可以离线单元测试。
/// </summary>
public sealed class Snapshot
{
    public required WObj Container { get; init; }

    /// <summary>容器当前绑定的 Switch/State Group；没有绑定时为 null。</summary>
    public WObj? Group { get; init; }

    /// <summary>命令行 --group 指定的 Group（可选）。</summary>
    public WObj? GroupOverride { get; init; }

    public required IReadOnlyList<WObj> Children { get; init; }

    /// <summary>Group 下现有的 Switch（或 State）。</summary>
    public required IReadOnlyList<WObj> Switches { get; init; }

    /// <summary>现有分配：(childId, switchId)。</summary>
    public required IReadOnlySet<(string ChildId, string SwitchId)> Assignments { get; init; }

    /// <summary>除本容器以外，同样使用这个 Group 的其他容器（新建 Switch 会影响它们）。</summary>
    public IReadOnlyList<WObj> OtherGroupUsers { get; init; } = Array.Empty<WObj>();

    /// <summary>容器的 Default Switch/State；未设置为 null。</summary>
    public WObj? DefaultSwitch { get; init; }
}

public sealed class PlannerOptions
{
    /// <summary>匹配前从子对象名去掉的前缀，例如 "FS_"。空字符串表示不去前缀。</summary>
    public string StripPrefix { get; init; } = "";

    /// <summary>
    /// true（默认）：只靠忽略大小写/首尾空格才能对上的，也执行分配，但记一条警告。
    ///   理由：实测 Wwise 2024.1 的对象名不区分大小写（mud 存在时不能再建 MUD），
    ///   所以 Switch "Stone" 和子对象 "stone" 在 Wwise 看来就是同一个名字，也不可能再建出 "stone"。
    /// false（--strict-case）：这类情况只报告、不分配。
    /// </summary>
    public bool AllowLooseMatch { get; init; } = true;

    /// <summary>
    /// true：如果子对象还被分配到别的（不同名的）Switch 上，移除那些分配。
    /// false（默认）：保留，只报告。
    /// </summary>
    public bool Exclusive { get; init; } = false;
}
