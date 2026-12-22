# ClaudeProgress.exe を作り直す。Windows 標準の .NET Framework だけを使う(追加インストール不要)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot; $src = Join-Path $here 'src'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /warn:4 "/out:$here\ClaudeProgress.exe" `
  "/win32icon:$src\app.ico" "/win32manifest:$src\app.manifest" "/resource:$src\app.ico,app.ico" "/lib:$fw\WPF" `
  /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Web.Extensions.dll /r:System.Core.dll `
  /r:UIAutomationTypes.dll "$src\App.cs" "$src\Window.cs" "$src\Watcher.cs"
if ($LASTEXITCODE -ne 0) { throw 'ビルドに失敗しました。ClaudeProgress.exe が起動中なら、終了してからやり直してください。' }
Write-Host "できました: $here\ClaudeProgress.exe"
