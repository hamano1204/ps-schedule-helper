# ソフトウェア設計書：PsScheduleHelper

## 1. プロジェクト概要

### 1.1 目的
`PsScheduleHelper` は、WindowsのタスクスケジューラへのPowerShellスクリプト（`.ps1`）登録および管理プロセスを簡略化・自動化するWPFデスクトップアプリケーションです。
特に、以下の課題を解決することを主目的として設計されています。
* ユーザーアカウント制御 (UAC) 回避を伴う管理者権限でのバックグラウンドタスク実行設定の簡略化。
* PowerShellの引数エスケープ処理や、実行時カレントディレクトリ問題（デフォルトで `System32` になる挙動）の解消。
* タスク実行結果および標準出力・エラー出力ログの一元管理。

### 1.2 動作環境
* **OS**: Windows 10 / 11
* **プラットフォーム**: .NET 8.0 (WPF)
* **特権要件**: 管理者権限での実行（タスクスケジューラAPI操作のため `requireAdministrator` が必須）

---

## 2. システムアーキテクチャ

システムは、UIレイヤー（WPF）、データモデル、およびタスクスケジューラAPI制御ロジックの3つで構成されています。

```mermaid
graph TD
    A[WPF View: MainWindow.xaml] <--> B[Code-Behind: MainWindow.xaml.cs]
    B --> C[Manager: TaskSchedulerManager.cs]
    C --> D[(Windows Task Scheduler API)]
    C --> E[Data Model: TaskModel.cs]
    C --> F[Enum: TriggerType.cs]
    E --> B
```

### 2.1 コンポーネント構成

| コンポーネント | ファイルパス | 役割・説明 |
| :--- | :--- | :--- |
| **エントリーポイント / UI定義** | [MainWindow.xaml](file:///c:/Users/haman_9/dev/ps-schedule-helper/MainWindow.xaml) | ダークテーマおよび洗練されたマテリアルデザインを模したUI構造定義。 |
| **UIインタラクション** | [MainWindow.xaml.cs](file:///c:/Users/haman_9/dev/ps-schedule-helper/MainWindow.xaml.cs) | ユーザー入力を検証し、非同期タスク（`Task.Run`）を介してマネージャーを呼び出し、UIの状態を制御する。 |
| **タスク制御マネージャー** | [TaskSchedulerManager.cs](file:///c:/Users/haman_9/dev/ps-schedule-helper/TaskSchedulerManager.cs) | `Microsoft.Win32.TaskScheduler` ライブラリを使用し、タスクの取得・登録・実行・削除を制御。ACL（アクセス制御リスト）設定ロジックも含む。 |
| **データモデル** | [TaskModel.cs](file:///c:/Users/haman_9/dev/ps-schedule-helper/TaskModel.cs) | UI一覧表示のためのタスク情報を保持するデータ構造体。 |
| **定数・ヘルパー** | [TriggerType.cs](file:///c:/Users/haman_9/dev/ps-schedule-helper/TriggerType.cs) | トリガー設定の種類（即時、ログオン時、毎日、毎週、繰り返し）の定義と日本語表示名マッピング。 |
| **特権マニフェスト** | [app.manifest](file:///c:/Users/haman_9/dev/ps-schedule-helper/app.manifest) | アプリケーション起動時にUAC昇格（管理者権限）を強制するための設定。 |

---

## 3. 詳細設計と主要ロジック

### 3.1 タスク登録とPowerShellパラメータ設計
タスクの登録時、PowerShellスクリプトの実行を安全かつ確実に制御するため、以下のパラメータを組み立てて `ExecAction` に設定します。

#### アクション設定
* **実行ファイル**: `powershell.exe`
* **引数 (Arguments)**:
  ```
  -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "& { & '{EscapedScriptPath}' *> '{EscapedLogPath}' }"
  ```
  * `-NoProfile`: ユーザープロファイル（`Microsoft.PowerShell_profile.ps1`）の読み込みによる遅延や競合を回避。
  * `-NonInteractive`: 対話プロンプト（ユーザー入力を促す画面）の発生を抑制。
  * `-ExecutionPolicy Bypass`: 実行ポリシーを一時的にバイパスし、署名なしスクリプトも実行可能にする。
  * `*> '{EscapedLogPath}'`: PowerShellのすべてのストリーム（成功、エラー、警告、詳細など）を指定のログファイルへリダイレクト。
* **開始フォルダ (WorkingDirectory)**:
  * スクリプトファイルの配置ディレクトリ（`Path.GetDirectoryName(scriptPath)`）を設定。これにより、スクリプト内での相対パス参照が正常に動作するようになります。

### 3.2 ログディレクトリのアクセス権限 (ACL) 制御
バックグラウンドで実行されるタスク（特に一般ユーザー権限やサービス権限で動作するタスク）が、本アプリ共通のログディレクトリへログを正常に書き込めるようにするため、フォルダ作成時に以下のセキュリティ設定（ACL）を施しています。

* **ログ保存先（デフォルト）**: `C:\ProgramData\PsScheduleHelper\Logs`
* **ACL設定内容**:
  * フォルダに対して `SecurityIdentifier(WellKnownSidType.WorldSid, null)`（＝Everyone）を対象とした書き込み・変更権限（`Modify` \| `Synchronize`）を付与。
  * 権限は継承ルール（`ContainerInherit` \| `ObjectInherit`）に基づき、配下に作成されるすべてのログファイルへ自動的に継承される。
  * 万が一、セキュリティポリシーや環境制限によりACL設定に失敗した場合は、一時フォルダ（`TEMP`）配下のディレクトリへ書き込むようフォールバック設計を実装。

### 3.3 引数解析とタスク情報のパース (逆シリアル化)
タスクスケジューラから登録済みタスクを取得する際、本アプリによって登録されたタスクかどうか、また実行対象スクリプトやログファイルがどこであるかを特定するため、`ExecAction` の引数文字列（Arguments）から以下の正規表現パターンを用いて逆解析（パース）を行っています。

1. **コマンド実行引数のパースパターン**
   ```csharp
   [GeneratedRegex(@"&\s*'([^']+)'\s*\*>\s*'([^']+)'", RegexOptions.IgnoreCase)]
   ```
   * シングルクォートで囲まれた「スクリプトパス」と「ログファイルパス」を正確に抽出します。
2. **ファイル直接引数のフォールバックパターン**
   ```csharp
   [GeneratedRegex(@"-File\s+""([^""]+)""", RegexOptions.IgnoreCase)]
   ```
   * コマンド形式ではなく `-File` オプションで登録されている場合の互換性用フォールバック。

---

## 4. UI/UX・デザイン設計

本アプリケーションのUIは、モダンで未来志向の美しいデザインシステムを適用しています。

### 4.1 カラーパレット
* **背景色 (Background)**: 深みのあるダークネイビー (`#0F0F15`)
* **カード背景 (Card Background)**: 立体感を出すための明度の高いネイビー (`#181824`)
* **アクセントカラー (Accent)**: ビブラントなパープル・バイオレットのグラデーション (`#6C63FF` 〜 `#8F43FF`)
* **危険・削除ボタン (Danger)**: 深みのある赤 (`#A02D2D` 〜 `#C0392B`)

### 4.2 インタラクティブアニメーション
* **ボタンホバー**: マウス侵入・退出時に、フェードイン・アウトや背景色のスムーズなトランジション（`DoubleAnimation` / `ColorAnimation` を含む `Storyboard`）を実装。
* **テキストボックス**: フォーカス取得時に、枠線（Border）がアクセントグラデーションカラーへとスムーズに変化。

### 4.3 データグリッドの情報可視化
データグリッドでは、テキスト情報だけでなく視覚的記号（バッジおよびインジケータ）を用いて状態を直感的に表現しています。
* **管理者権限**: 最上位特権（`RunLevel.Highest`）が有効な場合、パープルの枠線バッジを表示（「はい」/「いいえ」）。
* **最終実行結果**:
  * 成功 (0): グリーン (`#2ECC71`) の円形インジケータ。
  * 未実行: グレー (`#7F8C8D`) のインジケータ。
  * エラー: レッド (`#E74C3C`) のインジケータとエラーコード。

---

## 5. セキュリティおよび考慮事項

1. **管理者権限チェックの厳格化**:
   タスクスケジューラへのタスクの登録や削除には管理者権限が必要です。本アプリは `app.manifest` で管理者権限（UAC）を要求し、一般ユーザー権限での起動を防いでいます。
2. **パスワード情報の揮発処理**:
   「特定のユーザーで実行」オプションを使用する際、パスワードは `PasswordBox` から取得されたプレーンテキスト一時変数として扱われます。タスク登録ロジック（`RegisterTask`）が完了した直後に変数は `null` に設定され、メモリ上に不要な認証情報が長時間残らないよう対策されています。
3. **登録フォルダの分離**:
   他のシステムタスクとの干渉や誤削除を防ぐため、本アプリが管理するタスクはすべて `\PsScheduleHelper\` フォルダ内にカプセル化されています。
