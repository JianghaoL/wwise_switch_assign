<#
WAAPI 探针：把本工具依赖的每个调用的原始请求/响应存成文本，用来核对代码里的 TODO(验证)，
并在 2024 / 2025 之间做 diff。

用法（PowerShell，在 Wwise 里先选中一个 Switch Container）：
    powershell -ExecutionPolicy Bypass -File tools\probe.ps1
    powershell -ExecutionPolicy Bypass -File tools\probe.ps1 -Port 8090 -OutDir probe_out

输出：probe_out\<Wwise 版本>\NN_名称.txt
然后用 VS Code / WinMerge 对比 probe_out\2024.1.x 和 probe_out\2025.1.x 两个目录。
#>
param(
    [int]$Port = 8090,
    [string]$OutDir = "probe_out"
)

$ErrorActionPreference = "Stop"
$Endpoint = "http://127.0.0.1:$Port/waapi"
$script:Dir = $null
$script:N = 0

function Format-Json([string]$raw) {
    try { return ($raw | ConvertFrom-Json | ConvertTo-Json -Depth 30) } catch { return $raw }
}

function Invoke-Waapi([string]$Name, [string]$Fn, [hashtable]$A = @{}, [hashtable]$O = @{}) {
    $body = @{ uri = $Fn; args = $A; options = $O } | ConvertTo-Json -Depth 10 -Compress
    $status = -1
    $raw = ""
    try {
        $resp = Invoke-WebRequest -Uri $Endpoint -Method Post -UseBasicParsing `
            -ContentType "application/json; charset=utf-8" `
            -Body ([System.Text.Encoding]::UTF8.GetBytes($body))
        $status = [int]$resp.StatusCode
        $raw = [System.Text.Encoding]::UTF8.GetString($resp.RawContentStream.ToArray())
    }
    catch {
        if ($_.Exception.Response) { $status = [int]$_.Exception.Response.StatusCode }
        if ($_.ErrorDetails -and $_.ErrorDetails.Message) { $raw = $_.ErrorDetails.Message }
        else { $raw = $_.Exception.Message }
    }

    if ($script:Dir) {
        $script:N++
        $file = Join-Path $script:Dir ("{0:D2}_{1}.txt" -f $script:N, $Name)
        $text = "// REQUEST`r`n$body`r`n`r`n// HTTP STATUS $status`r`n" + (Format-Json $raw) + "`r`n"
        [System.IO.File]::WriteAllText($file, $text, (New-Object System.Text.UTF8Encoding $false))
    }
    Write-Host ("[{0}] {1,-45} {2}" -f $status, $Fn, $Name)

    if ($status -ne 200) { return $null }
    try { return ($raw | ConvertFrom-Json) } catch { return $null }
}

# ---------------------------------------------------------------- 版本
$info = Invoke-Waapi "getInfo" "ak.wwise.core.getInfo"
if (-not $info) { Write-Host "连不上 Wwise（$Endpoint）。确认 Wwise 已打开工程并在 User Preferences 里启用了 WAAPI。" -ForegroundColor Red; exit 2 }
$v = $info.version
$verName = "{0}.{1}.{2}.{3}" -f $v.year, $v.major, $v.minor, $v.build
$script:Dir = Join-Path $OutDir $verName
New-Item -ItemType Directory -Force -Path $script:Dir | Out-Null
$script:N = 0
Write-Host "Wwise $verName → 输出到 $script:Dir"
Invoke-Waapi "getInfo" "ak.wwise.core.getInfo" | Out-Null

# ---------------------------------------------------------------- 函数是否存在 + 参数 schema
$fns = Invoke-Waapi "getFunctions" "ak.wwise.waapi.getFunctions"
$needed = @(
    "ak.wwise.core.object.get", "ak.wwise.core.object.create", "ak.wwise.core.object.setReference",
    "ak.wwise.core.switchContainer.getAssignments", "ak.wwise.core.switchContainer.addAssignment",
    "ak.wwise.core.switchContainer.removeAssignment",
    "ak.wwise.core.undo.beginGroup", "ak.wwise.core.undo.endGroup", "ak.wwise.ui.getSelectedObjects"
)
if ($fns) {
    foreach ($f in $needed) {
        $ok = $fns.functions -contains $f
        Write-Host ("    {0} {1}" -f ($(if ($ok) { "OK     " } else { "MISSING" })), $f)
    }
}
foreach ($f in @("ak.wwise.core.switchContainer.getAssignments", "ak.wwise.core.switchContainer.addAssignment",
                 "ak.wwise.core.switchContainer.removeAssignment", "ak.wwise.core.object.create",
                 "ak.wwise.core.object.setReference", "ak.wwise.core.undo.endGroup")) {
    Invoke-Waapi ("schema_" + $f.Split(".")[-2] + "_" + $f.Split(".")[-1]) "ak.wwise.waapi.getSchema" @{ uri = $f } | Out-Null
}

# ---------------------------------------------------------------- 选中的 Switch Container
$sel = Invoke-Waapi "getSelectedObjects" "ak.wwise.ui.getSelectedObjects" @{} @{ 'return' = @("id", "name", "type") }
if (-not $sel -or -not $sel.objects -or $sel.objects.Count -eq 0) {
    Write-Warning "Wwise 里没有选中对象。请选中 Footsteps_Switch 后重新运行。"; exit 3
}
$c = $sel.objects[0]
Write-Host "选中：$($c.name) [$($c.type)] $($c.id)"
if ($c.type -ne "SwitchContainer") { Write-Warning "选中的不是 SwitchContainer（是 $($c.type)），后面的调用可能没有意义。" }

$cont = Invoke-Waapi "container_with_refs" "ak.wwise.core.object.get" `
    @{ waql = "`$ `"$($c.id)`"" } `
    @{ 'return' = @("id", "name", "type", "@SwitchGroupOrStateGroup", "@DefaultSwitchOrState") }

Invoke-Waapi "children" "ak.wwise.core.object.get" `
    @{ waql = "`$ `"$($c.id)`" select children" } @{ 'return' = @("id", "name", "type") } | Out-Null

Invoke-Waapi "getAssignments" "ak.wwise.core.switchContainer.getAssignments" @{ id = $c.id } | Out-Null

$gid = $null
if ($cont -and $cont.return -and $cont.return.Count -gt 0) {
    $g = $cont.return[0].'@SwitchGroupOrStateGroup'
    # 实测 2024.1：未设置的引用返回 {"id": 全零 GUID}，不是 null
    if ($g -and $g.id -ne "{00000000-0000-0000-0000-000000000000}") { $gid = $g.id }
}
if ($gid) {
    Invoke-Waapi "group_object" "ak.wwise.core.object.get" `
        @{ waql = "`$ `"$gid`"" } @{ 'return' = @("id", "name", "type") } | Out-Null
    Invoke-Waapi "group_children" "ak.wwise.core.object.get" `
        @{ waql = "`$ `"$gid`" select children" } @{ 'return' = @("id", "name", "type") } | Out-Null
    Invoke-Waapi "group_referencesTo_switchcontainers" "ak.wwise.core.object.get" `
        @{ waql = "`$ `"$gid`" select referencesTo where type = `"SwitchContainer`"" } @{ 'return' = @("id", "name", "type") } | Out-Null
}
else {
    Write-Warning "容器没有绑定 Group，跳过 Group 相关的探测。"
}

# 备用方案：全量查所有 Switch Container（referencesTo 不可用时用）
Invoke-Waapi "all_switchcontainers_fallback" "ak.wwise.core.object.get" `
    @{ waql = "`$ from type SwitchContainer" } @{ 'return' = @("id", "name", "@SwitchGroupOrStateGroup") } | Out-Null

# ---------------------------------------------------------------- 错误格式（故意传错）
Invoke-Waapi "error_bad_waql" "ak.wwise.core.object.get" @{ waql = "`$ this is not waql" } @{ 'return' = @("id") } | Out-Null
Invoke-Waapi "error_unknown_function" "ak.wwise.core.doesNotExist" | Out-Null
Invoke-Waapi "error_getAssignments_bad_id" "ak.wwise.core.switchContainer.getAssignments" `
    @{ id = "{00000000-0000-0000-0000-000000000001}" } | Out-Null

Write-Host ""
Write-Host "完成。打开 $script:Dir 核对，或与另一个版本的目录做 diff。"
