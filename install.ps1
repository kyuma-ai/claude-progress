# Claude 進捗をこの PC に入れる。更新するときも同じ。何度実行してもよい
# アプリを作り、Claude への指示を CLAUDE.md に足してから、アプリを開く
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot; $exe = Join-Path $here 'ClaudeProgress.exe'

# 1. アプリを作る。起動中は上書きできないので、先に閉じる
$net = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -ErrorAction SilentlyContinue).Release
if ($net -lt 528040) { throw '.NET Framework 4.8 が必要です。Windows Update で入れてから、もう一度実行してください。' }
foreach ($p in @(Get-Process ClaudeProgress -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })) {
  [void]$p.CloseMainWindow()
  if (-not $p.WaitForExit(5000)) { throw '起動中の「Claude 進捗」を閉じられませんでした。手で閉じてから、もう一度実行してください。' }
}
& (Join-Path $here 'build.ps1')

# 2. Claude への指示を CLAUDE.md に足す。文面は README.md から取る。すでに書いてあれば何も変えない
$readme = [IO.File]::ReadAllText((Join-Path $here 'README.md')).Replace("`r`n", "`n")
$m = [regex]::Match($readme, '(?s)\n## Claude への指示\n.*?\n```markdown\n(.*?)\n```')
if (-not $m.Success) { throw 'README.md に「Claude への指示」の文面が見つかりません。' }
$text = $m.Groups[1].Value
$dir = if ($env:CLAUDE_CONFIG_DIR) { $env:CLAUDE_CONFIG_DIR } else { Join-Path $HOME '.claude' }
$md = Join-Path $dir 'CLAUDE.md'
$old = ''; $enc = New-Object Text.UTF8Encoding $false
if (Test-Path -LiteralPath $md) {
  $r = New-Object IO.StreamReader $md, $enc, $true   # 今のファイルの文字コードに合わせて足す
  try { $old = $r.ReadToEnd(); $enc = $r.CurrentEncoding } finally { $r.Close() }
}
if ($old.Replace("`r`n", "`n").Contains($text)) { Write-Host "指示は入っています: $md" }
elseif ($old.Contains('ClaudeProgress')) { Write-Host "指示はすでにありますが、README.md の文面と違います。変えずに残しました: $md" }
else {
  [void][IO.Directory]::CreateDirectory($dir)
  $nl = if ($old.Contains("`r`n")) { "`r`n" } else { "`n" }
  $gap = if ($old.Trim() -eq '') { '' } elseif ($old.EndsWith("`n")) { $nl } else { $nl + $nl }
  [IO.File]::AppendAllText($md, $gap + $text.Replace("`n", $nl) + $nl, $enc)
  Write-Host "指示を足しました: $md"
}

# 3. 開く
Start-Process $exe
Write-Host '終わりました。開いている Claude Code は、開き直すと%と工程が出ます。'
