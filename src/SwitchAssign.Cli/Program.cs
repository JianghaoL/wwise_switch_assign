using System.Text;
using System.Text.RegularExpressions;
using SwitchAssign.Core;
using SwitchAssign.Core.Report;
using SwitchAssign.Core.Waapi;

// 用法：
//   SwitchAssign [GUID ...] [--apply] [--group <GUID|路径>] [--strip-prefix FS_] [--strict-case] [--exclusive]
//                [--port 8090] [--report-dir <目录>]
// 不传 GUID 时使用 Wwise 当前选中的对象。默认 dry-run，只有 --apply 才会写工程。
// 退出码：0 成功；1 有错误级别的问题；2 连接/调用失败；3 参数错误。

Console.OutputEncoding = Encoding.UTF8;

CliOptions opt;
try { opt = CliOptions.Parse(args); }
catch (ArgumentException e)
{
    Console.Error.WriteLine(e.Message);
    Console.Error.WriteLine(CliOptions.Usage);
    return 3;
}
if (opt.ShowHelp) { Console.WriteLine(CliOptions.Usage); return 0; }

try
{
    using var http = new WaapiHttpClient(opt.Port);
    var wwise = new WwiseAdapter(http);
    var info = await wwise.DetectAsync();
    Console.WriteLine($"已连接：{info}");

    var ids = opt.Ids.Count > 0 ? opt.Ids : await wwise.GetSelectedIdsAsync();
    if (ids.Count == 0)
    {
        Console.Error.WriteLine("没有选中任何对象。请在 Wwise 里选中 Switch Container，或在命令行传入 GUID。");
        return 3;
    }

    var plans = new List<Plan>();
    foreach (var id in ids)
    {
        var snap = await wwise.ReadSnapshotAsync(id, opt.Group);
        if (snap is null)
        {
            var obj = await wwise.GetObjectAsync(id);
            var p = new Plan { Container = obj ?? new WObj(id, id) };
            p.Issues.Add(new Issue(IssueKind.NotASwitchContainer, Severity.Error,
                $"\"{obj?.Name ?? id}\" 的类型是 {obj?.Type ?? "未知"}，不是 Switch Container，跳过（Music Switch Container 不在本工具范围内）",
                new[] { obj?.Name ?? id }));
            plans.Add(p);
            continue;
        }
        plans.Add(Planner.Build(snap, opt.Planner));
    }

    List<string>? log = null;
    if (opt.Apply)
    {
        try
        {
            log = await wwise.ApplyAsync(plans, opt.DebugFailAfter);
        }
        catch (ApplyFailedException e)
        {
            Console.Error.WriteLine($"执行失败：{e.Message}");
            foreach (var l in e.Log) Console.Error.WriteLine($"  已完成（失败前）：{l}");
            Console.Error.WriteLine(e.RolledBack
                ? $"已自动回滚 {e.Writes} 次写入（执行了一次 undo），工程应与执行前一致，请在 Wwise 里确认。"
                : "失败发生在第一次写入之前，工程没有被修改。");
            return 2;
        }
    }

    var md = ReportWriter.ToMarkdown(plans, info.ToString(), opt.Apply, log);
    Console.WriteLine(md);

    Directory.CreateDirectory(opt.ReportDir);
    var path = Path.Combine(opt.ReportDir,
        $"switch_assign_{DateTime.Now:yyyyMMdd_HHmmss_fff}_{(opt.Apply ? "apply" : "dryrun")}.md");
    await File.WriteAllTextAsync(path, md, Encoding.UTF8);
    Console.WriteLine($"报告已写入：{Path.GetFullPath(path)}");

    return plans.Any(p => p.HasErrors) ? 1 : 0;
}
catch (WaapiException e)
{
    Console.Error.WriteLine($"WAAPI 调用失败：{e.Message}");
    return 2;
}

sealed class CliOptions
{
    public List<string> Ids { get; } = new();
    public bool Apply { get; private set; }
    public bool ShowHelp { get; private set; }
    public string? Group { get; private set; }
    public int Port { get; private set; } = 8090;
    public int? DebugFailAfter { get; private set; }
    public string ReportDir { get; private set; } = "reports";
    public PlannerOptions Planner { get; private set; } = new();

    public const string Usage =
        "用法：SwitchAssign [GUID ...] [--apply] [--group <GUID|路径>] [--strip-prefix <前缀>] [--strict-case] [--exclusive] [--port 8090] [--report-dir <目录>]";

    private static readonly Regex Guid = new(@"^\{?[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}?$");

    public static CliOptions Parse(string[] args)
    {
        var o = new CliOptions();
        string prefix = "";
        bool strictCase = false, exclusive = false;

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{a} 需要一个参数");

            switch (a)
            {
                case "--apply": o.Apply = true; break;
                case "--dry-run": o.Apply = false; break;
                case "--group": o.Group = Next(); break;
                case "--strip-prefix": prefix = Next(); break;
                case "--strict-case": strictCase = true; break;
                case "--exclusive": exclusive = true; break;
                case "--port": o.Port = int.Parse(Next()); break;
                case "--report-dir": o.ReportDir = Next(); break;
                case "--debug-fail-after": o.DebugFailAfter = int.Parse(Next()); break;   // 仅测试回滚用
                case "-h" or "--help": o.ShowHelp = true; break;
                default:
                    // Command Add-on 多选时会把多个 ${id} 用空格拼在一起，这里统一按 GUID 收集
                    foreach (var part in a.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (!Guid.IsMatch(part)) throw new ArgumentException($"无法识别的参数：{part}");
                        o.Ids.Add(part.StartsWith('{') ? part : "{" + part + "}");
                    }
                    break;
            }
        }
        o.Planner = new PlannerOptions { StripPrefix = prefix, AllowLooseMatch = !strictCase, Exclusive = exclusive };
        return o;
    }
}
