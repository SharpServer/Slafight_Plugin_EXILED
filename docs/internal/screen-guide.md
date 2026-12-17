---
title: 役職紹介と勝利画面のガイド
description: スポーン時の役職紹介とラウンド終了時の勝利画面を、バニラの代わりに出す仕組みと書き方。
permalink: /internal/screen-guide/
---

# 役職紹介と勝利画面のガイド

バニラの全画面表示 2 つを、DisplayKit で作った同じ見た目のものに置き換えています。

| 画面 | 内容を決めるもの | 既定 |
| --- | --- | --- |
| スポーン時の「YOU ARE / ロール名」 | `CustomRole.Intro` | すべてのカスタム役職で置き換え |
| ラウンド終了時の勝利画面 | `CustomTeam.CreateVictoryScreen()` | `UsesVanillaEnding` が false の陣営だけ置き換え |

## 1. ゲーム内で見る

権限は `slperm.debug`。どちらも役職やラウンドには触りません。

```text
slc dk intro Scp035                 … SCP-035 の役職紹介を自分に出す
slc dk intro off
slc dk victory                      … 第五教会の勝利画面を自分に出す
slc dk victory scoreboard GocTeam   … 見た目と陣営を選ぶ
slc dk victory banner all           … 全員に出す
slc dk victory off
```

## 2. 役職紹介を変える

名前・陣営色・`Description` から自動で作られるので、普通の役職は何も書かなくて構いません。

```csharp
// 一部だけ変える
public override RoleIntro Intro => base.Intro with { Header = "コードネーム", Color = Color.cyan };

// バニラの紹介 (土台役職の名前) のままにする
public override RoleIntro Intro => null;

// 紹介そのものを出さない
protected override bool ShowIntro => false;
```

- 英数字と `- . : ! ? & ' +` はバニラと同じ書体で出ます。日本語は通常の書体です（バニラも同じ）。
- 長い名前は、枠に収まるように縮むか 2 行になります。
- 紹介を出した役職には、従来の名前と説明のヒントは出ません。

## 3. 勝利画面を変える

`VictoryScreen.Create(this)` で標準の戦績が入ったものができるので、足し引きして返します。

```csharp
public override VictoryScreen CreateVictoryScreen()
{
    VictoryScreen screen = VictoryScreen.Create(this);
    screen.Theme = VictoryThemes.Takeover;
    screen.Message = "施設は第五に満たされた。";
    screen.AddFact("改宗者", "7人").AddHonor("最初の信徒", "プレイヤー名");
    screen.PersonalFacts = viewer => [new VictoryFact("あなたの信仰", "55%")];

    return screen;
}
```

財団・カオス・SCP も、これを override すれば置き換わります。`null` を返すとバニラの画面です。
ゲームモード中だけ変えるときは `GameMode.CreateVictoryScreen(winner)` を使います（こちらが優先）。

| 見た目 | 内容 |
| --- | --- |
| `VictoryThemes.Classic` | バニラと同じ配置。既定 |
| `VictoryThemes.Banner` | 画面を横切る帯と、横 1 列の数字。境界線イニシアチブ |
| `VictoryThemes.Report` | 左に報告書、右に判。世界オカルト連合 |
| `VictoryThemes.Scoreboard` | 戦況・表彰・生存者の 3 列 |
| `VictoryThemes.Takeover` | 陣営色で画面を塗りつぶす。第五教会 |

自作するときは `VictoryTheme` を継承し、`Build` で `stage.Root` に要素を、`stage.Timeline` に動きを足します。
暗い背景に陣営色を使う所は `screen.Color` ではなく `stage.Accent` にしてください（紺や黒でも読める明るさになります）。

## 4. 仕組みと、崩してはいけないこと

- **バニラの紹介はスポーンフラグで止めている。** `RoleSpawnFlags.ShowIntroScreen` を付けずに役職を渡します。
- **ヘリから降りた人だけは止められない。** 降下が終わると、クライアントが自分で `StartScreen.Show` を呼びます。
  こちらの黒背景で隠しているあいだに、本人の役職をイントロ無しで送り直して片付けさせます（`RoleIntroScreen.ShowAfterRappelling`）。
  ベルはクライアントが鳴らすので、こちらでは鳴らしません。
- **消え方は全員 Fast に合わせている。** 個人設定はサーバーから見えません。説明だけは読めるように 4 秒まで残します。
- **ベルは画面ができた返事を待って、どこにいても届く距離で鳴らす。** クライアントは、カメラから `MaxDistance` より離れた
  スピーカーの音を 2D でも捨てます。スポーン直後はカメラが前の場所にいるので、短い距離だと鐘の山場が消えて余韻だけになります。
  スピーカーは同じ音量の値でもバニラの 0.7 倍の大きさで鳴ります（モノラルのため。Unity で実測）。既定の 0.5 がバニラの 0.35 に当たります。
- **勝利画面はラウンド終了の流れに乗せる。** `RoundEndHandler` が `ShowRoundSummary` を止めて差し替えます。
  待ち時間・暗転・再開はバニラのままです。独自に `Round.EndRound` を呼んで終わらせないでください。
- **DisplayKit は、クライアントが画面を作り終える前の変更を捨てる。** 動きのある全画面は `TimedScreen.Show` を通してください。
  作り終えた返事が来てから時間割を進めます。
- **`BakedElement` の中身は変えられない。** 字形は送信する形のまま使い回しています。動かすのは親の要素です。
- DisplayKit の層は、バニラの HUD・紹介・勝利画面より手前、インベントリや RA より奥に出ます。
  設定で DisplayKit を隠している人には、どちらの画面も出ません。

### バニラの値

SCP:SL 15.0 クライアントの Facility シーン（`Player Canvas/Blackplate` と `Player Canvas/Summary`）から読んだものです。

| 項目 | 値 |
| --- | --- |
| 黒背景 | 出た瞬間だけ不透明、0.2 秒で消える |
| 文字 | 0.3 秒で拡大して登場。設定「Role Intro Animation」が Fast なら 2〜2.8 秒で 19% へ、6.5 秒で消える。Regular なら 5〜7 秒で 50% へ、15 秒で消える |
| 説明 | 0.9〜1.5 秒で現れ、役職名と一緒に消える |
| 大きさ | 見出し 55px / 役職名 最大 150px / 説明 28px |
| ベル | `Bell1`（`System/spawn_bell.ogg` と同じ音）、音量 0.35。最初の 1.6 秒が山場 |
| 勝利画面 | 見出し 37.5px / 勝者 150px / 本文 24px、終了音なし |
