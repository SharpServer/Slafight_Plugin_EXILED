---
title: SCP:SL 14.2.7 の再ビルドと 15.0 への移行
description: 4 プラグインの参照分離、配置確認、移行と切り戻し。
permalink: /internal/scpsl-build-and-migration/
---

# SCP:SL 14.2.7 の再ビルドと 15.0 への移行

**7777 が 14.2.7 の間は 14 用を配布する。** Slafight と ProjectMER は通常のビルドで同じサーバーのプラグインフォルダーへ自動コピーする。15 用の試作は下記の隔離ビルドで行う。

2026-12-13 の障害では、14.2.7 のサーバーで LabAPI が `ProjectMER.dll` のロードに失敗し、続いて Slafight のコマンド登録とイベント初期化が失敗した。最初のエラーは `Missing dependencies: Northwood.SCPSL`。配置済み ProjectMER の SHA-256 が 15 用参照ミラーと一致した。14 用に戻す際は、最新機能が入っているかも別途確認する。

## どのソースを使うか

以下は 2026-12-13 時点のローカル構成。15 列はベータ対応時点の候補。正式版の要件は配布されたサーバー本体と各プロジェクトで再確認する。

| 対象 | 14.2.7 | 15.0 候補 |
| --- | --- | --- |
| Slafight | `ScpSlVersion=14`、`SCPSL_14` | `ScpSlVersion=15`、`SCPSL_15` |
| Slafight の EXILED | NuGet 9.15.3、起動時最低 9.15.2 | ローカル参照、起動時最低 10.0.0 |
| ゲーム・LabAPI | `Assembly-CSharp`、LabAPI 1.1.7 | `Northwood.SCPSL`、LabAPI 1.2.0 |
| 参照ミラー | `SL_References-14.2.7` | `SL_References` |
| ProjectMER | `ProjectMER/ProjectMER-14.2.7`、EXILED 9.14.2 | `ProjectMER/ProjectMER`、EXILED 10 系 |
| HintServiceMeow | 移行前の `34acb22` | `479a116` 以降の対応版 |
| SNAPI | 移行前の `2b4dfca` | `3c78bb6` 以降の対応版 |

- Slafight の選択順は MSBuild の `ScpSlVersion`、ルートの `.scpsl-version`（Git 管理外）、既定値 14。`15` と `15.0` だけが 15 扱い。この設定は他のリポジトリには伝わらない。
- 参照先は別指定。特に 14 用 ProjectMER も自動探索では `SL_References` を選び得る。`-p:SLRefs` で固定する。Slafight は `-p:SL_References`。15 用 HSM は `ExiledMasterOutput` で隣の EXILED 出力による上書きも防ぐ。
- 各リポジトリで `git status -sb`、`git log -1 --oneline`、`git worktree list` を確認する。未追跡ファイルも含む作業ツリーを使う。特に ProjectMER のコミット番号だけでは今回の機能を再現できない。

## 4 件を隔離してフルビルドする

Linux / Bash で Slafight ルートから実行する。配置が異なる場合は冒頭のパスを調整する。下の 2 ブロックを同じシェルで順番に実行する。15 の検証時だけ `v=15` に変える。参照ミラーのコピーと空の配置先を使い、実サーバーへのコピーは検証後に行う。

```bash
set -euo pipefail
v=14
root=$(realpath ..)
stage=$(mktemp -d)
refs="$stage/refs"
app="$stage/app"
ex="$app/EXILED/Plugins/7777"
lab="$app/SCP Secret Laboratory/LabAPI/plugins/7777"
echo "Build directory: $stage"
mkdir -p "$refs" "$ex" "$lab"
case "$v" in
  14)
    mer="$root/ProjectMER/ProjectMER-14.2.7"
    cp -aL "$root/SL_References-14.2.7/." "$refs/"
    hsm="$stage/HintServiceMeow"
    snapi="$stage/SNAPI"
    mkdir "$hsm" "$snapi"
    git -C "$root/HintServiceMeow" archive 34acb22 | tar -xC "$hsm"
    git -C "$root/SNAPI" archive 2b4dfca | tar -xC "$snapi"
    cp "$refs"/{Assembly-CSharp-firstpass,Mirror,UnityEngine.CoreModule,netstandard}.dll "$hsm/Dependencies/"
    ;;
  15)
    mer="$root/ProjectMER/ProjectMER"
    cp -aL "$root/SL_References/." "$refs/"
    hsm="$root/HintServiceMeow"
    snapi="$root/SNAPI"
    test -f "$refs/Northwood.SCPSL-Publicized.dll"
    ;;
  *) exit 1 ;;
esac
export EXILED_REFERENCES="$refs"
hsmRelease="$hsm/HintServiceMeow.sln"
if [[ "$v" == 15 ]]; then hsmRelease="$hsm/HintServiceMeow/HintServiceMeow.csproj"; fi
dotnet build "$hsmRelease" -c Release --no-incremental -p:SLRefs="$refs" -p:ExiledMasterOutput="$refs"
dotnet build "$hsm/HintServiceMeow/HintServiceMeow.csproj" -c Exiled --no-incremental -p:SLRefs="$refs" -p:ExiledMasterOutput="$refs"
cp "$hsm/bin/Exiled/HintServiceMeow-Exiled.dll" "$refs/"
dotnet build "$snapi/SNAPI/SNAPI.csproj" -c HSM --no-incremental -p:SLRefs="$refs"
cp "$snapi/bin/net48/SNAPI-HSM.dll" "$refs/"
cp "$refs"/{HintServiceMeow-Exiled,SNAPI-HSM}.dll "$ex/"
dotnet build "$mer/ProjectMER.csproj" -c Release --no-incremental -p:SLRefs="$refs" -p:LabApiAppDataDir="$app"
dotnet build ./Slafight_Plugin_EXILED.sln -c Release --no-incremental -p:ScpSlVersion="$v" -p:SL_References="$refs" -p:ExiledAppDataDir="$app"
```

14 用の HSM と SNAPI は固定コミットを展開する。以後 14 専用の修正が入ったら、その作業ツリーまたは更新した固定コミットを使う。Slafight の `bin/Release` と `obj` は両世代で共有するので、同時ビルドを避け、配布には今回の `$app` を使う。

```bash
cmp "$hsm/bin/Exiled/HintServiceMeow-Exiled.dll" "$ex/HintServiceMeow-Exiled.dll"
cmp "$snapi/bin/net48/SNAPI-HSM.dll" "$ex/SNAPI-HSM.dll"
cmp "$mer/bin/Release/net4.8/ProjectMER.dll" "$lab/ProjectMER.dll"
cmp "$refs/ProjectMER.dll" "$lab/ProjectMER.dll"
cmp Slafight_Plugin_EXILED/bin/Release/Slafight_Plugin_EXILED.dll "$ex/Slafight_Plugin_EXILED.dll"
for dll in "$ex"/*.dll "$lab/ProjectMER.dll"; do
  sha256sum "$dll"
  monodis --assemblyref "$dll" | grep -B1 -E 'Name=(Assembly-CSharp|Northwood.SCPSL|Exiled.API|LabApi|0Harmony)$'
done
```

14 用で `Northwood.SCPSL` や EXILED 10 が出たら配布を止め、参照元と作業ツリーを確認する。15 用も `Assembly-CSharp` を併用するため、その名前だけで世代を判定しない。古い同世代の DLL を見分けるには、例えば `monodis --typedef "$lab/ProjectMER.dll"` で `MapReloadService`、`TeleportLinks`、`SchematicWallPatch` の有無も確認する。

## 15.0 正式版が来たら

1. **復旧用の一式を保存する。** 14 用サーバー本体、ローダー、両プラグインフォルダー、依存 DLL、設定、Maps と Schematics、起動引数を同じ時点で退避する。各リポジトリの HEAD、未コミット差分、未追跡の必要ファイル、配布 DLL の SHA-256 も残す。
2. **正式版の参照を作る。** 15 専用ミラーでゲーム本体、Publicized 版、LabAPI、EXILED、Mirror、Snake、Harmony の組み合わせを確認する。ベータの参照と正式版の実体が違えば更新する。移動した型や Harmony の対象メソッドは対象 DLL を `ilspycmd` で確認する。
3. **14 側の機能を照合する。** ProjectMER の 14 側で追加した Tool Gun のテレポーター接続・Undo、衝突判定と壁・接地のパッチ、最適化処理を 15 側と比較して移植する。`mer watch` と `mer reload all` は両側にあるため差分を確認する。Slafight は `SCPSL_14` / `SCPSL_15` の分岐、Studio、Waypoint、内部 NPC のパッチを点検する。
4. **隔離ビルド後、テストサーバーで起動する。** 15 用 HSM の現状ではサンプルの `HintServiceExample` に `Northwood.SCPSL` の参照がなく、ソリューション全体が CS0012 になる。上の 15 用手順では配布対象の HSM 本体を Release と Exiled でビルドする。正式移行時にはサンプルの参照も直してソリューション全体を再確認する。
5. **実機で確認する。** 起動時の LabAPI と EXILED のバージョン、4 件のロード、コマンド登録、Harmony 適用を確認する。実クライアントで HUD と単発ヒント、Snake、ロビー演出、マップ生成と衝突、再読込を試す。ラウンド再開後も重複登録や例外がないことを確認する。
6. **切り替える。** 検証した一式を配布し、再起動後に同じ確認を行う。移行が確定したらローカルの `.scpsl-version`、IDE・CI のプロパティ、参照先、README と AGENTS の既定手順を揃える。14 の復旧用一式は残す。

## 配置と切り戻し

配置先の基点は Windows では `%APPDATA%`、Linux では通常 `${XDG_CONFIG_HOME:-$HOME/.config}`。上の `$app` 以下はこの基点と同じ相対配置になる。

| 配布元 | 配置先 |
| --- | --- |
| `$ex` の Slafight、HintServiceMeow-Exiled、SNAPI-HSM | `EXILED/Plugins/7777/` |
| `$app/EXILED/Plugins/dependencies` の生成物 | `EXILED/Plugins/dependencies/` |
| `$lab/ProjectMER.dll` | `SCP Secret Laboratory/LabAPI/plugins/7777/` |

- サーバーを停止して対象ファイルを更新する。既存の音声依存やローダーが提供する Harmony も別途照合する。`$app` は今回の生成物だけを含む。既存フォルダーを丸ごと置換しない。
- 開発用には HSM、SNAPI、ProjectMER の 3 DLL を対応世代の参照ミラーにも反映する。参照ミラー全体をサーバーへコピーしない。
- 配置先の SHA-256 を生成物と比較してからプロセスを再起動する。`mer reload all` はマップ専用。VPS では VPS 上のハッシュと新しい `SCP Secret Laboratory/LocalAdminLogs/7777/` のログで判断する。
- ロード失敗、パッチ失敗、マップや HUD の重大な不具合があれば停止し、15 専用の追加ファイルを退避する。保存した 14 の本体、ローダー、プラグイン、依存、設定、マップ、起動引数をセットで復元する。開発環境の選択も 14 に戻し、ハッシュ、再起動ログ、ラウンド再開を再確認する。
