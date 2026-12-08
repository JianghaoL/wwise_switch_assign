using SwitchAssign.Core;
using Xunit;

namespace SwitchAssign.Tests;

/// <summary>
/// Planner 的离线测试：不需要打开 Wwise。
/// 每个测试对应 README “验证”一节里的一个边界情况。
/// </summary>
public class PlannerTests
{
    // ------------------------------------------------------------------ 测试数据构造

    private static int _n;
    private static WObj O(string name, string type = "Sound") => new($"{{{type}-{name}-{++_n}}}", name, type);

    private static readonly WObj Container = new("{C}", "Footsteps_Switch", "SwitchContainer");
    private static readonly WObj Group = new("{G}", "Surface", "SwitchGroup");

    private static Snapshot Snap(
        IEnumerable<WObj> children,
        IEnumerable<WObj> switches,
        IEnumerable<(WObj c, WObj s)>? assigned = null,
        WObj? group = null,
        bool noGroup = false,
        WObj? groupOverride = null,
        IEnumerable<WObj>? others = null,
        bool withDefault = true)
    {
        var sw = switches.ToList();
        return new Snapshot
        {
            Container = Container,
            Group = noGroup ? null : group ?? Group,
            GroupOverride = groupOverride,
            Children = children.ToList(),
            Switches = sw,
            Assignments = (assigned ?? Array.Empty<(WObj, WObj)>()).Select(a => (a.c.Id, a.s.Id)).ToHashSet(),
            OtherGroupUsers = (others ?? Array.Empty<WObj>()).ToList(),
            DefaultSwitch = withDefault && sw.Count > 0 ? sw[0] : null,
        };
    }

    /// <summary>把 Plan “执行”到快照上，得到执行后的新快照（用来测幂等）。</summary>
    private static Snapshot SimulateApply(Snapshot s, Plan p)
    {
        var switches = s.Switches.ToList();
        var assigns = s.Assignments.ToHashSet();
        foreach (var c in p.ActionsOf<CreateSwitch>()) switches.Add(new WObj($"{{new-{c.Name}}}", c.Name, "Switch"));
        foreach (var a in p.ActionsOf<Assign>())
            assigns.Add((a.Child.Id, a.SwitchId ?? switches.Single(x => x.Name == a.SwitchName).Id));
        foreach (var u in p.ActionsOf<Unassign>()) assigns.Remove((u.Child.Id, u.Switch.Id));
        return new Snapshot
        {
            Container = s.Container, Group = p.Group, Children = s.Children, Switches = switches,
            Assignments = assigns, OtherGroupUsers = s.OtherGroupUsers, DefaultSwitch = s.DefaultSwitch,
        };
    }

    // ------------------------------------------------------------------ 正常路径

    [Fact]
    public void AllSwitchesExist_AssignsEachChildToSameName()
    {
        var grass = O("Grass"); var stone = O("Stone");
        var sGrass = O("Grass", "Switch"); var sStone = O("Stone", "Switch");

        var plan = Planner.Build(Snap(new[] { grass, stone }, new[] { sGrass, sStone }));

        Assert.Empty(plan.ActionsOf<CreateSwitch>());
        var assigns = plan.ActionsOf<Assign>().ToList();
        Assert.Equal(2, assigns.Count);
        Assert.Contains(assigns, a => a.Child == grass && a.SwitchId == sGrass.Id);
        Assert.Contains(assigns, a => a.Child == stone && a.SwitchId == sStone.Id);
        Assert.False(plan.HasErrors);
    }

    [Fact]
    public void MissingSwitch_IsCreatedThenAssigned()
    {
        var grass = O("Grass"); var wood = O("Wood");
        var sGrass = O("Grass", "Switch");

        var plan = Planner.Build(Snap(new[] { grass, wood }, new[] { sGrass }));

        Assert.Equal(new[] { "Wood" }, plan.ActionsOf<CreateSwitch>().Select(c => c.Name));
        var woodAssign = Assert.Single(plan.ActionsOf<Assign>(), a => a.Child == wood);
        Assert.Null(woodAssign.SwitchId);          // 新建的 Switch 执行时再解析 GUID
        Assert.Equal("Wood", woodAssign.SwitchName);
    }

    [Fact]
    public void AlreadyAssigned_ProducesNoActions()
    {
        var grass = O("Grass"); var sGrass = O("Grass", "Switch");
        var plan = Planner.Build(Snap(new[] { grass }, new[] { sGrass }, new[] { (grass, sGrass) }));

        Assert.False(plan.HasChanges);
        Assert.Single(plan.AlreadyOk);
    }

    [Fact]
    public void RunningTwice_SecondRunHasNoChanges()
    {
        var grass = O("Grass"); var wood = O("Wood"); var sGrass = O("Grass", "Switch");
        var snap1 = Snap(new[] { grass, wood }, new[] { sGrass });

        var plan1 = Planner.Build(snap1);
        var snap2 = SimulateApply(snap1, plan1);
        var plan2 = Planner.Build(snap2);

        Assert.True(plan1.HasChanges);
        Assert.False(plan2.HasChanges);
    }

    [Fact]
    public void StripPrefix_CollisionWithUnprefixedSibling_IsDuplicate()
    {
        // Wwise 不允许同名兄弟对象，所以“重名”只会在去前缀后出现：FS_Metal 和 Metal 都变成 Metal
        var fsMetal = O("FS_Metal"); var metal = O("Metal"); var sMetal = O("Metal", "Switch");
        var plan = Planner.Build(Snap(new[] { fsMetal, metal }, new[] { sMetal }), new PlannerOptions { StripPrefix = "FS_" });

        Assert.Empty(plan.ActionsOf<Assign>());
        var issue = Assert.Single(plan.Issues, i => i.Kind == IssueKind.DuplicateChildName);
        Assert.Contains("FS_Metal", issue.ObjectNames);
        Assert.Contains("Metal", issue.ObjectNames);
    }

    [Fact]
    public void StripPrefix_MatchesSwitchWithoutPrefix()
    {
        var fsGrass = O("FS_Grass"); var sGrass = O("Grass", "Switch");
        var plan = Planner.Build(Snap(new[] { fsGrass }, new[] { sGrass }), new PlannerOptions { StripPrefix = "FS_" });

        var a = Assert.Single(plan.ActionsOf<Assign>());
        Assert.Equal(sGrass.Id, a.SwitchId);
        Assert.Empty(plan.ActionsOf<CreateSwitch>());
    }

    // ------------------------------------------------------------------ 重名

    // 注：实测 Wwise 不允许同一父对象下有同名（不区分大小写）的子对象。
    // 下面两个测试仍然保留：Planner 不应依赖 Wwise 的这条约束（例如未来版本、或通过其他途径导入的数据）。
    [Fact]
    public void DuplicateChildNames_AreSkippedAndReported()
    {
        var a = O("Grass"); var b = O("Grass"); var sGrass = O("Grass", "Switch");
        var plan = Planner.Build(Snap(new[] { a, b }, new[] { sGrass }));

        Assert.Empty(plan.ActionsOf<Assign>());
        var issue = Assert.Single(plan.Issues, i => i.Kind == IssueKind.DuplicateChildName);
        Assert.Equal(Severity.Error, issue.Severity);
        Assert.Equal(2, issue.ObjectNames.Count);
        // 被重名“认领”的 Switch 不应再报空分配（避免重复噪音）
        Assert.DoesNotContain(plan.Issues, i => i.Kind == IssueKind.EmptyAssignment);
    }

    [Fact]
    public void NamesThatCollideOnlyAfterNormalization_AreTreatedAsDuplicates()
    {
        var a = O("Grass"); var b = O("grass ");
        var plan = Planner.Build(Snap(new[] { a, b }, Array.Empty<WObj>()));

        Assert.Empty(plan.ActionsOf<CreateSwitch>());   // 不能建出 Grass 和 grass 两个 Switch
        Assert.Contains(plan.Issues, i => i.Kind == IssueKind.DuplicateChildName);
    }

    [Fact]
    public void DuplicateMissingSwitch_IsNotCreatedTwice()
    {
        var a = O("Mud"); var b = O("Mud");
        var plan = Planner.Build(Snap(new[] { a, b }, Array.Empty<WObj>()));
        Assert.Empty(plan.ActionsOf<CreateSwitch>());
    }

    // ------------------------------------------------------------------ 名称对不上

    [Fact]
    public void CaseMismatch_DefaultAssignsToExistingSwitchWithWarning()
    {
        // 实测 Wwise 不区分大小写：stone 和 Stone 是同一个名字，不能再建一个 "stone"
        var child = O("stone"); var sStone = O("Stone", "Switch");
        var plan = Planner.Build(Snap(new[] { child }, new[] { sStone }));

        var a = Assert.Single(plan.ActionsOf<Assign>());
        Assert.Equal(sStone.Id, a.SwitchId);
        Assert.Empty(plan.ActionsOf<CreateSwitch>());
        Assert.Contains(plan.Issues, i => i.Kind == IssueKind.LooseMatch && i.Severity == Severity.Warning);
    }

    [Fact]
    public void CaseMismatch_WithStrictCase_ReportsButDoesNotAssign()
    {
        var child = O("stone"); var sStone = O("Stone", "Switch");
        var plan = Planner.Build(Snap(new[] { child }, new[] { sStone }), new PlannerOptions { AllowLooseMatch = false });

        Assert.Empty(plan.ActionsOf<Assign>());
        Assert.Empty(plan.ActionsOf<CreateSwitch>());   // 也不能新建一个 "stone"
        Assert.Contains(plan.Issues, i => i.Kind == IssueKind.LooseMatch);
    }

    [Fact]
    public void TrailingSpace_IsLooseMatchNotInvalidName()
    {
        var child = O("Grass "); var sGrass = O("Grass", "Switch");
        var plan = Planner.Build(Snap(new[] { child }, new[] { sGrass }));

        Assert.Contains(plan.Issues, i => i.Kind == IssueKind.LooseMatch);
        Assert.DoesNotContain(plan.Issues, i => i.Kind == IssueKind.InvalidName);
    }

    [Fact]
    public void InvalidName_IsNotCreated()
    {
        var child = O("Wet Grass!");
        var plan = Planner.Build(Snap(new[] { child }, Array.Empty<WObj>()));

        Assert.Empty(plan.Actions);
        Assert.Contains(plan.Issues, i => i.Kind == IssueKind.InvalidName && i.Severity == Severity.Error);
    }

    [Fact]
    public void SwitchWithoutChild_IsReportedAsEmptyAssignment()
    {
        var grass = O("Grass");
        var sGrass = O("Grass", "Switch"); var sSnow = O("Snow", "Switch");
        var plan = Planner.Build(Snap(new[] { grass }, new[] { sGrass, sSnow }));

        var issue = Assert.Single(plan.Issues, i => i.Kind == IssueKind.EmptyAssignment);
        Assert.Contains("Snow", issue.ObjectNames);
    }

    [Fact]
    public void SwitchWithoutSameNameChild_ButManuallyAssigned_IsNotEmpty()
    {
        // 设计师手动把 Grass 也分给了 Snow（复用素材），这不是空分配
        var grass = O("Grass");
        var sGrass = O("Grass", "Switch"); var sSnow = O("Snow", "Switch");
        var plan = Planner.Build(Snap(new[] { grass }, new[] { sGrass, sSnow }, new[] { (grass, sSnow) }));

        Assert.DoesNotContain(plan.Issues, i => i.Kind == IssueKind.EmptyAssignment);
    }

    [Fact]
    public void StateGroupBuiltInNone_IsReportedAsInfoNotWarning()
    {
        // 实测：State Group 自带 "None"，并被自动设为 Default。
        // 2025 WAQL hasEmptySwitchStateAssignment 会把空的 None 算作空分配 → 工具也报，但只报 Info。
        var stateGroup = new WObj("{SG}", "PlayerState", "StateGroup");
        var none = O("None", "State"); var alive = O("Alive", "State"); var dead = O("Dead", "State");
        var cAlive = O("Alive"); var cDead = O("Dead"); var cHurt = O("Hurt");

        var plan = Planner.Build(Snap(new[] { cAlive, cDead, cHurt }, new[] { none, alive, dead }, group: stateGroup));

        var issue = Assert.Single(plan.Issues, i => i.Kind == IssueKind.EmptyAssignment);
        Assert.Equal(Severity.Info, issue.Severity);
        Assert.Contains("None", issue.ObjectNames);
        Assert.Equal(new[] { "Hurt" }, plan.ActionsOf<CreateSwitch>().Select(c => c.Name));
        Assert.Equal(3, plan.ActionsOf<Assign>().Count());
    }

    [Fact]
    public void StateGroupNone_WithAssignment_IsNotReported()
    {
        var stateGroup = new WObj("{SG}", "PlayerState", "StateGroup");
        var none = O("None", "State"); var alive = O("Alive", "State");
        var cAlive = O("Alive");

        var plan = Planner.Build(Snap(new[] { cAlive }, new[] { none, alive }, new[] { (cAlive, none) }, group: stateGroup));

        Assert.DoesNotContain(plan.Issues, i => i.Kind == IssueKind.EmptyAssignment);
    }

    // ------------------------------------------------------------------ Group 相关

    [Fact]
    public void NoGroup_AndNoOverride_IsError()
    {
        var plan = Planner.Build(Snap(new[] { O("Grass") }, Array.Empty<WObj>(), noGroup: true));
        Assert.Empty(plan.Actions);
        Assert.Contains(plan.Issues, i => i.Kind == IssueKind.NoGroup && i.Severity == Severity.Error);
    }

    [Fact]
    public void NoGroup_WithOverride_SetsGroupFirst()
    {
        var other = new WObj("{G2}", "Material", "SwitchGroup");
        var plan = Planner.Build(Snap(new[] { O("Grass") }, Array.Empty<WObj>(), noGroup: true, groupOverride: other));

        Assert.IsType<SetGroup>(plan.Actions[0]);
        Assert.Equal(other, plan.Group);
    }

    [Fact]
    public void GroupOverride_DifferentFromExisting_IsRefused()
    {
        var other = new WObj("{G2}", "Material", "SwitchGroup");
        var plan = Planner.Build(Snap(new[] { O("Grass") }, Array.Empty<WObj>(), groupOverride: other));

        Assert.Empty(plan.Actions);
        Assert.Contains(plan.Issues, i => i.Kind == IssueKind.GroupMismatch);
    }

    [Fact]
    public void CreatingSwitch_InSharedGroup_WarnsAboutOtherContainers()
    {
        var otherContainer = new WObj("{C2}", "Bodyfall_Switch", "SwitchContainer");
        var plan = Planner.Build(Snap(new[] { O("Ice") }, Array.Empty<WObj>(), others: new[] { otherContainer }));

        var issue = Assert.Single(plan.Issues, i => i.Kind == IssueKind.SharedGroupImpact);
        Assert.Contains("Bodyfall_Switch", issue.ObjectNames);
    }

    [Fact]
    public void NoDefaultSwitch_IsInfo()
    {
        var plan = Planner.Build(Snap(new[] { O("Grass") }, new[] { O("Grass", "Switch") }, withDefault: false));
        Assert.Contains(plan.Issues, i => i.Kind == IssueKind.NoDefaultSwitch && i.Severity == Severity.Info);
    }

    // ------------------------------------------------------------------ 子对象还挂在其他 Switch 上（Planner 第 6 步）

    [Fact]
    public void ExtraAssignment_DefaultOnlyReports()
    {
        var grass = O("Grass");
        var sGrass = O("Grass", "Switch"); var sDirt = O("Dirt", "Switch");
        // Grass 只被手动分到了 Dirt，还没分到 Grass
        var plan = Planner.Build(Snap(new[] { grass }, new[] { sGrass, sDirt }, new[] { (grass, sDirt) }));

        Assert.Empty(plan.ActionsOf<Unassign>());
        var a = Assert.Single(plan.ActionsOf<Assign>());
        Assert.Equal(sGrass.Id, a.SwitchId);                       // 只分配到同名的 Grass，不会多出一个 Dirt 的分配
        var issue = Assert.Single(plan.Issues, i => i.Kind == IssueKind.ExtraAssignment);
        Assert.Equal(Severity.Warning, issue.Severity);
        Assert.Contains("Grass", issue.ObjectNames);
        Assert.Contains("Dirt", issue.ObjectNames);
        Assert.False(string.IsNullOrWhiteSpace(issue.Message));
    }

    [Fact]
    public void ExtraAssignment_WhenAlreadyCorrectlyAssigned_IsStillReported()
    {
        // Grass 已经正确分到 Grass，同时还挂在 Dirt 上
        var grass = O("Grass");
        var sGrass = O("Grass", "Switch"); var sDirt = O("Dirt", "Switch");
        var plan = Planner.Build(Snap(new[] { grass }, new[] { sGrass, sDirt }, new[] { (grass, sGrass), (grass, sDirt) }));

        Assert.False(plan.HasChanges);
        Assert.Single(plan.AlreadyOk);
        Assert.Single(plan.Issues, i => i.Kind == IssueKind.ExtraAssignment && i.Severity == Severity.Warning);
    }

    [Fact]
    public void ExtraAssignment_WhenSwitchIsNew_IsStillReported()
    {
        // 测试工程里的 Gravel：Switch Gravel 不存在，Gravel 被手动分到了 Dirt
        var gravel = O("Gravel"); var sDirt = O("Dirt", "Switch");
        var plan = Planner.Build(Snap(new[] { gravel }, new[] { sDirt }, new[] { (gravel, sDirt) }));

        Assert.Equal(new[] { "Gravel" }, plan.ActionsOf<CreateSwitch>().Select(c => c.Name));
        Assert.Single(plan.Issues, i => i.Kind == IssueKind.ExtraAssignment);
        Assert.Empty(plan.ActionsOf<Unassign>());
    }

    [Fact]
    public void ExtraAssignment_ExclusiveRemovesIt()
    {
        var grass = O("Grass");
        var sGrass = O("Grass", "Switch"); var sDirt = O("Dirt", "Switch");
        var plan = Planner.Build(Snap(new[] { grass }, new[] { sGrass, sDirt }, new[] { (grass, sDirt) }),
            new PlannerOptions { Exclusive = true });

        var u = Assert.Single(plan.ActionsOf<Unassign>());
        Assert.Equal(grass, u.Child);
        Assert.Equal(sDirt, u.Switch);
        // 移除不能变成“再分配一次”
        Assert.DoesNotContain(plan.ActionsOf<Assign>(), a => a.SwitchName == "Dirt");
        Assert.Single(plan.Issues, i => i.Kind == IssueKind.ExtraAssignment && i.Severity == Severity.Info);
    }

    [Fact]
    public void Exclusive_RemovingLastAssignment_ReportsEmptySwitch()
    {
        // Gravel 是 Dirt 上唯一的对象；--exclusive 把它移走后 Dirt 就空了，第 7 步要能发现
        var gravel = O("Gravel"); var sDirt = O("Dirt", "Switch");
        var plan = Planner.Build(Snap(new[] { gravel }, new[] { sDirt }, new[] { (gravel, sDirt) }),
            new PlannerOptions { Exclusive = true });

        Assert.Single(plan.ActionsOf<Unassign>());
        Assert.Contains(plan.Issues, i => i.Kind == IssueKind.EmptyAssignment && i.Severity == Severity.Warning
                                          && i.ObjectNames.Contains("Dirt"));
    }

    [Fact]
    public void WithoutExclusive_SwitchWithOnlyExtraAssignment_IsNotEmpty()
    {
        // 不加 --exclusive 时 Gravel 仍留在 Dirt 上，Dirt 不算空分配
        var gravel = O("Gravel"); var sDirt = O("Dirt", "Switch");
        var plan = Planner.Build(Snap(new[] { gravel }, new[] { sDirt }, new[] { (gravel, sDirt) }));

        Assert.DoesNotContain(plan.Issues, i => i.Kind == IssueKind.EmptyAssignment);
    }
}
