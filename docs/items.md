---
layout: catalog
title: アイテム
description: シャープ鯖のカスタムアイテム一覧。性能、効果、入手方法。
permalink: /items/
code: ITEM
lead: シャープ鯖で追加されたアイテムです。SCP-914に専用のレシピは無く、カスタムアイテムを入れても別のカスタムアイテムにはなりません。
catalog:
  data: items
  group: category
  label: base
  badge: version
  placeholder: 例 Serum, 収容ケース, キーカード
  fields:
    - { key: where, label: 入手方法, wide: true }
    - { key: permission, label: 権限, wide: true }
    - { key: stats, label: 性能, wide: true }
    - { key: effect, label: 効果, wide: true }
  lists:
    - { key: notes, label: メモ }
---
