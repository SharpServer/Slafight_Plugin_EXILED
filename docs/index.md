---
layout: default
title: ホーム
description: シャープ鯖で追加された役職、アイテム、マップ、ルールのまとめ。
---
<header class="doc-head home-head">
  <p class="doc-meta">
    <span>SLAFIGHT FACILITY DATABASE</span>
    <span>{{ site.data.wiki.version }}</span>
    <span>CLEARANCE: PUBLIC</span>
  </p>
  <h1>Slafight Plugin Wiki</h1>
  <p class="lead">シャープ鯖（SCP: Secret Laboratory）で追加された役職、アイテム、部屋、ルールをまとめた資料です。内容は {{ site.data.wiki.version }}（{{ site.data.wiki.updated }} 時点）に合わせています。</p>
</header>

<aside class="notice">
  <strong>はじめに</strong>
  <span>参加したら、ゲームの設定の Server Specific にあるキーを割り当ててください。<a href="{{ '/server-specifics/' | relative_url }}">キー設定</a>のうち、瞬き（<kbd>X</kbd>）、アビリティ使用（左 <kbd>Alt</kbd>）、定型文（<kbd>Y</kbd>）は特によく使います。</span>
</aside>

<section class="index-section">
  <h2 class="group-title">資料目録</h2>
  <ul class="index-list">
    {% for item in site.data.wiki.nav %}
    <li>
      <a href="{{ item.url | relative_url }}">
        <span class="index-code">{{ item.code }}</span>
        <span class="index-body">
          <strong>{{ item.title }}</strong>
          <span>{{ item.desc }}</span>
        </span>
        {% if item.data %}<span class="index-count">{{ site.data[item.data] | size }}<small>件</small></span>{% endif %}
      </a>
    </li>
    {% endfor %}
  </ul>
</section>

<section class="index-section">
  <h2 class="group-title">v2.0 にはまだ無いもの</h2>
  <p>v2.0 は中身をほぼ作り直した版です。v1.9 にあった次の要素は、まだ移し終えていません。</p>
  <dl class="entry-meta">
    {% for group in site.data.wiki.absent %}
    <div class="wide"><dt>{{ group.title }}</dt><dd>{{ group.items }}</dd></div>
    {% endfor %}
    <div class="wide"><dt>特殊イベント</dt><dd><a href="{{ '/events/' | relative_url }}">特殊イベント</a>の「v2.0では準備中」にあるもの</dd></div>
  </dl>
</section>
