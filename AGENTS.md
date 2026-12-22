# MGA Sonic Anvil 開発引継書（AI エージェント向け）

このファイルは、Cursor 以外の AI（Codex / Claude Code / Copilot / Gemini など）でも開発を続けられるようにするための引継書です。
作業を始める前に最後まで読んでください。内容が古くなったら、気づいた人（AI を含む）が更新してください。

最終更新: 2026-12-23（バージョン 1.5.1-beta 時点）

---

## 1. 必ず守ること（最重要）

| # | 約束 | 補足 |
|---|------|------|
| 1 | **ユーザーへの返答は日本語** | コード中のコメント・XML ドキュメントも日本語が基本 |
| 2 | **動作確認（デバッグ）はユーザーが行う** | 指示がない限り、画面操作・スクリーンショット・アプリ起動による検証はしない。ビルドとテストまでは AI がやってよい。確認してほしい点と手順をユーザーに伝える |
| 3 | **おかしいと思ったら言う** | ユーザー自身が「僕も間違えるので、なんかおかしいと思ったら言ってね」と明言している。仕様の矛盾・誤字・更新履歴と実装の食い違いは、作業前に指摘する |
| 4 | **仕様判断はユーザーに聞く** | 共通化が困難なもの、理不尽に見える仕様、無効化するかどうかの判断は勝手に決めない。「あまり無理はしないで」とも言われている |
| 5 | **コミット前に 6 項目チェック**（→ 第 8 章） | 頼まれていなくても、コミットするときは毎回実施し、項目ごとに報告してからコミット |
| 6 | **頼まれていないコミット・プッシュ・リリースはしない** | 「コミットして」「リリースして」と言われてから行う |

Cursor 用のルールは `.cursor/rules/*.mdc` にあります（`pre-commit-checklist.mdc` と `no-computer-use.mdc`）。他の AI はこれを自動で読まないため、本書に同じ内容を書き写しています。ルールを変えたら両方を更新してください。

---

## 2. プロジェクト概要

- **何のアプリか:** ゲーム向けの波形エディタ兼プレイヤー。聴きながら切って、マーカーとループを付け、Wwise の Interactive Music へ Wave 単体で EXPORT（WAAPI 経由）する。
- **本線:** Windows 版（.NET 8 + WPF）。Mac 版（Swift / AppKit）は並行・後追いで、まだ未着手（`apps/macos/`、方針は `docs/mac/`）。
- **バージョン:** `MgaSonicAnvil.csproj` の `<Version>`（現在 `1.5.1-beta`）。`Domain/AppVersion.cs` がアセンブリ属性から読む。
- **リポジトリ:** https://github.com/mga-ueda/MGA-Sonic-Anvil （公開、MIT）
- **配布:** GitHub Releases に win-x64 の単一 exe を zip で置く。アプリは起動時に Releases API を見て新版を通知する（自動ダウンロードはしない）。
- **マニュアル:** `docs/manual.ja.html` / `docs/manual.en.html`（GitHub Pages で公開。アプリの `?` ボタンからも開く）。
- **会社:** MIYABI GAME AUDIO INC.
- **規模:** アプリ本体のソースは約 23 万行（C# / XAML）。テストは xUnit で約 1,750 件。

---

## 3. 開発環境・ビルド・テスト

### 必要なもの

- Windows 10/11、.NET SDK 8（`net8.0-windows10.0.17763.0`）
- `gh`（GitHub CLI。リリース時のみ）
- 任意: LAME（`lame.exe`）、FFmpeg（`ffmpeg.exe`）。どちらも同梱しない。ユーザーが設定でパスを指定する外部ツール。

### ビルド

```powershell
# 実行中のアプリが exe をロックするので、先に止めてからビルドする（スクリプトが自動でやる）
powershell -NoProfile -ExecutionPolicy Bypass -File .vscode/build-debug.ps1

# 単純にビルドだけなら
dotnet build MgaSonicAnvil.sln -c Debug -nologo
```

出力先: `bin/Debug/net8.0-windows10.0.17763.0/MGA Sonic Anvil.exe`

### テスト

テストプロジェクトは **`testdata/MgaSonicAnvil.Tests.csproj`**（フォルダ名が `testdata` なので注意）。本体は `InternalsVisibleTo` で `internal` を公開している。

```powershell
# 普段はこれ。変更に関係するテストクラスだけを流す
dotnet test testdata/MgaSonicAnvil.Tests.csproj --filter "FullyQualifiedName~EditorModeCapabilitiesTests"
```

- テストファイルは `testdata/<対象クラス名>Tests.cs`。機能を直したら対応するテストを足す・直すのが慣例。
- `UiStrings.Language` などのグローバル状態を触るテストがあるため、並列実行は無効（`testdata/TestAssemblyInfo.cs`）。
- **既知の問題（2026-12-23 時点）:** 全件を一度に流すと、WPF 系テストのスレッド問題で一部が失敗し（例: `ControlCornerRadiusSettingsTests` が「別のスレッドが所有」で落ちる）、最後に `HwndSubclass` 内の例外でテストホストがクラッシュして中止される。個別に流すと通る。全件実行の結果を「回帰」と誤認しないこと。直すなら別タスクとしてユーザーに相談する。
- `testdata/reference_signals/` と `testdata/gapless/` は生成物（gitignore 済み）。

### 起動（参考）

AI からは起動しない（第 1 章 #2）。ユーザーは VS Code / Cursor の F5 で起動する。

- 「デバッガなし」構成: `.vscode/f5-handoff.ps1` がビルドして exe を直接起動する。環境変数 `MGA_F5_HANDOFF_EXE=1` が付いた dll ホスト側は `Program.Main` で即終了する。デバッガが付いていると一部 VST3（Altiverb など）が読めないための仕組み。
- 「デバッガ付き」構成もある。

### publish（リリース用）

```powershell
dotnet publish MgaSonicAnvil.csproj -c Release -r win-x64 --self-contained true -o publish\publish-<版>
```

単一 exe（約 190 MB）。圧縮の扱いは第 9 章の「圧縮方法（ウイルス判定対策）」を必ず読むこと。

---

## 4. ディレクトリ構成

| 場所 | 内容 |
|------|------|
| `Program.cs` / `App.xaml(.cs)` | エントリ。二重起動防止（`SingleInstance.cs`）、起動ファイル（`LaunchFiles.cs`）、VST3 プローブ用子プロセスの入口 |
| `UI/` | WPF の画面。`MainWindow` は機能ごとの partial に分割（下表） |
| `Audio/` | 再生・録音・コーデック・メーター・解析・VST3 ホスト・書き出し |
| `Editing/` | 編集コマンド（Undo/Redo）、`ProcessEdits.*`（加工処理の本体） |
| `Domain/` | UI 非依存の型・ロジック。**`UiStrings*.cs`（全表示文言）** もここ |
| `Config/` | 設定（`AppSettings`）、保存場所（`AppStorage`）、セッション復元、プリセット、ライブラリ索引（SQLite） |
| `Wwise/` | WAAPI クライアントと Wave 単体 EXPORT |
| `Video/Dxgi/` | 動画再生（D3D11 / DXGI、FFmpeg パイプ） |
| `Themes/` | `UiColors.xaml`（色の既定）、`Controls.xaml` |
| `native/` | 同梱 DLL のソースとビルド済みバイナリ（Signalsmith Stretch＝ピッチ、EffeTune Rhythm＝BPM）。`build-win-x64.cmd` で再ビルド |
| `testdata/` | xUnit テスト一式 |
| `docs/` | マニュアル（ja/en）、Pages トップ（`index.html`）、Mac 方針（`docs/mac/`）、モード別能力表（`mode-capabilities-markers.xlsx`） |
| `tools/` | 補助ツール（アイコン生成、ギャップレス試験 MP3 生成） |
| `apps/macos/` | Mac 版の置き場（未着手） |
| `artifacts/`, `publish/`, `bin/`, `obj/` | 生成物。gitignore 済み。`artifacts/` に過去の配布 zip と更新履歴（`release-notes-<版>.md`）がある |

### `MainWindow` の partial 分割（主なもの）

| ファイル | 担当 |
|----------|------|
| `MainWindow.xaml.cs` | フィールド・初期化・共通 |
| `MainWindow.Shortcuts.cs` | **全キーボードショートカット**（約 4,000 行） |
| `MainWindow.Playback.cs` | 再生・シーク・スクラブ |
| `MainWindow.Edit.cs` / `.History.cs` | 編集操作、履歴（Undo/Redo、履歴のコピペ） |
| `MainWindow.File.cs` / `.Export.cs` / `.TabExport.cs` | 開く・保存・書き出し |
| `MainWindow.Tabs.cs` / `.Tiles.cs` / `.TileSearch.cs` / `.TabBatch.cs` | タブ、タイル表示、複数タブ一括処理 |
| `MainWindow.Library*.cs` | プレイヤーモード（ライブラリツリー、このPC、プレイリスト、動画/PDF） |
| `MainWindow.LayerMusic.cs` | F3 Interactive Music Checker |
| `MainWindow.Vst.cs` | VST3 インサート |
| `MainWindow.Waapi.cs` | Wwise EXPORT |
| `MainWindow.VolumeCurve.cs` / `.PitchCurve.cs` / `.Crossfade.cs` / `.Record.cs` / `.Format.cs` | 各機能 |

巨大ファイル（`WaveformView.cs` 約 8,400 行、`LibraryBrowserView.cs` 約 7,700 行など）があるので、全体を読まずに `rg` で該当箇所を探してから部分的に読むこと。

---

## 5. アーキテクチャの要点

### 画面モード

コード上の名前とユーザーの呼び方が違うものがあるので注意。

| 呼び方 | キー | コード上の主な名前 |
|--------|------|--------------------|
| エディタモード（既定） | F11 / F12 で戻る | `MainWindow` 本体、`WaveformView` |
| プレイヤーモード（ライブラリ） | F10 | `LibraryPlayerMode`、`LibraryBrowserView*`、`MainWindow.Library*` |
| このPC ペイン | F1 で開閉 | `LibraryBrowserView.ThisPc.cs`、`LibraryThisPcPaths` |
| Interactive Music Checker（「レイヤーミュージックモード」とも呼ぶ） | F3 | `LayerMusic*`（`LayerMusicCheckerView`、`MainWindow.LayerMusic.cs`） |
| プレイリストと波形だけ | F9 | `WindowLayoutSlot.F9` |
| 動画 / PDF ミニプレイヤー | F8 | `MainWindow.LibraryVideoMini.cs` |

F9〜F12 はレイアウト枠（`WindowLayoutSlot`、`Config/WindowLayoutPreset.cs`、`Config/AppLaunchModes.cs`）。

### F3（Interactive Music Checker）の設計方針 ★

**F3 は「エディタモードの機能を基本すべて共有し、できないものだけ拒否する」方針。** 個別実装を増やすとメンテが大変になるため、ユーザーがこの方針に切り替えている。

- 拒否の一覧は `UI/EditorModeCapabilities.cs` に集約されている（Transport・波形メニュー・ショートカット）。F3 で何かを無効にするときは、ここに足すのが正。
- F3 専用の分岐をあちこちに書かない。エディタ側の共通経路に乗せる。
- 対応表は `docs/mode-capabilities-markers.xlsx` にもある。

### ドキュメントと編集履歴

- `AudioDocument`（`Audio/AudioDocument*.cs`）が 1 ファイル分の PCM（float）とマーカー・リージョン・ループなどを持つ。
- `DocumentSession`（タブ 1 枚）＝ `AudioDocument` ＋ `EditHistory`。`DocumentWorkspace` が全タブを持つ。
- 編集はすべて `IEditCommand`（`Editing/Commands/`）を `EditHistory` に積む。`Replay`（別ドキュメントへの再適用。履歴のコピペ用）と `Persist`（起動時復元用の `HistoryRecipe`）も実装する。
- 実際の加工処理は `Editing/ProcessEdits.*.cs`。

### 設定と保存場所

- 保存先: `%LocalAppData%\MGA\MGA Sonic Anvil\`（`settings.json`、未保存タブのセッション）。**exe の横には書かない。**
- `AppSettings.CurrentGeneration` が一致しない設定ファイルは破棄して作り直される。**むやみに上げない。**
- 設定のエクスポート/インポート（`Config/SettingsTransfer.cs`）は `AppSettings` の JSON 丸ごとコピー。**パス・デバイス・マシン固有の設定を追加したら、`SanitizeDevices` / `SanitizePathFields` などのスキップ一覧にも必ず追加すること。** 書かなければ自動でエクスポートされてしまう。

### 表示文言（日英）

- **ユーザーに見える文言はすべて `Domain/UiStrings*.cs` に置く。** `UiStrings.Get("日本語", "English")` / `UiStrings.Format(...)` の形。コードに直接文字列を書かない。
- 日本語版は現状の文言（英語のままのラベルも含む）を維持し、英語版では日本語部分だけを訳す。
- 言語は設定の Auto / Japanese / English（Auto は OS が日本語なら日本語）。

### 色

- **色をハードコードしない**（`#RRGGBB`、`Color.FromRgb`、`SolidColorBrush` の直書きなど）。`Themes/UiColors.xaml` のキーや `UI/UiColors.cs`、テーマ設定経由で参照する。新しい色が必要なら、まず `UiColors.xaml` にキーを追加する。
- ユーザーは毎回これを確認するので、新機能では特に注意。強制テストはあえて作っていない（ガイドライン扱い）。

### その他の方針

- **破壊編集で、チャンクを勝手に掃除しない。** ビット深度変換なども含め、WAVE のチャンクは保持する。削除はヘッダクリーナー（`WaveChunkCleanPolicy`）でユーザーが選んだときだけ。
- Wwise EXPORT は「Wave 単体」モードのみ。マーカー名の末尾 `-A` / `-L` / `-E` とサンプルループを使い、Music Playlist Container として取り込む。Custom Cue にはしない。詳細は `docs/mac/waapi-wave-only.md` と `Wwise/WaveOnlyPlanBuilder.cs`。
- VST3 ホストは C# から COM で直接叩いている（`Audio/Vst3*.cs`）。プラグインの工場情報の問い合わせは、クラッシュ対策で子プロセス（`Vst3FactoryProbe`）で行う。
- LAME / FFmpeg は同梱・リンクしない（ライセンス上の理由）。プロセスとして呼ぶだけ。
- ダイアログの Esc 閉じは `closeOnEscape` / `isCancel` で明示する慣例（`UI/AppDialogKeys.cs`）。

---

## 6. コード規約

既存コードに合わせる。主なもの:

- C# 12、`Nullable` 有効、file-scoped namespace（`namespace MgaSonicAnvil.UI;`）。名前空間はフォルダと一致。
- クラスは基本 `internal`（`static` / `sealed` を適切に）。コレクション式 `[]` を使う。
- `if` などは 1 行でも必ず波かっこを付ける。インデントはスペース 4。
- XML ドキュメントコメント（`/// <summary>`）とコメントは日本語。**コメントは「コードからは読めない制約・理由」だけを書く。**「次の行で何をするか」「誰が直したか」は書かない。
- 大きいクラスは機能単位で partial ファイルに分ける（`MainWindow.Xxx.cs`、`LibraryBrowserView.Xxx.cs`、`ProcessEdits.Xxx.cs` の形）。
- 新しい表示文言は `UiStrings`、新しい色は `UiColors.xaml` へ。

---

## 7. ドキュメント更新

UI・挙動・設定・ショートカットを変えたら、同じ作業の中で次も直す。

- `docs/manual.ja.html` と `docs/manual.en.html`（日英の内容を一致させる。見出し ID と相互リンクも確認）。必要なら `docs/index.html`。
- ショートカットを変えたら `UI/MainWindow.Shortcuts.cs`、メニュー表記（`UiStrings.Menus.cs` など）、マニュアルの「12. ショートカット」の表記を一致させる。F3 で無効にするなら `EditorModeCapabilities` とマニュアルの備考も。
- マニュアルの文体: 短い文で、です・ます調。細かい条件は `<details class="more">`（「くわしく」）の中へ。
- README（`README.md` / `README.en.md`）は大きな機能追加のときだけ。
- Mac 未対応の機能は `docs/mac/feature-matrix.md` の Mac 列を「なし」のまま残す。

---

## 8. コミットの決まり

### コミット前の 6 項目チェック（毎回必須）

コミットする直前に、各項目について「何をやったか」を一文ずつユーザーに報告してからコミットする。「チェック済み」の一言で済ませない。ユーザーが「チェックはスキップしてコミット」と明示したときだけ省略してよい。

1. **デッドコード:** 今回の差分と関連箇所から、未使用のメソッド・変数・using・到達不能分岐・コメントアウト残骸を探して消す。
2. **不要ファイル:** 一時ファイル、誤生成物、空の残骸、意図しない追加ファイルがないか確認する。`.env` などの秘密ファイルはコミットしない。
3. **マニュアル:** 第 7 章のとおり、日英の食い違い・リンク切れ・手順の欠落を直す。
4. **ショートカットキー:** キー割り当てやメニュー表記を変えたら、`MainWindow.Shortcuts.cs`・メニュー・マニュアルの一致と衝突を確認する。
5. **個人情報・企業秘密:** 実名以外の個人情報、社内パス、トークン、パスワード、顧客名・未公開案件名が差分に入っていないか確認する。
6. **論理分割:** 機能追加・バグ修正・リファクタリング・ドキュメント・テストが混ざっていたら、可能な範囲で必ず別コミットに分ける（「全部コミットして」と言われても分ける）。密結合で分けられないときだけ 1 本にし、その理由を報告する。

### コミットメッセージ

- 日本語、1 行、「〜する。」で終える。例:
  - `F3 の Fade 欄を触った後、チェッカー本体へフォーカスを戻す。`
  - `プレイリスト編集メニューとプレイヤーの無音挿入不可をマニュアルに反映する。`
  - `バージョンを 1.5.1-beta に上げる。`
- 内容が多いときは、1 行目に短いサマリ、空行のあとに箇条書き。
- テストの追加は「〜をテストする。」、マニュアルは「〜をマニュアルに反映する。」のように別コミットにすることが多い。
- `main` ブランチに直接コミットしている（PR 運用はしていない）。プッシュは指示されてから。

---

## 9. リリース手順

ユーザーが更新履歴の文面を渡してくれるので、**プッシュ前に誤字や実装との食い違いを指摘する**（過去に「推移」→「遷移」を直した例あり）。

1. 修正をコミットする（第 8 章）。
2. バージョンを上げる: `MgaSonicAnvil.csproj` の `Version` / `AssemblyVersion` / `FileVersion` を書き換え、`バージョンを X に上げる。` で単独コミット。
   - **注意:** PowerShell の `Set-Content -Encoding UTF8` は BOM を付ける。csproj に BOM を入れないこと（付いたら除去する）。
3. publish して zip を作る:
   ```powershell
   dotnet publish MgaSonicAnvil.csproj -c Release -r win-x64 --self-contained true -o publish\publish-<版>
   Compress-Archive -Path "publish\publish-<版>\MGA Sonic Anvil.exe" -DestinationPath artifacts\MGA-Sonic-Anvil-v<版>-win-x64.zip -CompressionLevel Optimal
   ```
   zip の中身は exe 1 本だけ。exe の製品バージョンが新しい版になっていることを確認する。
4. 更新履歴を `artifacts/release-notes-<版>.md` に書く。形式:
   ```markdown
   ## 1.5.1-beta

   ## バグ
   - 〜を修正しました。
   ## 仕様変更
   - 〜
   ## 機能追加
   - 〜
   ```
5. 指示が出たら公開:
   ```powershell
   git push origin main
   git tag v<版>; git push origin v<版>
   gh release create v<版> "artifacts\MGA-Sonic-Anvil-v<版>-win-x64.zip" --title "MGA Sonic Anvil <版>" --notes-file artifacts\release-notes-<版>.md --latest
   ```
   git の進捗出力が PowerShell では赤いエラー表示になるが、成功している。終了コードと結果で判断する。

### 圧縮方法（ウイルス判定対策）

過去（v1.3.5-beta、2026-11）に、配布 zip を Windows Defender がトロイの木馬として削除する問題が起きた。未署名の単一ファイル exe が、内部圧縮のせいでパッキング型マルウェアに似て見えたことが原因と判断している。対策として次の形に固定した。**変えないこと。**

- `MgaSonicAnvil.csproj` の `EnableCompressionInSingleFile=false`（exe の中身を圧縮しない）。`PublishSingleFile=true` と `IncludeNativeLibrariesForSelfExtract=true` は残している。このため exe は約 190 MB と大きいが、zip にすると約 72〜75 MB になる。
- zip は **exe 1 本だけ** を `Compress-Archive -CompressionLevel Optimal`（標準の deflate）で作る。zip の中に他のファイルを足さない。7-Zip・自己展開 exe・パスワード付き zip など凝った方法にしない。
- **この対策で誤検知は解消した**（ユーザーが確認済み）。誤検知の申請（Microsoft への提出）はしていない。コード署名もしていない。
- 再発の報告があれば、まずこの設定が戻っていないか、zip に余計なものが入っていないかを確認する。それでも出るときの次の手は、VirusTotal での比較、コード署名、誤検知の申請（ユーザーに相談してから）。

### サイレント差し替え

版を上げずに、公開済みリリースの配布 zip だけを入れ替えること。更新履歴は変えない。過去には v1.3.5-beta で、上の圧縮設定を直したときに行った。

```powershell
gh release upload "v<版>" "artifacts\MGA-Sonic-Anvil-v<版>-win-x64.zip" --clobber
gh release view "v<版>" --json url,tagName,name,assets
```

- `--clobber` は同名のアセットを上書きする。zip のファイル名は元のものと同じにする。
- 事前に、第 3 章のとおりその版のコードで publish し直し、新しい zip を作る。
- **更新通知は出ない。** アプリは版番号の比較で更新を知らせるので、すでにその版を使っている人には、差し替えたことが伝わらない。
- **タグが指すコミットは変わらない。** 差し替えた zip は、タグより新しいコミットでビルドされたものになる場合がある。必要ならユーザーに伝える。
- バグ修正を届けたいだけなら、サイレント差し替えより版を上げる通常リリースのほうが通知が出るので確実。どちらにするかはユーザーに聞く。

- 版の書式は `メジャー.マイナー.パッチ-beta`。比較ロジックは `AppVersion.CompareSemVer`。

---

## 10. 現在の状態（2026-12-23）

- 最新リリース: **1.5.1-beta**（2026-12-18 公開）。
- `main` は `origin/main` より 1 コミット先行（`.cursor/rules/no-computer-use.mdc` の追加。未プッシュ）。
- 直近の開発の中心は **F3 Interactive Music Checker** のエディタ仕様への寄せ込み（レーン Vol.、フェード、ノーマライズ／ミックスダウン、マーカー表示、フォーカス制御）と、プレイヤーモードのプレイリスト／このPC まわり。
- 未着手: Mac 版（`docs/mac/README.md` の「次にやること」参照）、テスト全件実行時の WPF テスト不安定（第 3 章）。

最近の流れを知るには `git log --oneline -50` を見るのが早い。コミットメッセージが日本語で具体的なので、変更の意図がそのまま読める。

---

## 11. ハマりどころ

- **ビルドが「ファイルがロックされている」で失敗する:** アプリ（またはデバッガ付きの `.NET Host`）が動いている。`.vscode/build-debug.ps1` を使えば止めてからビルドする。ユーザーが確認中のアプリを勝手に止めてよいかは状況次第なので、迷ったら聞く。
- **`testdata/` は本体プロジェクトのコンパイル対象外**（`DefaultItemExcludes`）。テストを足しても本体のビルドには影響しない。`tools/`、`native/`、`artifacts/` も同様。
- **ショートカットは `MainWindow.Shortcuts.cs` の `PreviewKeyDown` 系で一括処理**している。Alt・テンキー・メディアキーの特殊処理もここにある。キーを足すときは既存の割り当てと衝突しないか、F3 で拒否すべきか（`EditorModeCapabilities.BlocksLayerMusicShortcut`）を確認する。
- **デバッガ付きだと一部 VST3 が読めない**（`Vst3DebuggerLoadGuard`）。不具合報告が「VST が読めない」なら、まずデバッガの有無を疑う。
- **AIFF は上書き保存できない**（Wave で保存し直す仕様）。M4A はプレイヤー専用。動画/PDF はエディタで開かない。
- **MP3 書き出し**は 3ch 以上なら今のスピーカー配置で聴いている 2ch 畳みを書く。マーカーは MP3 に書かない。
- `artifacts/` や `publish/` に過去版の成果物が残っている。同じ版で作り直すときは古い zip を消してから作る。
