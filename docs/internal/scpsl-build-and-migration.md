---
title: SCP:SL 15.0 のビルド・配置構成
description: SCP:SL 15.0 (Public Beta) 単一系統における 4 プラグインのビルド順、参照ミラー、配置確認、および 14.2.7 退避先。
permalink: /internal/scpsl-build-and-migration/
---

# SCP:SL 15.0 のビルド・配置構成

2026-12-14 に SCP:SL `15.0` Public Beta（Steam build `27344072`）・LabAPI `2.0.0`・公式 EXILED `10.0.0-beta1`（NuGet `ExMod.Exiled` `10.0.0-beta1` / Harmony `2.4.3`）へ完全移行した。以後は 15.0 単一系統で開発・運用する。現在の対象は build `27538155`（2026-12-22 更新）。

## 現在の構成（SCP:SL 15.0 単一系統）

| 対象 | リポジトリ / ブランチ | 参照・依存 |
| --- | --- | --- |
| サーバー本体 | `/home/slaviaaa2/scpsl-server-15.0` | SCP:SL `15.0.0` Public Beta（Steam `-beta public-beta`, build `27538155`） |
| 起動・更新スクリプト | `/home/slaviaaa2/scpsl-server/{start-server.sh,update-server.sh}` | 15.0 本体ディレクトリを直接起動・更新（`public-beta` 既定） |
| ゲーム・LabAPI・EXILED | 公式リリース `v10.0.0-beta1` + サーバー Managed | `Northwood.SCPSL`、`LabApi 2.0.0`、`Exiled.API 10.0.0`、`0Harmony 2.4.3` |
| 参照ミラー | `SL_References` (`master`) | 15.0 Managed DLL、`Northwood.SCPSL-Publicized.dll`、公式 EXILED 10.0.0-beta1、HSM/SNAPI/ProjectMER |
| Slafight | `Slafight_Plugin_EXILED` | `build/Slafight.Common.props` で `ExMod.Exiled 10.0.0-beta1` / `Lib.Harmony 2.4.3` を単一参照（`ScpSlVersion` 分岐なし） |
| ProjectMER | `ProjectMER/ProjectMER` (`master`) | `scpsl-14.2.7` の Tool Gun・衝突/落下修正・`mer watch/reload` をマージ済み、LabAPI `2.0.0` 対応 |
| HintServiceMeow | `HintServiceMeow` (`main`) | `SL_References` 経由で公式 EXILED 10.0.0-beta1 参照（ローカル EXILED フォーク上書きは撤去済み） |
| SNAPI | `SNAPI` (`master`) | `SL_References` 経由で `SNAPI-HSM.dll` をビルド |

- 以前のローカルビルド EXILED フォーク（`/mnt/hdd/Developments/EXILED`）はランタイム・ビルド参照の双方から退役済み。
- `Slafight_Plugin_EXILED` の `build/Slafight.Common.props` / `.targets` から 14.2.7 分岐と `.scpsl-version` 切り替えは撤去済み。

## 4 プラグインのビルド順と配置

Linux / Bash でのフル再ビルド手順（`SL_References` を隣接ディレクトリに置いた前提）:

```bash
set -euo pipefail
root=$(realpath ..)
refs="$root/SL_References"
app="${XDG_CONFIG_HOME:-$HOME/.config}"
ex="$app/EXILED/Plugins/7777"
lab="$app/SCP Secret Laboratory/LabAPI/plugins/7777"

# 1. HintServiceMeow (Release + Exiled)
dotnet build "$root/HintServiceMeow/HintServiceMeow.sln" -c Release --no-incremental -p:SLRefs="$refs"
dotnet build "$root/HintServiceMeow/HintServiceMeow/HintServiceMeow.csproj" -c Exiled --no-incremental -p:SLRefs="$refs"
cp -f "$root/HintServiceMeow/bin/Exiled/HintServiceMeow-Exiled.dll" "$refs/"
cp -f "$root/HintServiceMeow/bin/Exiled/HintServiceMeow-Exiled.dll" "$ex/"

# 2. SNAPI (HSM)
dotnet build "$root/SNAPI/SNAPI/SNAPI.csproj" -c HSM --no-incremental -p:SLRefs="$refs"
cp -f "$root/SNAPI/bin/net48/SNAPI-HSM.dll" "$refs/"
cp -f "$root/SNAPI/bin/net48/SNAPI-HSM.dll" "$ex/"

# 3. ProjectMER (Release — 自動で SL_References と LabAPI/plugins/7777 へ配置)
dotnet build "$root/ProjectMER/ProjectMER/ProjectMER.csproj" -c Release --no-incremental -p:SLRefs="$refs"

# 4. Slafight (Release — 自動で EXILED/Plugins/7777 と dependencies へ配置)
dotnet build ./Slafight_Plugin_EXILED.sln -c Release --no-incremental -p:SL_References="$refs"
```

隔離検証したい場合は `-p:LabApiAppDataDir="$stage"` / `-p:ExiledAppDataDir="$stage"` で出力先を分離できる。

### 配置後の検証

```bash
app="${XDG_CONFIG_HOME:-$HOME/.config}"
for dll in \
  "$app/EXILED/Plugins/7777/HintServiceMeow-Exiled.dll" \
  "$app/EXILED/Plugins/7777/SNAPI-HSM.dll" \
  "$app/EXILED/Plugins/7777/Slafight_Plugin_EXILED.dll" \
  "$app/SCP Secret Laboratory/LabAPI/plugins/7777/ProjectMER.dll"; do
  sha256sum "$dll"
  monodis --assemblyref "$dll" | grep -B1 -E 'Name=(Northwood.SCPSL|Exiled.API|LabApi|0Harmony)$'
done
```

4 DLL すべてが `Northwood.SCPSL`、`Exiled.API` (`10.0.0.0`)、`LabApi` (`2.0.0.0`)、`0Harmony` (`2.4.3.0`) を参照していることを確認する。

## ランタイム配置先（ポート 7777）

配置先の基点は Windows では `%APPDATA%`、Linux では `${XDG_CONFIG_HOME:-$HOME/.config}`。

| 対象 | 配置先 |
| --- | --- |
| `Exiled.Loader.dll` | `SCP Secret Laboratory/LabAPI/plugins/global/` |
| `Exiled.API.dll`, `0Harmony.dll`, `Mono.Posix.dll`, `SemanticVersioning.dll` | `SCP Secret Laboratory/LabAPI/dependencies/global/` |
| `ProjectMER.dll` | `SCP Secret Laboratory/LabAPI/plugins/7777/` |
| `Exiled.{CreditTags,CustomItems,CustomRoles,Events,Permissions}.dll` | `EXILED/Plugins/` |
| `0Harmony.dll`, `System.ComponentModel.DataAnnotations.dll` + Slafight 依存 DLL | `EXILED/Plugins/dependencies/` |
| `HintServiceMeow-Exiled.dll`, `SNAPI-HSM.dll`, `Slafight_Plugin_EXILED.dll` | `EXILED/Plugins/7777/` |

## サーバー更新・参照更新

1. `/home/slaviaaa2/scpsl-server/update-server.sh`（既定 `public-beta`）で 15.0 サーバー本体を更新する。
2. `/home/slaviaaa2/scpsl-server-15.0/SCPSL_Data/Managed/*.dll` を `SL_References` へ反映し、`Northwood.SCPSL-Publicized.dll` を新しい `Northwood.SCPSL.dll` から `BepInEx.AssemblyPublicizer` 0.4.3（既定オプション）で作り直す。`ExMod.Exiled` 同梱の Publicized は EXILED リリース時点のビルドで古いため使わない（`build/Slafight.Common.targets` が `SL_References` 側へ差し替える）。`Exiled.*` と `0Harmony.dll` は、EXILED の新リリースが出たときだけ揃える。
3. 上記ビルド順で 4 プラグインを再ビルドし、SHA-256 と起動ログ（`SCP Secret Laboratory/LocalAdminLogs/7777/`）を確認する。

### build `27538155` で確認した非互換

- `WaveManager.OnWaveAnimation` は `OnWaveAnimationStart` に改名された。
- `HelicopterSequenceAnimator.ServerSetArriving` は `(targetState, force)` になった。`HelicopterSequenceSpawner.ServerRegisterSpawnedPlayer` は、ロープが出る前（到着から 12 秒まで）の登録を無視する。
- `RoomName` の途中に `Hcz953` が追加され、`SzGateA` 以降の値が 1 ずつずれた。地上の子部屋のアセットは旧値のままなので、地上の部屋の判定に `RoomName.Sz*`（`SzExterior` 以外）を使わない。
- EXILED `10.0.0-beta1` は `HCZ_953` を知らず、`RoomType.Unknown` になる。
- 起動時に EXILED の `FixDecontaminationSpam` が 1 件だけパッチに失敗する。同じ修正が本体に入ったため影響はない。

## 14.2.7 退避先（削除禁止）

14.2.7 環境は通常運用から外したが、万一の参照・復旧用に以下をそのまま残している。

- サーバー本体: `/home/slaviaaa2/scpsl-server-14.2.7`
- ランタイムプロファイル（14.2.7 DLL 一式 + 旧 `switch-scpsl.sh.legacy`）: `/home/slaviaaa2/scpsl-server-profiles/14.2.7`
- 移行直前の 15.0 プロファイル退避: `/home/slaviaaa2/scpsl-server-profiles/15.0.bak-20261214`
- 参照ミラー（14.2.7 ワークツリー / ブランチ `scpsl-14.2.7`）: `/mnt/hdd/Developments/SL_References-14.2.7`
- ProjectMER（14.2.7 ワークツリー / ブランチ `scpsl-14.2.7`）: `/mnt/hdd/Developments/ProjectMER/ProjectMER-14.2.7`
