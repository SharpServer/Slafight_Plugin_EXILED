---
title: 内部管理ガイド
description: Wikiの内部管理ガイド。
permalink: /internal/
---

# 内部管理ガイド

公開Wikiはプレイヤー向けの説明に絞り、更新作業やデータ構造の話はここに集約します。

## 資料

| 資料 | 内容 |
| --- | --- |
| [ビルドと配置]({{ '/internal/scpsl-build-and-migration/' | relative_url }}) | 4 プラグインのビルド順、参照先、配置確認、14.2.7 の退避先 |
| [エレベーター作成ガイド]({{ '/internal/elevator-guide/' | relative_url }}) | 本家のエレベーターを好きな場所で動かす API・MER マーカー・コマンド |
| [役職紹介と勝利画面のガイド]({{ '/internal/screen-guide/' | relative_url }}) | スポーン時の「YOU ARE」とラウンド終了画面の置き換え方 |
| [Filmmaker ガイド]({{ '/internal/filmmaker-animation-guide/' | relative_url }}) | 待機中の映像の作り方、録画、ダミーの演技 |
| [定型文通信]({{ '/internal/communications/' | relative_url }}) | 定型文メニューの中身を役職や陣営ごとに変える方法 |
| [銃器サウンド採取]({{ '/internal/gun-sound-capture-checklist/' | relative_url }}) | カスタム銃の音の差し替え方と、全銃器のクリップ一覧 |
| [Patch / Network 調査]({{ '/internal/patch-networksync-research-report/' | relative_url }}) | 本体のどこを変えられるかの調査（2026-06-02、SCP:SL 14.2 系が対象） |
| [SCP-914 カードフロー]({{ '/internal/scp914-keycard-flow.html' | relative_url }}) | v1.9 の専用レシピ。v2.0 には未移植なので、移植するときの資料として残している |

## GitHub Pages設定

1. GitHubのリポジトリ設定を開く。
2. **Pages** を開く。
3. **Build and deployment** のSourceを **Deploy from a branch** にする。
4. Branchは **master**、Folderは **/docs** を選ぶ。
5. 保存後、数分待つとPages URLが発行される。

`docs/_config.yml` はリポジトリ名に合わせて `baseurl: "/Slafight_Plugin_EXILED"` にしています。リポジトリ名が違う場合やカスタムドメインで公開する場合はここを変更してください。

## 公開Wikiを直す

公開されるのは `master` の `docs/` です。`master` 以外のブランチで直した内容は、`master` に入るまで表示されません。

| 直したいもの | 編集するファイル | 合わせるコード | 表示されるページ |
| --- | --- | --- | --- |
| 役職 | `docs/_data/roles.yml` | `CustomRoles/`、`SpawnSets/` | `/roles/` |
| アイテム | `docs/_data/items.yml` | `CustomItems/` | `/items/` |
| ゲームの仕組み | `docs/_data/mechanics.yml` | 各項目の `source` | `/mechanics/` |
| 特殊イベント | `docs/_data/events.yml` | `GameModes/` | `/events/` |
| マップとギミック | `docs/_data/maps.yml` | MapWorks の `7777/Maps/Main.yml`、`CustomMaps/` | `/maps/` |
| アビリティ | `docs/_data/abilities.yml` | `Abilities/` | `/abilities/` |
| キー設定 | `docs/_data/server_specifics.yml` | `API/Features/ServerSpecifics.cs` | `/server-specifics/` |
| クレジット | `docs/_data/credits.yml` | ServerContents の音声ファイル | `/credits/` |
| バージョン、目次、未移植の一覧 | `docs/_data/wiki.yml` | `Plugin.cs` の `Version` | 全ページ |

サイト内検索は `_data` から自動で作られるので、別に直す必要はありません。

### コードを変えたときに一緒に見るところ

- **役職の所持品やHPを変えた**: `roles.yml` の `items` と `hp`。そのアイテムの `items.yml` の `where` も直す。
- **銃の性能を変えた**: `items.yml` の `stats`。
- **アイテムを置いた、置き場所を変えた**: `items.yml` の `where` と `maps.yml` の `notes`。「いまは手に入らないもの」にあれば、合う分類へ移す。
- **増援の重みや編成を変えた**: `mechanics.yml` の `foundation-waves` / `enemy-waves` と、`roles.yml` の `condition`。
- **v1.9 の要素を移植した**: `wiki.yml` の `absent` から消し、各ページに項目を足す。イベントなら `status` を「開催中」に変える。
- **音声ファイルを差し替えた**: `credits.yml`。ファイルのメタデータに作者やURLが入っていることがある。

運営用の役職とアイテム（Moderator、Hide Admin、Hide Watch、Moderator Utility、光学迷彩ジェネレーター）は、公開Wikiには載せません。

### 書き方

- 読むのはプレイヤーです。クラス名や設定名は書かず、「何が起きるか」「どう使うか」「どこで手に入るか」を書きます。
- 役職名とアイテム名は、ゲーム内の表示と同じにします。バニラのものは日本語化（SCPSLTranslationJP）の名前に合わせます。
- 数字はコードで確かめてから書きます。確かめられないものは書きません。
- 新しく増えたものには `version: v2.0 新規`、大きく変わったものには `version: v2.0 変更` を付けます。次の大きな更新のときに外します。

## ページの仕組み

一覧ページは `_layouts/catalog.html` が `_data` から自動生成します。各ページ（`roles.md` など）は front matter の `catalog:` だけを持ちます。

| キー | 意味 |
| --- | --- |
| `data` | `_data` のファイル名 |
| `group` | 見出しにする項目。省略すると1グループ（見出しは `group_title`） |
| `label` / `badge` | 項目番号の横に出す小ラベル / バージョン等のバッジ |
| `title` / `summary` | タイトル・概要に使う項目（既定 `name` / `summary`） |
| `fields` | 表形式で出す項目。`wide: true` で全幅、`suffix` で単位 |
| `lists` | 箇条書きで出す配列。`style: tags` でチップ、`style: links` でリンク |
| `search: false` | 全体検索（`search.json`）に載せない |

YAMLに新しい項目を足したときは、表示したいページの `fields` か `lists` にも追加してください。Markdownだけのページは `_layouts/page.html` で本文として表示されます。

## 役職の追加テンプレート

`docs/_data/roles.yml` の該当陣営の位置に追加します。

```yaml
- id: example-role
  name: Example Role
  side: 機動部隊
  team: Epsilon-11 九尾狐
  version: v2.0 新規
  base: 九尾狐 二等兵
  hp: 100
  spawn: ヘリで到着
  condition: 九尾狐の増援（最大1人）
  summary: どんな役職かを1〜2文で書く。
  items:
    - 九尾狐 作戦隊員キーカード
    - MTF-E11-SR
  abilities:
    - 特別な効果があれば書く。
  notes:
    - 弱点や注意があれば書く。
  tags: [mtf, example]
```

## ローカル確認

RubyとBundlerが入っている環境なら、以下で確認できます。

```sh
cd docs
bundle install
bundle exec jekyll serve
```

GitHub Pages上ではGitHub側がJekyllを実行します。ローカルにJekyllが無くても、`master` に入れば公開されます。
