---
layout: home
markdownStyles: false
title: ELCL · 把每一次出发，留在自己的世界里
description: 面向 Windows 的开源 Minecraft 启动器，支持 Java 版与 Windows 基岩版。安装游戏和社区资源，打理世界与版本，或用 ELCLC 构建自己的启动器。
---

<script setup>
import { withBase } from 'vitepress'
</script>

<div class="site-home">
  <section class="showcase-hero" aria-labelledby="home-title">
    <img class="hero-landscape" :src="withBase('/showcase/nightfall.webp')" alt="" aria-hidden="true" width="1120" height="720">
    <div class="home-container hero-inner">
      <div class="hero-copy">
        <p class="hero-mark"><img :src="withBase('/logo.svg')" alt="" width="32" height="32"> ErhioLab Craft Launcher</p>
        <h1 id="home-title">把每一次出发，<br>留在自己的世界里<span>。</span></h1>
        <p class="hero-lead">旧世界的灯还亮着。新版本、新整合包，下一段旅程，你可以慢慢选。</p>
        <div class="home-actions">
          <a class="home-action primary" href="https://github.com/erhiolab/ELCL/releases">下载 ELCL <span aria-hidden="true">↓</span></a>
          <a class="home-action secondary" href="./launcher/">使用指南 <span aria-hidden="true">↗</span></a>
        </div>
        <p class="hero-meta">Windows x64 <span aria-hidden="true">／</span> Java 版与基岩版 <span aria-hidden="true">／</span> 开源</p>
      </div>
      <figure class="hero-preview">
        <img :src="withBase('/showcase/launch.webp')" alt="ELCL 启动页：离线账户 Explorer、所选版本群山之间与山野夜景背景" width="1120" height="720" fetchpriority="high">
        <figcaption><span>01 · 启动页</span><span>群山之间</span></figcaption>
      </figure>
    </div>
  </section>

  <section class="home-container gallery-section" aria-labelledby="gallery-title">
    <div class="home-section-heading">
      <span class="home-kicker">启动器导览</span>
      <h2 id="gallery-title">装好游戏之后，还有很多事可做。</h2>
      <p>以下是 ELCL 的实际界面，使用示例数据。点击截图可看大图，已发布版本的功能以<a href="./changelog/">更新日志</a>为准。</p>
    </div>
    <div class="showcase-grid">
      <article class="showcase-card">
        <a class="showcase-media" :href="withBase('/showcase/community.webp')" aria-label="查看 Mods 下载页大图">
          <img :src="withBase('/showcase/community.webp')" alt="Mods 下载页，显示来源、游戏版本、类型与排序筛选项" width="1120" height="720" loading="lazy" decoding="async">
        </a>
        <div class="showcase-body">
          <span class="home-kicker">02 · 社区资源</span>
          <h3>挑几样想带进游戏的东西。</h3>
          <p>在 CurseForge 和 Modrinth 之间查找 Mods、整合包、数据包、资源包和光影包。也能从 CurseForge 下载地图，或直接拖入下载好的整合包。</p>
          <a class="home-link" href="./launcher/mods">获取社区资源 <span aria-hidden="true">↗</span></a>
        </div>
      </article>
      <article class="showcase-card">
        <a class="showcase-media" :href="withBase('/showcase/worlds.webp')" aria-label="查看世界区块编辑页大图">
          <img :src="withBase('/showcase/worlds.webp')" alt="世界区块编辑器的平面地图，显示流经示例地形的河道和区域网格" width="1120" height="720" loading="lazy" decoding="async">
        </a>
        <div class="showcase-body">
          <span class="home-kicker">03 · 世界与区块</span>
          <h3>给旧世界留一份备份。</h3>
          <p>导入、备份和还原世界。在平面地图上查看主世界、下界和末地，移除所选区块前自动备份。</p>
          <a class="home-link" href="./launcher/version-settings">管理世界和区块 <span aria-hidden="true">↗</span></a>
        </div>
      </article>
      <article class="showcase-card">
        <a class="showcase-media" :href="withBase('/showcase/version.webp')" aria-label="查看版本设置页大图">
          <img :src="withBase('/showcase/version.webp')" alt="版本设置中的版本信息、常用目录与维护入口" width="1120" height="720" loading="lazy" decoding="async">
        </a>
        <div class="showcase-body">
          <span class="home-kicker">04 · 独立版本</span>
          <h3>整合包和原版，各有各的位置。</h3>
          <p>存档、Mods 和游戏设置按版本隔离。已装的版本可以更换加载器，单独调整 Java 和启动选项，还能选择内容导出整合包。</p>
          <a class="home-link" href="./launcher/version-settings">打理一个版本 <span aria-hidden="true">↗</span></a>
        </div>
      </article>
      <article class="showcase-card">
        <a class="showcase-media" :href="withBase('/showcase/backgrounds.webp')" aria-label="查看背景管理页大图">
          <img :src="withBase('/showcase/backgrounds.webp')" alt="背景管理的联网来源列表及背景、卡片和导航栏不透明度设置" width="1120" height="720" loading="lazy" decoding="async">
        </a>
        <div class="showcase-body">
          <span class="home-kicker">05 · 个性化</span>
          <h3>给启动器换一片风景。</h3>
          <p>导入本地图片和视频，使用支持的 Wallpaper Engine 素材，或者接入联网图片与随机 API。卡片和导航栏透明度可分别调整。</p>
          <a class="home-link" href="./launcher/backgrounds">设置背景 <span aria-hidden="true">↗</span></a>
        </div>
      </article>
    </div>
  </section>

  <section class="home-container essentials-section" aria-labelledby="essentials-title">
    <div class="home-section-heading">
      <span class="home-kicker">从第一次启动开始</span>
      <h2 id="essentials-title">选好版本。剩下的，一步一步来。</h2>
    </div>
    <div class="essentials-grid">
      <div class="essentials-list">
        <a href="./launcher/download"><span>01</span><div><strong>安装 Minecraft 和 Java</strong><p>安装原版或选配 Forge、NeoForge、Fabric、Quilt、LiteLoader、OptiFine；缺少 Java 时可直接下载安装。</p></div><span aria-hidden="true">↗</span></a>
        <a href="./launcher/accounts"><span>02</span><div><strong>选一个账户</strong><p>添加离线账户或登录 Microsoft 账户，双击切换。Microsoft 账户还能预览皮肤和更换披风。</p></div><span aria-hidden="true">↗</span></a>
        <a href="./launcher/tasks"><span>03</span><div><strong>启动并查看任务</strong><p>多个游戏实例分别管理，实时日志按进程查看。遇到崩溃，可以查看本地分析与导出报告。</p></div><span aria-hidden="true">↗</span></a>
        <a href="./launcher/online"><span>04</span><div><strong>叫上好友一起玩</strong><p>打开陶瓦联机，分享局域网世界，或用好友的邀请码加入。也可以管理常玩的 Minecraft 服务器。</p></div><span aria-hidden="true">↗</span></a>
      </div>
      <figure class="essentials-preview">
        <img :src="withBase('/showcase/settings.webp')" alt="游戏启动设置，包括窗口尺寸、进程优先级、内存分配和 Java 列表" width="1120" height="720" loading="lazy" decoding="async">
        <figcaption>游戏启动设置 · <a href="./launcher/launch-settings">Java、内存与窗口</a></figcaption>
      </figure>
    </div>
  </section>

  <section class="home-container core-section" aria-labelledby="core-title">
    <div class="core-intro">
      <span class="home-kicker">ELCLC ／ 给开发者</span>
      <h2 id="core-title">把启动器的底层能力，带到自己的项目里。</h2>
      <p>ELCLC 是独立的 .NET 10 核心库，不依赖 WPF。用它查询游戏清单、下载和安装、查找 Java、操作整合包与世界，或生成启动参数。网络客户端、游戏路径和界面由调用方决定。</p>
      <div class="core-links">
        <a class="home-link" href="./core/quick-start">快速开始 <span aria-hidden="true">↗</span></a>
        <a class="home-link" href="./core/api">公开 API <span aria-hidden="true">↗</span></a>
      </div>
    </div>
    <div class="core-code" aria-label="C# 示例：获取 Minecraft 版本清单">
      <div class="code-top"><span>Program.cs</span><span>ELCLC · C#</span></div>
      <pre><code><span class="code-keyword">using</span> ErhioLab.Craft.Launcher.Core.Minecraft;&#10;&#10;<span class="code-keyword">using var</span> http = <span class="code-keyword">new</span> HttpClient();&#10;<span class="code-keyword">var</span> client = <span class="code-keyword">new</span> MinecraftVersionCatalogClient(http);&#10;<span class="code-keyword">var</span> catalog = <span class="code-keyword">await</span> client.GetCatalogAsync(&#10;    MinecraftManifestSource.Official&#10;);&#10;&#10;Console.WriteLine(catalog.LatestReleaseId);</code></pre>
    </div>
  </section>

  <footer class="home-container home-site-footer">
    <div><strong>ELCL</strong><span>ErhioLab Craft Launcher</span></div>
    <nav aria-label="项目链接">
      <a href="./changelog/">更新日志</a>
      <a href="./launcher/files">故障排查</a>
      <a href="./launcher/privacy">隐私</a>
      <a href="https://github.com/erhiolab/ELCL">GitHub</a>
    </nav>
  </footer>
</div>
