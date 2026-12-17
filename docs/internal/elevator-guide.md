---
title: エレベーター作成ガイド
description: 本家のエレベーターを好きな場所で動かす API・MER マーカー・コマンドの使い方。
permalink: /internal/elevator-guide/
---

# エレベーター作成ガイド

本家のかご・扉・音・乗員運搬をそのまま使って、好きな場所どうしを結べます。作り方は 3 通りあり、どれも中身は同じ `CustomElevator` です。

| 作り方 | 向いている場面 |
| --- | --- |
| [コマンド](#1-まず動かしてみるコマンド) | ゲーム内で置いてすぐ試す。`mp save` で残せる |
| [Unity / MER マーカー](#3-unity-で作る) | Schematic に組み込む |
| [C#](#4-c-から使う) | プラグインから動かす、到着時に何かする |

## 覚えること

- **階（Stop）の位置 = 出入口の中心の床**。**向き = かごから廊下へ出る方向**。かごはその後ろ側に現れます。
- 階番号は **1 から**始まります。名前を付ければ名前でも呼べます。
- 同じ名前（`Lift`）の階どうしが 1 台になります。階は 3 つ以上でも構いません。

---

## 1. まず動かしてみる（コマンド）

床を見ながら実行します（権限: `slperm.lift`）。

```text
slc lift test                  … その場に 12m 上がるエレベーターが出る（保存されない）
slc lift test nuke 30          … 核サイロのかごで 30m
slc lift remove test
```

本番用は階を 1 つずつ置きます。

```text
slc lift add main nuke B1      … 見ている床に 1 つ目の階（かごは Nuke、名前は B1）
slc lift add main 1F up=12     … その 12m 真上に 2 つ目
slc lift button main 1F        … 見ている壁に「1F へ行く」ボタン
mp save mymap                  … 保存
```

遠くの 2 地点を結ぶときは、`up=` を付けずに、それぞれの場所で `slc lift add main` を実行するだけです。

| コマンド | 内容 |
| --- | --- |
| `slc lift` / `info <lift>` / `styles` | 一覧 / 詳細 / かごの種類と移動時間 |
| `add <lift> [種類] [階の名前] [Key=Value…]` | 階を追加。`up=` `down=` `forward=` `back=` で直前の階からの距離を指定 |
| `button <lift> [行き先] [Key=Value…]` | ボタンを追加 |
| `prop <種類>` | 動かない置物のかご |
| `set <lift> [階] Key=Value…` | 設定変更。階を省くと 1 台全体 |
| `align <lift>` | 全部の階を 1 階の真上・真下に揃える |
| `call <lift> [階]` / `tp <lift>` | 動かす（ロックも無視） / かごの中へ移動 |
| `lock` / `unlock` / `remove <lift> [階]` | ロック（そのラウンドだけ） / 解除 / 削除 |

置いた階とボタンは普通の MER マーカーなので、`mp position grab`・`mp rotation`・`mp modify`・`mp delete` も使えます。掴んで動かしている間もエレベーターが付いてきます。

---

## 2. かごの種類と動き方

| `Style` | 見た目 | 移動（扉込み） | 既定の外扉 |
| --- | --- | --- | --- |
| `Standard` / `Gates` | LCZ の標準かご | 4 秒（8.1 秒） | 標準 |
| `GateA` | 15.0 の Gate A | 5.5 秒（9.7 秒） | Gate A の両開き |
| `GateB` | 約 8m 四方の貨物台（積み荷あり・屋根なし） | 11.2 秒（13.9 秒） | パネルだけ |
| `Nuke` | 核サイロ | 8 秒（10.1 秒） | パネルだけ |
| `Cargo` | サーバールームの小型貨物 | 4 秒（6.1 秒） | パネルだけ |
| `Scp914` | SCP-914 | 4 秒（7.5 秒） | 標準 |

**移動時間は変えられません。** クライアントの Prefab に固定されていて、サーバーだけ変えると見た目と位置がずれます。遅くしたければ `Nuke` か `GateB` を選びます。

| `Travel` | 動き |
| --- | --- |
| `Auto`（既定） | 真上・真下の階へは途切れず移動。それ以外や、途中に床・壁がある区間は `Shaft` |
| `Shaft` | 本家と同じ。上下に抜けて、途中で到着階側へ移る。2 地点はどこでもよい |
| `Seamless` | 前後（トラム）と斜めも途切れず移動する。両方の階の向きを揃え、かごの前後方向に置くこと。横滑りはできない |

`Shaft` ではかごが出発階から最大 `ShaftHeight`（既定 20m）だけ上下に動きます。

**天井や床には突っ込みません。** 乗っている人がぶつかる手前で止めて到着階側へ切り替えるので、天井の低い部屋どうしもそのまま結べます。途切れず動かしたいのに途中で切り替わるときは、`slc lift info <lift>` に当たっている物の名前と位置が出ます。シャフトの内側は、かごの外形（Unity のオレンジの枠）より広く空けてください。

### 奈落（暗闇の即死）

**かごの中にいる人は奈落で死にません。** 移動中も停車中も同じで、設定は要りません。かごから奈落へ落ちた人は、いつも通り倒されます。

---

## 3. Unity で作る

ヒエラルキーの右クリック → **🛠️ MER Blocks → エレベーター**。

| メニュー | 内容 |
| --- | --- |
| 2階セット（12m） | 階 2 つ。これだけで動く |
| 階 / ボタン / 置物のかご / かごに載せる Schematic | それぞれのマーカー |
| 選択したモデルをボタンにする | 自作モデルに `ElevatorButton` を付ける。操作範囲は自動 |

シーンビューのオレンジの枠がかごの実寸、青い矢印が外へ出る向きです。`ElevatorStop` のインスペクターに「真上に階を追加」「他の階をここの真上・真下に揃える」ボタンがあります。

### マーカーの項目

MER のマーカーとして置くときは `mp create o:ElevatorStop:Lift=main,Style=Nuke` のように書けます。

**`ElevatorStop`** — 階

| 項目 | 内容 |
| --- | --- |
| `Lift` | エレベーターの名前。別の Schematic やマップの階とも繋がる |
| `Local` | 同じ Schematic の中だけで繋ぐ。**同じ Schematic を複数置くなら全部の階で `true`** |
| `Name` / `Order` | 階の名前 / 階番号の固定（0 なら低い順） |
| `Door` | 外扉。`Auto` / `None` / `Standard` / `GateA` / `Panel` |
| `Start` / `Locked` | 最初にかごがいる階 / 止まらない階 |
| `Style` `Travel` `ShaftHeight` `AutoReturn` `AutoCycle` `Permissions` `RequireAll` | 1 台全体の設定。**どれか 1 つの階に書けばよい** |

`AutoReturn` は使われなければ最初の階へ戻るまでの秒数、`AutoCycle` は自動で動き続けるときの停車秒数です。

**`ElevatorButton`** — ボタン。`Lift` と `Target`（`here` = ボタンに一番近い階へ呼ぶ / `next` / 階の名前 / 階番号）。権限・ロック・パスコード・ヒント表示は UDoor のボタンと同じ項目が使えます。`ShowModel=false` で目印の青い板を消します。

**`ElevatorProp`** — 動かない置物。`Style` だけ。

**`ElevatorDecor`** — Schematic をかごに載せて一緒に動かす。どれかの階のかごの中に、完成した見た目の位置で置きます。`SchematicToLoad` に載せる Schematic の名前を書きます。空なら自分が入っている Schematic ごと載りますが、階を含む Schematic は載せられません。

---

## 4. C# から使う

```csharp
CustomElevator lift = CustomElevator.Create("main", ElevatorStyle.Nuke,
    new CustomElevator.Stop(bottomDoorway, 90f, "B1"),
    new CustomElevator.Stop(topDoorway, 90f, "1F"));

lift.Call("1F");        // 名前・番号・"next"。移動中なら予約になる
lift.CallNext();
lift.IsLocked = true;
lift.Attach(schematic.transform);   // かごに載せる
lift.Destroy();
```

| やりたいこと | 書き方 |
| --- | --- |
| 部屋のローカル座標で階を作る | `CustomElevator.Stop.InRoom(room, localPosition, localYaw, "EZ")` |
| 設定を付ける | `CustomElevator.Create("main", new ElevatorSettings { … }, stops)` |
| 探す | `CustomElevator.Get("main")` / `GetAt(position)` / `List` |
| 出発を止める | `lift.Departing += ev => ev.IsAllowed = …` |
| 到着時に何かする | `lift.Arrived += (lift, stop) => …` |
| **マップ側で作ったもの**に処理を付ける | `CustomElevator.Created` で `Id` を見る（編集で作り直されるたびに呼ばれる） |
| 中の人 | `lift.Players` |
| 置物 | `CustomElevator.SpawnProp(style, position, rotation)` |

EXILED / LabAPI の `InteractingElevator` イベントも本家と同じように発生します。動く見本は `samples/Slafight.Samples/SampleElevator.cs` にあります。

---

## 5. 知っておくこと

- **かご内パネルは常に「無効」の表示**になりますが、押せば動きます。外扉のパネルの表示は Gate A などの本家のものに連動します。どちらもクライアント側の都合で変えられません。
- 扉が閉まるとき・移動中の音は本家のものが鳴ります。
- **SCP-079 からは操作できません**（マップにも出ません）。
- **`WaypointToy` の範囲内に階を置かない。** ゲームが Toy の方を優先し、かごが人を運ばなくなります（今は HCZ テストルームの 035 リフト周辺が該当）。
- 核弾頭の起爆時、かごの中の人は地上でも巻き込まれます。起爆後のロックも本家と同じく掛かります。
- 作ってから約 0.6 秒は動き出しません。その間の呼び出しは予約されます。途中参加者には、読み込み直後の数秒だけ扉が開閉して見えることがあります。

## 6. 仕組み（コードを触る人向け）

かごの位置は同期されていません。サーバーもクライアントも、かごのグループに属する `ElevatorDoor` の位置から自分で計算します。扉のグループは Prefab ごとに固定で、後から送ることもできません。素の `ElevatorChamber` を湧かせると Gate A へ飛んでいくのはこのためです。

1. 15.0 にはスポーンできる `ElevatorDoor` Prefab があり、湧かせるとクライアントの「グループの扉一覧」に**高さ順**で入る。まず y=5000 以上で見せて本家の扉より後ろ（番号 2 以降）に並ばせ、直後に `SpawnMessage` を送り直して本来の位置へ動かす（`ElevatorDoorPool`）。
2. 止まる位置と通り道は、幅 0 に潰した見えない扉（レール）が決める。扉の拡大率がそのまま移動距離になるので、区間ごとに変えれば途切れない移動になる。見える外扉は別に置く。
3. かごは湧いた直後、クライアント上で一度本家の階から来ようとする。扉が閉まりきる前に即時移動の RPC と姿勢を送って止める（`ElevatorNetwork.SnapCabin`）。
4. 途中参加者には扉が最終位置で、しかも番号とは違う順番で届くことがある。`NetworkServer.SendSpawnMessage` のパッチで、最初の 1 枚のときに同じグループの扉を全部、高い位置で番号順に見せておく。
5. かごは地形を素通りするが、乗っている人は素通りしない。天井に当たるとかごの外へ押し出され、地形の裏へ落ちる。クライアントも自分で計算しているので、サーバーだけ当たり判定を切っても防げない。出発のたびに人のいる空間で経路を調べ（`ElevatorClearance`）、当たる手前までしか動かさない。
6. 奈落の即死（`PitKiller` → `PitDeath`）は、付けるときも倒す直前も `PitDeath.ValidatePlayer` を通るので、かごの中の人をそこで外す。判定は奈落へ入った瞬間の 1 回しか出ないため、弾いた人は奈落を抜けるまで見張り、かごの外で落ち始めたら判定を出し直す（`ElevatorPitGuard`）。見張りを外すと、落ちた人が死なずに永遠に落ち続ける。

崩してはいけない点:

- **ラウンド中に扉を消さない。** 一覧の番号がずれ、ほかのエレベーターの行き先が変わる。`ElevatorDoorPool.Return` で退避させる。
- **レールのロック（`RailLock`）を外さない。** 番号 2 以降の階はパネル画像が無く、表示の更新が例外になる。核弾頭の解除などで本家の扉のロックが変わると、その例外が本家の扉の更新まで止める。
- `ElevatorDoor` や `ElevatorChamber` の Prefab を直接 `NetworkServer.Spawn` しない。扉は本家のエレベーターの階に割り込み、かごは操作パネルを押した人を例外で切断する。置物には `CustomElevator.SpawnProp` を使う。
- EXILED の `Door.Position` を部屋のエレベーター扉に使わない（クライアント側で扉が消えて戻らない）。
