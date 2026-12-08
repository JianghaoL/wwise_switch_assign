using System.Text;

namespace SwitchAssign.Core.Report;

public static class ReportWriter
{
    /// <summary>生成 Markdown 报告（同时适合打印到控制台 / Wwise Logs）。</summary>
    public static string ToMarkdown(IReadOnlyList<Plan> plans, string wwiseInfo, bool applied, IReadOnlyList<string>? applyLog = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Switch Container 自动分配报告");
        sb.AppendLine();
        sb.AppendLine($"- 时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"- Wwise：{wwiseInfo}");
        sb.AppendLine($"- 模式：{(applied ? "**已执行（可在 Wwise 中 Ctrl+Z 一次撤销）**" : "预览（dry-run，未修改工程）")}");
        sb.AppendLine();

        int create = plans.Sum(p => p.ActionsOf<CreateSwitch>().Count());
        int assign = plans.Sum(p => p.ActionsOf<Assign>().Count());
        int unassign = plans.Sum(p => p.ActionsOf<Unassign>().Count());
        int ok = plans.Sum(p => p.AlreadyOk.Count);
        int err = plans.Sum(p => p.Issues.Count(i => i.Severity == Severity.Error));
        int warn = plans.Sum(p => p.Issues.Count(i => i.Severity == Severity.Warning));
        sb.AppendLine($"**汇总**：{plans.Count} 个容器｜新建 Switch {create}｜新分配 {assign}｜移除分配 {unassign}｜已正确 {ok}｜错误 {err}｜警告 {warn}");
        sb.AppendLine();

        foreach (var p in plans)
        {
            sb.AppendLine($"## {p.Container.Name}");
            sb.AppendLine($"Group：{p.Group?.Name ?? "（无）"}");
            sb.AppendLine();

            if (p.Actions.Count > 0)
            {
                sb.AppendLine("| 动作 | 子对象 | Switch |");
                sb.AppendLine("|---|---|---|");
                // 按执行器的实际顺序显示（绑定 Group → 新建 → 分配 → 移除），和执行日志保持一致
                foreach (var a in p.Actions.OrderBy(ExecutionOrder))
                {
                    sb.AppendLine(a switch
                    {
                        SetGroup g => $"| 绑定 Group | | {g.Group.Name} |",
                        CreateSwitch c => $"| 新建 Switch | | {c.Name} |",
                        Assign x => $"| 分配 | {x.Child.Name} | {x.SwitchName}{(x.SwitchId is null ? "（新）" : "")} |",
                        Unassign u => $"| 移除分配 | {u.Child.Name} | {u.Switch.Name} |",
                        _ => $"| {a.GetType().Name} | | |",
                    });
                }
                sb.AppendLine();
            }
            else
            {
                sb.AppendLine("无需改动。");
                sb.AppendLine();
            }

            if (p.AlreadyOk.Count > 0)
                sb.AppendLine($"已正确分配（跳过）：{string.Join("、", p.AlreadyOk.Select(x => $"{x.Child.Name}→{x.Switch.Name}"))}\n");

            if (p.Issues.Count > 0)
            {
                sb.AppendLine("| 级别 | 类型 | 说明 | 相关对象 |");
                sb.AppendLine("|---|---|---|---|");
                foreach (var i in p.Issues.OrderByDescending(i => i.Severity))
                    sb.AppendLine($"| {Icon(i.Severity)} | {i.Kind} | {i.Message} | {string.Join(", ", i.ObjectNames)} |");
                sb.AppendLine();
            }
        }

        if (applyLog is { Count: > 0 })
        {
            sb.AppendLine("## 执行日志");
            foreach (var l in applyLog) sb.AppendLine($"- {l}");
        }
        return sb.ToString();
    }

    private static int ExecutionOrder(PlanAction a) => a switch
    {
        SetGroup => 0,
        CreateSwitch => 1,
        Assign => 2,
        Unassign => 3,
        _ => 4,
    };

    private static string Icon(Severity s) => s switch
    {
        Severity.Error => "❌ 错误",
        Severity.Warning => "⚠️ 警告",
        _ => "ℹ️ 信息",
    };
}
