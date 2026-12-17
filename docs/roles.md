---
layout: catalog
title: 役職
description: シャープ鯖の役職一覧。陣営、HP、所持品、出現条件。
permalink: /roles/
code: ROLE
lead: シャープ鯖に登場する役職です。所持品の弾薬は省いています。「条件」の人数は、1回の抽選や増援で選ばれる最大人数です。
catalog:
  data: roles
  group: side
  label: team
  badge: version
  placeholder: 例 SCP-173, 九尾狐, ハンマー
  fields:
    - { key: base, label: 元の役職 }
    - { key: hp, label: HP }
    - { key: hume, label: ヒュームシールド }
    - { key: spawn, label: 開始場所, wide: true }
    - { key: condition, label: 条件, wide: true }
  lists:
    - { key: items, label: 所持品, style: tags }
    - { key: abilities, label: 特徴 }
    - { key: notes, label: メモ }
---
