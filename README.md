# Claude 進捗

起動中の Claude Code の進み具合を、いつも見えるところに出しておく Windows アプリ。
`ClaudeProgress.exe` をダブルクリックで開く(リポジトリには入れていない。最初に下の「作り直す」で作る)。
読むだけで、通信はせず、Claude のファイルも書き換えない。

## 操作

| したいこと | 操作 |
|---|---|
| 文字の拡大・縮小 | 右上の虫めがね、`Ctrl`+ホイール、`Ctrl`+`+` / `-`(`Ctrl`+`0` で100%) |
| 窓の大きさ | 端をドラッグ |
| 細い帯にする(ミニ表示) | 右上の矢印、または `Ctrl`+`M` |
| 最小化 | `—`。タスクバーのアイコンにも進み具合が出る |
| 最前面の固定・解除 | ピン |
| 詳しく見る | 項目をクリック(依頼の全文、最近の操作) |
| Windows の起動時に開く | 右クリックのメニュー(初期値はオフ) |

## 表示の元

- **状態・今の操作・裏の処理:** `~/.claude/sessions/*.json` と会話ログから自動で出る。
  Claude Code の内部ファイルなので、更新で形式が変わると出なくなることがある。直すのは `src/Watcher.cs`。
- **%・工程・計算ごとのバー:** 下の進捗ファイルがあるときだけ出る。
  Claude に書いてもらうために、`~/.claude/CLAUDE.md` に「時間のかかる作業では進捗ファイルを書く」という指示を入れておく。

## 進捗ファイル

`%LOCALAPPDATA%\ClaudeProgress\progress\<セッションID>.json`(UTF-8)。
セッションIDは環境変数 `CLAUDE_CODE_SESSION_ID`。1秒ごとに読み直す。

```json
{
  "title": "GFM並列の改善",
  "session": "<セッションID>",
  "steps": [
    {"name": "原因の分析", "status": "done"},
    {"name": "PSIMでの検証", "status": "running"},
    {"name": "グラフ作成", "status": "todo"}
  ],
  "jobs": [
    {"name": "分担 5:1", "start": "2026-12-22T16:24:00", "expect_min": 9,
     "done_file": "C:/path/to/result.npz", "pid": 1234}
  ]
}
```

- `status`: `done` / `running` / `todo` / `error`
- `jobs` は時間のかかる計算用で、省略できる。経過時間 ÷ `expect_min` で%と残り時間を**見込み**として出す。
  `done_file` が `start` より後にできたら完了、`pid` のプロセスが結果なしで消えたら停止と出す。
- 全体の%は、完了した工程の割合(進行中の工程には `jobs` の平均を足す)。`"percent": 55` と書けばそれを優先する。
- セッションが終わったあとも、最後の書き込みから24時間は出る。

## 作り直す

Windows と .NET Framework 4.8 があればよい。アプリを終了してから `powershell -ExecutionPolicy Bypass -File build.ps1`。
設定(位置・倍率など)は `%LOCALAPPDATA%\ClaudeProgress\settings.json`。
