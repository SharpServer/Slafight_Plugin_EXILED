# Filmmaker アニメーション作成・演出ガイド（コマンド完結版）

RemoteAdmin (RA) の `slc cs`（または `slc cutscene`）コマンドだけで、**カメラ録画・場面切り替え（カット連結）・待機ロビー映像の差し替え・ダミー召喚・ダミーへの演技/アクション再生**まで一通り完結できます。

> 保存されたアニメーション JSON の配置先:
> `Configs/Slafight_Plugin_Exiled/animations/<名前>.json`

---

## 1. コマンド早見表

| 目的 | コマンド |
| --- | --- |
| 自分の動き・視点・操作を録画開始 | `slc cs rec <名前> [間隔秒]` |
| ダミーの動きとアクションを録画開始 | `slc cs rec <名前> [間隔秒] <ダミーID>` |
| 録画を保存 / 破棄 | `slc cs save` / `slc cs cancel` |
| バニラ Filmmaker タイムラインから保存 | `slc cs filmmaker <名前>` |
| **複数シーンをカット切り替えで連結** | `slc cs concat <出力名> <シーン1> <シーン2> [...]` |
| **WaitingForPlayers 待機映像を切替（再起動後も維持）** | `slc cs lobby <名前>`（引数なしで現在値確認） |
| **アニメーション用ダミーを召喚** | `slc cs dummy spawn <名前> <RoleTypeId> [ItemType...]` |
| **ダミーの一覧表示 / 削除** | `slc cs dummy list` / `slc cs dummy remove <ID\|all>` |
| **ダミーで使えるアクション一覧を検索** | `slc cs actions <ダミーID> [絞込文字]` |
| **ダミーにアクションを 1 回実行させる** | `slc cs do <ダミーID> <Module/Action>` |
| **ダミーに録画クリップを演じさせる** | `slc cs act <クリップ名> <ダミーID> [rel] [loop] [速度]` |
| 自分だけで通しプレビュー / 全員へ再生 | `slc cs preview <名前> [速度]` / `slc cs play <名前> [対象\|all] [速度]` |
| 軌道だけ確認（役職切替・小道具なし） | `slc cs path <名前> [対象]` |
| 再生中の演出・動きを全停止 | `slc cs stop` |
| 保存済み・コード定義クリップ一覧 / 詳細 | `slc cs list [絞込]` / `slc cs info <名前>` |

---

## 2. カメラワークを録画する

### 方法 A: 自分の視点で飛んで録画する（最も手軽）
1. 自分に Noclip を付けて、撮りたいスタート地点へ移動します。
2. 録画を開始します（間隔は省略で `0.04` 秒 = 25fps 相当）:
   ```text
   slc cs rec Scene_GateA
   ```
3. 滑らかにカメラを動かして撮影します。
4. 撮り終えたら保存します:
   ```text
   slc cs save
   ```
   やり直す場合は `slc cs cancel` で破棄できます。
5. 確認します:
   ```text
   slc cs path Scene_GateA
   ```

### 方法 B: バニラ Filmmaker モードから書き出す（精密なキーフレーム向け）
1. RA で自分を `Filmmaker` にしてタイムラインにキーフレームを打ちます（場面を瞬間切替したいキーは **Hold** 設定）。
2. 保存コマンドを実行します:
   ```text
   slc cs filmmaker Scene_Custom
   ```

---

## 3. 場面切り替え（カット繋ぎ）の作り方

複数の場所を**カット切り替え（瞬間移動）**で順番に映したい場合は、シーンごとに別々で録画してから `concat` で 1 本に連結します。

### 手順例: 3 場面が切り替わる待機ロビー映像を作る
```text
# 1. 各シーンを別々に録画・保存する
slc cs rec Lobby_Cut1
  ... (地上ゲートA付近を撮影) ...
slc cs save

slc cs rec Lobby_Cut2
  ... (中層HCZを撮影) ...
slc cs save

slc cs rec Lobby_Cut3
  ... (下層LCZを撮影) ...
slc cs save

# 2. カット切り替えで 1 本に連結する
slc cs concat Lobby_Main Lobby_Cut1 Lobby_Cut2 Lobby_Cut3

# 3. プレビュー確認
slc cs path Lobby_Main

# 4. WaitingForPlayers のループ待機映像として設定する（自動保存され次回起動後も有効）
slc cs lobby Lobby_Main
```

- `concat` は各シーンのつなぎ目を自動的に `Hold`（瞬間カット）で繋ぐため、部屋から部屋へ壁をすり抜けて移動せず、映像編集のカット割りのようにパッと切り替わります。
- WaitingForPlayers はループ再生されるため、最後のカットが終わると自動的に最初のカットへ戻ります。
- デフォルトのコード定義アニメーションに戻したい場合は以下を実行します:
  ```text
  slc cs lobby WaitingLobbyAnimation
  ```

---

## 4. アニメーション用ダミーの沸かせ方

コマンドだけで自分の現在地・向いている方向へ無敵状態のダミーを召喚できます（ラウンド終了時に自動で片付きます）。

```text
# 基本形: slc cs dummy spawn <表示名> <役職> [持たせるアイテム...]
slc cs dummy spawn Guard01 FacilityGuard GunFSP9 Flashlight
slc cs dummy spawn Doctor Scp049
slc cs dummy spawn ClassD01 ClassD KeycardJanitor
```

- 召喚すると返答に **ダミーの ID** が表示されます（例: `ID: 14`）。
- 既存のダミー一覧を確認したいとき:
  ```text
  slc cs dummy list
  ```
- 片付けたいとき:
  ```text
  slc cs dummy remove 14
  slc cs dummy remove all
  ```

---

## 5. ダミーにアクションをさせる方法

ダミーへのアクションは **単発実行** と **録画してタイミング再生** の 2 通りの方法があります。

### 5-1. 単発でアクションをテストする（`actions` / `do`）
1. まずそのダミー（役職や所持品）で使えるアクション一覧を調べます（第 2 引数で部分一致フィルタ可能）:
   ```text
   slc cs actions 14
   slc cs actions 14 Shoot
   slc cs actions 14 Reload
   slc cs actions 14 Call
   ```
   出力例:
   ```text
   Firearm/PrimaryAction->Hold
   Firearm/Reload->Click
   Scp049CallAbility/Reload->Click
   ```
2. 一覧に出たパスをそのまま `do` で実行します（`*` ワイルドカードも使用可）:
   ```text
   slc cs do 14 Scp049CallAbility/Reload->Click
   slc cs do 14 Firearm/Reload->Click
   ```

### 5-2. ダミーに一連の動き＋アクションを演じさせる（`rec` → `act`）

#### パターン A: 自分が演じて、ダミーにコピーさせる（歩行・射撃・ジャンプ・持ち替え向き）
自分が録画対象の場合、移動・視点・しゃがみ姿勢に加えて **ジャンプ・射撃・リロード・アイテム持ち替え・役職・所持品** が自動でクリップに記録されます。

```text
# 1. 自分が演じたい役職・アイテムを持って録画する
slc cs rec GuardPatrol
  ... (歩く・銃を構えて撃つ・リロードする等) ...
slc cs save

# 2. 役者ダミーを召喚する
slc cs dummy spawn Guard01 FacilityGuard

# 3. ダミーに録画した演技を再生させる（所持品もクリップから自動支給される）
#    rel  = ダミーの現在地・向きを起点に再生（省略時は録画した絶対座標で再生）
#    loop = ずっと繰り返す
slc cs act GuardPatrol 14 loop
slc cs act GuardPatrol 14 rel loop 1.0
```

#### パターン B: ダミー本体を録画しながらアクションを打ち込む（SCP 固有能力など向き）
```text
# 1. SCP ダミーを召喚して録画開始
slc cs dummy spawn Doctor Scp049
slc cs rec DoctorPerform 0.04 14

# 2. 録画中に好きなタイミングでアクションを叩く（RA の Dummy Actions パネル操作でも可）
slc cs do 14 Scp049CallAbility/Reload->Click

# 3. 録画を保存
slc cs save

# 4. 再生する（タイミング通りにアクションが自動発火します）
slc cs act DoctorPerform 14 loop
```

---

## 6. よくあるトラブルとコツ

- **ダミーが動かない / `act` が失敗する**
  - `slc cs dummy spawn` 直後は役職反映まで約 0.6 秒かかります。1 秒待ってから `act` / `do` を実行してください。
- **クリップに何が記録されているか確認したい**
  - `slc cs info <名前>` で長さ・キーフレーム数・役者役職・所持品・アクション数を確認できます。
- **全部まとめて止めたい**
  - `slc cs stop` で再生中のカットシーン・カメラ・ダミー演技を一括停止できます。
- **C# で高度な照明演出や合図（`Cue`）付きカットシーンを組みたい場合**
  - [Scp049IntroAnimation.cs](/mnt/hdd/Developments/Slafight_Plugin_EXILED/Slafight_Plugin_EXILED/Animations/SCPs/Scp049IntroAnimation.cs) と [FilmmakerCutscene.Props.cs](/mnt/hdd/Developments/Slafight_Plugin_EXILED/Slafight_Plugin_EXILED/API/Features/FilmmakerAnimations/FilmmakerCutscene.Props.cs) を参考にしてください（`SpawnDummy` / `SpawnActor` / `DummyAction` / `SpawnLight` / `SetRoomLights` などが利用できます）。
