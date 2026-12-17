---
layout: catalog
title: アビリティ
description: キーで使う特殊能力の一覧。
permalink: /abilities/
code: ABIL
lead: 一部のSCPが使える特殊能力です。「アビリティ使用」のキー（おすすめは左Alt）で使い、複数あるときは「アビリティ切り替え」のキーで選びます。
catalog:
  data: abilities
  group: category
  badge: version
  placeholder: 例 SCP-173, 触手, テレポート
  fields:
    - { key: cooldown, label: 再使用まで }
  lists:
    - { key: users, label: 使える役職, style: tags }
    - { key: notes, label: メモ }
---
