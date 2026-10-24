<#
    デスクトップに起動用のショートカットを作る。

        pwsh -File build/create-shortcut.ps1              # 発行してからショートカットを作る
        pwsh -File build/create-shortcut.ps1 -NoPublish   # 発行済みの dist をそのまま使う
        pwsh -File build/create-shortcut.ps1 -Remove      # ショートカットを削除する
#>
[CmdletBinding()]
param(
    [string] $Name = '木材建材・住宅 AI 構築シミュレーター',
    [switch] $NoPublish,
    [switch] $Remove
)

$ErrorActionPreference = 'Stop'

$root     = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$distDir  = Join-Path $root 'dist'
$exePath  = Join-Path $distDir 'LumberAiSim.exe'
$desktop  = [Environment]::GetFolderPath('Desktop')
$linkPath = Join-Path $desktop "$Name.lnk"

if ($Remove) {
    if (Test-Path $linkPath) { Remove-Item $linkPath -Force; Write-Host "削除しました: $linkPath" }
    else { Write-Host "ショートカットは見つかりませんでした: $linkPath" }
    return
}

if (-not $NoPublish) {
    Write-Host '==> Release 構成 (ReadyToRun) で発行しています'
    & dotnet publish (Join-Path $root 'src\LumberAiSim.App\LumberAiSim.App.csproj') -c Release -o $distDir --nologo -v:q
    if ($LASTEXITCODE -ne 0) { throw "発行に失敗しました (exit $LASTEXITCODE)" }
}
if (-not (Test-Path $exePath)) { throw "実行ファイルが見つかりません: $exePath" }

$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($linkPath)
$link.TargetPath       = $exePath
$link.WorkingDirectory = $distDir
$link.IconLocation     = "$exePath,0"
$link.Description      = '木材建材・住宅販売の AI/IoT 活用情報を手動で収集して SQL Server に記録し、構築例を試算する'
$link.WindowStyle      = 1
$link.Save()
[System.Runtime.InteropServices.Marshal]::ReleaseComObject($shell) | Out-Null
Write-Host "作成しました: $linkPath"
