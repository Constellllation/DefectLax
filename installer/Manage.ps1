[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Install','Uninstall')][string]$Action,
    [string]$GameDir = 'D:\SteamLibrary\steamapps\common\Hollow Knight Silksong',
    [ValidateSet('Ask','Files','Enable')][string]$Mode = 'Ask'
)
$ErrorActionPreference = 'Stop'
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$receipt = '.DefectLax.install.json'

function Assert-PlainItem([string]$Path, [bool]$IsFolder = $false) {
    $file = Get-Item -LiteralPath $Path -Force
    if ($file.PSProvider.Name -ne 'FileSystem' -or $file.PSIsContainer -ne $IsFolder -or
        ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "路径类型不符或存在链接，已停止操作。$Path"
    }
}

function Get-TreeFiles([string]$Folder) {
    Assert-PlainItem $Folder $true
    foreach ($entry in Get-ChildItem -LiteralPath $Folder -Force) {
        if ($entry.PSIsContainer) { Get-TreeFiles $entry.FullName }
        else { Assert-PlainItem $entry.FullName; $entry }
    }
}

function Get-ByteHash([byte[]]$Data) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($sha.ComputeHash($Data)).Replace('-','') }
    finally { $sha.Dispose() }
}

function Set-CheckedFile([string]$Path, [byte[]]$Data, [string]$ExpectedHash) {
    Assert-PlainItem $Path
    $temp = "$Path.$([guid]::NewGuid().ToString('N')).tmp"
    $stream = [IO.File]::Open($temp, 'CreateNew', 'Write', 'None')
    try {
        try { $stream.Write($Data, 0, $Data.Length) } finally { $stream.Dispose() }
        if ((Get-ByteHash ([IO.File]::ReadAllBytes($Path))) -ne $ExpectedHash) {
            throw "文件已发生变化，已放弃写入。$Path"
        }
        [IO.File]::Replace($temp, $Path, [NullString]::Value)
    } finally {
        if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
    }
}

function Get-LoaderChange([string]$NewValue) {
    Assert-PlainItem $config
    $bytes = [IO.File]::ReadAllBytes($config)
    $text = $utf8.GetString($bytes)
    $headers = [regex]::Matches($text, '(?im)^\uFEFF?[ \t]*\[General\][ \t]*(?:[#;].*)?\r?$')
    if ($headers.Count -ne 1) { throw 'doorstop_config.ini 中的 [General] 不唯一或缺失。' }
    $start = $headers[0].Index + $headers[0].Length
    $section = ($text.Substring($start) -split '(?m)^[ \t]*\[', 2)[0]
    $flag = [regex]::Match($section, '(?im)^[ \t]*enabled[ \t]*=[ \t]*(true|false)[ \t]*(?:[#;].*)?\r?$')
    if (!$flag.Success -or [regex]::Matches($section, '(?im)^[ \t]*enabled[ \t]*=').Count -ne 1 -or
        [regex]::Matches($section, '(?im)^[ \t]*target_assembly[ \t]*=').Count -ne 1 -or
        $section -notmatch '(?im)^[ \t]*target_assembly[ \t]*=[ \t]*(?:\.[\\/])?BepInEx[\\/]core[\\/]BepInEx\.Preloader\.dll[ \t]*(?:[#;].*)?\r?$') {
        throw '未找到唯一的 Doorstop 开关或 BepInEx 加载路径不符。可选择仅安装文件。'
    }
    $old = $flag.Groups[1]
    if ($old.Value -eq $NewValue) { return }
    $index = $start + $old.Index
    $updated = $utf8.GetBytes($text.Remove($index, $old.Length).Insert($index, $NewValue))
    @{ Old = $old.Value; Before = Get-ByteHash $bytes; After = Get-ByteHash $updated; Data = $updated }
}

function Install-DefectLax {
    if ($Mode -eq 'Ask') {
        Write-Host '1  仅安装文件，保留当前开关。加载器关闭时 Mod 不会生效。'
        Write-Host '2  安装并启用 BepInEx。启动游戏时，现有的其他插件也会一起加载。'
        $answer = Read-Host '请选择 1 或 2，直接回车取消'
        if ($answer -eq '1') { $Mode = 'Files' }
        elseif ($answer -eq '2') { $Mode = 'Enable' }
        else { Write-Host '已取消。'; return }
    }
    $change = $null
    if ($Mode -eq 'Enable') {
        Write-Warning '启用加载器会同时加载其他已安装的插件。'
        Assert-PlainItem (Join-Path $game 'winhttp.dll')
        $change = Get-LoaderChange 'true'
    }
    $source = $PSScriptRoot
    foreach ($sub in 'BepInEx','plugins','DefectLax') {
        $source = Join-Path $source $sub
        Assert-PlainItem $source $true
    }
    Assert-PlainItem (Join-Path $source 'DefectLax.dll')
    Assert-PlainItem (Join-Path $source 'Art') $true
    if (Test-Path -LiteralPath (Join-Path $source $receipt)) { throw '请从解压后的原始安装包运行。' }
    if (Test-Path -LiteralPath $target) { throw "目标已存在。请先卸载旧版本或备份并移走已有文件。$target" }
    $files = @(Get-TreeFiles $source)
    $state = @{ Product = 'DefectLax/1'; Files = @{}; Loader = $null }
    if ($change) { $state.Loader = @{ Old=$change.Old; Before=$change.Before; After=$change.After } }
    $stage = Join-Path $bep ('.DefectLax-' + [guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($stage)
    try {
        foreach ($item in $files) {
            $name = $item.FullName.Substring($source.Length + 1)
            $copy = Join-Path $stage $name
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($copy))
            [IO.File]::Copy($item.FullName, $copy, $false)
            $state.Files[$name] = Get-ByteHash ([IO.File]::ReadAllBytes($copy))
        }
        [IO.File]::WriteAllText((Join-Path $stage $receipt), ($state | ConvertTo-Json -Depth 5), $utf8)
        [IO.Directory]::Move($stage, $target)
    } catch {
        Write-Warning "未完成安装，临时文件保留在 $stage"
        throw
    }
    Write-Host "已安装到 $target"
    if ($change) {
        Set-CheckedFile $config $change.Data $change.Before
        Write-Host '已启用 BepInEx。卸载时会检查并尝试恢复原开关。'
    } else { Write-Host '已保留现有的加载器设置。' }
}

function Uninstall-DefectLax {
    if (!(Test-Path -LiteralPath $target)) { Write-Host '未找到已安装的 DefectLax。'; return }
    $files = @(Get-TreeFiles $target)
    $record = Join-Path $target $receipt
    Assert-PlainItem $record
    $state = [IO.File]::ReadAllText($record, $utf8) | ConvertFrom-Json
    if ($state.Product -ne 'DefectLax/1' -or !$state.Files.'DefectLax.dll') {
        throw '安装记录无效，已保留全部文件。'
    }
    if ($state.Loader) {
        $restored = $false
        try {
            if ($state.Loader.Old -match '\Afalse\z') {
                $change = Get-LoaderChange $state.Loader.Old
                if ($change -and $change.Before -eq $state.Loader.After -and $change.After -eq $state.Loader.Before) {
                    Set-CheckedFile $config $change.Data $change.Before
                    $restored = $true
                }
            }
        } catch { Write-Warning $_.Exception.Message }
        if ($restored) { Write-Host '已恢复原来的 Doorstop 开关。' }
        else { Write-Warning '配置已变化或无法恢复。已保留当前设置，请手动检查 doorstop_config.ini 的 [General] enabled。' }
    }
    $dirs = @{}
    foreach ($item in $files) {
        if ($item.FullName -eq $record) { continue }
        $name = $item.FullName.Substring($target.Length + 1)
        $expected = $state.Files.PSObject.Properties[$name]
        if ($expected -and $expected.Value -eq (Get-ByteHash ([IO.File]::ReadAllBytes($item.FullName)))) {
            [IO.File]::Delete($item.FullName)
            $parent = $item.Directory
            while ($parent -and $parent.FullName.StartsWith($target + '\', [StringComparison]::OrdinalIgnoreCase)) {
                $dirs[$parent.FullName] = $true
                $parent = $parent.Parent
            }
        } else { Write-Warning "已保留新增或修改过的文件 $name" }
    }
    [IO.File]::Delete($record)
    $dirs[$target] = $true
    foreach ($dir in $dirs.Keys | Sort-Object Length -Descending) {
        if ([IO.Directory]::GetFileSystemEntries($dir).Length -eq 0) { [IO.Directory]::Delete($dir, $false) }
    }
    if (Test-Path -LiteralPath $target) { Write-Warning "仍有保留文件，请检查 $target" }
    else { Write-Host '已卸载 DefectLax。' }
}

try {
    if (!(Test-Path -LiteralPath $GameDir) -and !$PSBoundParameters.ContainsKey('GameDir')) {
        $GameDir = (Read-Host '请输入包含 Hollow Knight Silksong.exe 的目录').Trim('"')
    }
    if ([string]::IsNullOrWhiteSpace($GameDir)) { throw '未指定游戏目录。' }
    $game = (Get-Item -LiteralPath $GameDir -Force).FullName
    $bep = Join-Path $game 'BepInEx'
    $plugins = Join-Path $bep 'plugins'
    $target = Join-Path $plugins 'DefectLax'
    $config = Join-Path $game 'doorstop_config.ini'
    foreach ($dir in $game,$bep,$plugins) { Assert-PlainItem $dir $true }
    Assert-PlainItem (Join-Path $game 'Hollow Knight Silksong.exe')
    if (Get-Process -Name 'Hollow Knight Silksong' -ErrorAction SilentlyContinue) { throw '请先退出游戏。' }
    Write-Host "游戏目录为 $game"
    if ($Action -eq 'Install') {
        Assert-PlainItem (Join-Path $bep 'core') $true
        Assert-PlainItem (Join-Path $bep 'core\BepInEx.Preloader.dll')
        Assert-PlainItem (Join-Path $bep 'core\BepInEx.dll')
        Install-DefectLax
    } else { Uninstall-DefectLax }
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    exit 1
}
