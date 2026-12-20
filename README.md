# YMM4 Launcher

[English](README.en.md)

複数のYMM4（ゆっくりMovieMaker4）をまとめて管理するWindows向けのデスクトップアプリです。YMM4の登録と起動、プラグインの検索・インストール・更新、環境の書き出しと復元ができます。

このアプリはYMM4の非公式ツールです。YMM4の作者とは関係ありません。YMM4やプラグインの不具合は、このリポジトリではなく各作者に問い合わせてください。

## できること

- **YMM4の管理**: 複数のYMM4を登録し、名前とメモを付けて起動する。フォルダを探して見つけたものを登録する。今あるYMM4を別の場所にコピーして登録する
- **YMM4のインストール**: [YMM4のGitHubのリリース](https://github.com/manju-summoner/YukkuriMovieMaker4/releases)からバージョンを選び、ダウンロードして登録する（通常版とLite版）
- **プラグインの検索とインストール**: GitHubで公開されているプラグインの一覧から探して入れる。入れ先は複数選べる。ファイルはSHA-256で照合する。GitHubのURLやファイルを指定して入れることもできる
- **今あるプラグインの取り込み**: 手で入れたプラグインを、出どころを指定して管理下に置く
- **更新**: 個別・一括で更新する。起動時に確認し、設定すれば自動で入れる。バージョンを固定する。前の版に戻す。起動中のYMM4には入れない。対応バージョンから外れるときは確認する
- **有効と無効**: プラグインを消さずに読み込ませないようにする
- **環境の書き出しと復元**: `user` フォルダの中身とプラグインの一覧を `.ymm4env` ファイルにまとめ、別のYMM4に戻す。GitHubのプラグインは中身を入れずに、復元するときに取り直す

## 動作環境

- Windows 10 1809 以降、または Windows 11（x64 / ARM64）
- .NET や Windows App SDK を別に入れる必要はありません

## インストール

[リリース](https://github.com/CreamDevelopers/ymm4-launcher/releases)から次のどちらかを取得します。

- `YMM4Launcher-<バージョン>-x64-setup.exe`: インストーラー。管理者権限がなくても入れられます
- `YMM4Launcher-<バージョン>-x64.zip`: 展開して `YMM4Launcher.exe` を起動します。好きな場所に置けます

ARM64のPCでは `arm64` の付いたファイルを使ってください。各ファイルのSHA-256は `SHA256SUMS-*.txt` にあります。

## 使い方

1. 「ファイル」→「YMM4を登録...」で、`YukkuriMovieMaker.exe` のあるフォルダを選びます。YMM4がまだないときは「YMM4をダウンロードしてインストール...」を選びます
2. 左の一覧でYMM4を選び、「プラグインを探す」タブでプラグインを探して入れます
3. 「プラグイン」タブで、入れたプラグインの更新・無効化・固定・前の版に戻すができます
4. 環境を移すときは「ファイル」→「環境を書き出す...」で `.ymm4env` を作り、移す先で「環境を復元...」を選びます

### 環境の書き出しについて

- `user\setting` には、YMM4に入力したAPIキーなどが暗号化されて入っていることがあります。書き出したファイルを人に渡すときは、`setting` を外してください
- 有料のプラグインや再配布できないプラグインを含めて、人に渡さないでください
- 復元で上書きされるファイルは、先に `<YMM4>\.ymm4launcher-restore-backup\` へ退避します

## プラグインの置き場所

プラグインは `<YMM4>\user\plugin\<ID>\` に入れ、入れた記録を `<YMM4>\user\plugin\.ymm4launcher.json` に書きます。更新前の版は `.ymm4launcher-backup`、無効にしたものは `.ymm4launcher-disabled` に移します。

## 設定とデータ

「ツール」→「設定...」で、更新の確認、プレリリースを含めるか、テーマ、プラグイン一覧のURL、GitHubのアクセストークンを変えられます。

起動時にGitHubのリリースを見て、YMM4 Launcherの新しい版があれば画面の右上に知らせます。「ヘルプ」→「YMM4 Launcherの更新を確認」でも確認できます。

- 設定と登録したYMM4の一覧: `%LOCALAPPDATA%\YMM4Launcher`
- ログ: `%LOCALAPPDATA%\YMM4Launcher\logs`
- GitHubのアクセストークン: Windowsの資格情報マネージャー（設定ファイルには書きません）

GitHubのAPIは、トークンなしだと1時間に60回までです。足りないときは、権限を何も付けないトークンを作って設定に入れてください。

アンインストールしても `%LOCALAPPDATA%\YMM4Launcher` は残ります。YMM4本体とプラグインには触れません。

## プラグイン一覧

一覧はGitHub Actionsで6時間ごとに作り直し、GitHub Pagesで公開しています（`https://creamdevelopers.github.io/ymm4-launcher/index.json`）。元になるのはYMM4のプラグインポータルの一覧（`https://manjubox.net/ymm4plugins.yml`）で、GitHubのリリースにファイルがあるものだけを載せています。

一覧の誤りは `index/overrides.yml` を直すプルリクエストか、Issueで知らせてください。

## ビルド

必要なもの: .NET SDK 10（`global.json` のバージョン）、Windows

```powershell
dotnet build YMM4Launcher.slnx -p:Platform=x64
```

```powershell
dotnet test --project tests/YMM4Launcher.Core.Tests
```

```powershell
dotnet test --project tests/IndexBuilder.Tests
```

配布用のファイルを作るとき:

```powershell
dotnet publish src/YMM4Launcher/YMM4Launcher.csproj -c Release -r win-x64 -p:Platform=x64 -o publish/x64
```

インストーラーは [Inno Setup 6](https://jrsoftware.org/isinfo.php) で作ります。

```powershell
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" /DAppVersion=0.1.0 /DSourceDir=$PWD\publish\x64 /DArch=x64 installer\YMM4Launcher.iss
```

`v` で始まるタグをプッシュすると、`.github/workflows/release.yml` がx64とARM64のzipとインストーラーを作り、リリースを作ります。

### 構成

| フォルダ | 中身 |
| --- | --- |
| `src/YMM4Launcher` | WinUI 3 のアプリ |
| `src/YMM4Launcher.Core` | 画面に依存しない処理（インスタンス、プラグイン、更新、環境） |
| `src/IndexBuilder` | プラグイン一覧を作るコンソールアプリ |
| `tests` | xUnit のテスト |
| `installer` | Inno Setup のスクリプト |
| `index` | プラグイン一覧の手直し（`overrides.yml`） |

## ライセンス

[MIT](LICENSE)。アイコンに [Material Symbols](https://fonts.google.com/icons)（Apache License 2.0）を使っています。
