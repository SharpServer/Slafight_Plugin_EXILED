---
layout: catalog
title: 特殊イベント
description: シャープ鯖の特殊イベント一覧。
permalink: /events/
code: EVNT
lead: 普段とは違う流れになるラウンドです。次のイベントは、ラウンド開始前の画面に表示されます。
catalog:
  data: events
  group: status
  badge: version
  placeholder: 例 OMEGA, Raid, 季節
  fields:
    - { key: requirement, label: 発生条件 }
    - { key: min_players, label: 最低人数, suffix: 人 }
    - { key: season, label: 季節 }
    - { key: win_condition, label: 結末, wide: true }
  lists:
    - { key: flow, label: 流れ }
    - { key: notes, label: メモ }
---
