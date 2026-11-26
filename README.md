<div align="center">

# AdminAudit

**SCP: Secret Laboratory (LabAPI) Admin Permission Auditing, Command Translation & Abuse Detection Plugin**

[![LabAPI](https://img.shields.io/badge/LabAPI-1.1.7-0078D4?style=flat-square)](https://github.com/northwood-studios/LabAPI)
[![.NET](https://img.shields.io/badge/.NET%20Framework-4.8.1-512BD4?style=flat-square)](https://dotnet.microsoft.com/)
[![Zero Dependencies](https://img.shields.io/badge/Dependencies-Zero-2EA44F?style=flat-square)](#quick-start)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg?style=flat-square)](LICENSE)
[![Author](https://img.shields.io/badge/Author-jikekei-24292F?style=flat-square&logo=github)](https://github.com/jikekei?tab=repositories)

<p>
  <a href="README.zh-CN.md">中文</a> | <b>English</b>
</p>

<p>
  <a href="#quick-start">Quick Start</a> ·
  <a href="#simplified-commands">Commands</a> ·
  <a href="#architecture">Architecture</a> ·
  <a href="#permanent-categorized-logs">Permanent Logs</a> ·
  <a href="#abuse-detection-rules">Abuse Detection</a> ·
  <a href="#configuration--build">Config &amp; Build</a> ·
  <a href="#faq">FAQ</a>
</p>

</div>

---

## In-Game Output Preview

Admins can run `aa` in RemoteAdmin / Server Console, and regular players can press `~` to open the client console and type `.aa` to inspect transparent per-round moderation activity:

```text
=== 本局管理权限审计总览 (Round: 20261126_060512_a1b2c3) ===
玩家统计：当前在线 18 人 | 本局累计 24 人
管理团队：当前在线 3 人 | 本局累计 4 人 | 已使用权限 2 人 | 未使用权限 2 人
操作统计：总计 9 次（成功 8 / 失败 1）| 高风险操作 6 次 | 未采集权限节点 1 次
乱权监测：总告警 3 条（高风险 2 / 中风险 1 / 低风险 0）
最活跃管理员：TestMod (76561198xxx@steam) [moderator] - 7 次操作，实际使用 4 种权限
本局未使用任何管理权限的管理员 (2)：QuietAdmin[admin]、HelperA[trial_mod]
高频实际使用权限排行 Top 5：
  - ra.kick：3 次（涉及 1 名管理员）
  - ra.god：1 次（涉及 1 名管理员）
  - ra.give：1 次（涉及 1 名管理员）
```

<details>
<summary>Expand: Suspected Abuse Alert (<code>.aa w</code>) &amp; Permanent Log (<code>Round_*.log</code>) Samples</summary>

**Suspected Abuse Alert (`.aa w`):**
```text
=== 疑似滥用权限（乱权）监测报告（共 2 条）===
注：以下记录为规则引擎自动留存的异常证据，最终定性由服务器负责人裁定。
[14:06:33] [高风险 | 评分:14.0] TestMod (76561198xxx@steam) [moderator]
  异常类型: 可疑指令组合：无敌+刷物+传送组合 | 指令: teleport(传送玩家) | 权限: ra.teleport
  触发原因: 在 120 秒内触发组合 [god + give + teleport]
  涉及玩家: TestMod(76561198xxx@steam) | 证据记录数: 3
```

**Permanent Local Log (`SCP Secret Laboratory\LabAPI\Logs\7777\2026-11\11-26\Round_14-05-12_a1b2c3.log`):**
```text
======================================================================
AdminAudit 永久管理指令审计日志
声明       : 本插件为免费开源插件，如果你是付费购买的，说明你被坑了！
作者GitHub : https://github.com/jikekei?tab=repositories
服务器端口 : 7777
回合开始   : 2026-11-26 14:05:12
回合编号   : 20261126_060512_a1b2c3
======================================================================
[2026-11-26 14:06:01] [RemoteAdmin] [高危]管理员: TestMod (76561198xxx@steam | 组:moderator) | 指令: kick 5 恶意挂机 | 中文: 踢出玩家 | 权限: ra.kick | 目标: Player5(76561198yyy@steam) | 结果: 成功
```

</details>

---

## Quick Start

Zero third-party runtime DLLs required (JSON serialization uses the server's built-in `System.Text.Json.dll`). Requires **LabAPI >= 1.1.7**:

1. Download `AdminAudit.dll` from Releases (or build from source below).
2. Drop `AdminAudit.dll` into your LabAPI plugins directory:
   - **Windows**: `%APPDATA%\SCP Secret Laboratory\LabAPI\plugins\global\`
   - **Linux**: `~/.config/SCP Secret Laboratory/LabAPI/plugins/global/`
3. Restart the server. Press `~` and type `.aa` in-game (or `aa` in RA / Server Console) to view live round stats.

---

## Simplified Commands

Regular players use `.aa` in the client console (`~`); admins and server owners use `aa` in RemoteAdmin or Server Console (`audit` / `adminaudit` and full subcommand names remain fully supported):

| Command | Purpose | Examples | Access |
| --- | --- | --- | --- |
| `.aa` | Round audit overview | `.aa` | Public read-only |
| `.aa l [name\|limit\|high]` | View admin action logs | `.aa l` / `.aa l 10` / `.aa l Alice` / `.aa l high` | Public read-only |
| `.aa w [high\|name]` | View suspected abuse alerts & evidence | `.aa w` / `.aa w high` / `.aa w Alice` | Public read-only |
| `.aa a [name]` | Admin list (no arg) or admin detail (with name, Owned vs Used) | `.aa a` / `.aa a Alice` | Public read-only |
| `.aa p [player]` | Permission usage ranking (no arg) or player record (admin only) | `.aa p` / `aa p Player1` | Ranking public / Player admin-only |
| `.aa t [cmd]` | Look up command Chinese translation & permission mapping | `.aa t fc` / `.aa t kick` | Public read-only |
| `.aa ?` | Compact help | `.aa ?` | Public read-only |
| `aa save` | Manually export current round snapshot to JSON asynchronously | `aa save` | Owner / Console only |
| `aa reload` | Hot-reload `command_translations.json` and rescan registered commands | `aa reload` | Owner / Console only |

---

## Architecture

<p align="center">
  <img src="./assets/readme/architecture.en.svg" width="100%" alt="AdminAudit 4-stage pipeline: LabAPI native events, translation and target resolution, per-round tracking and 13-rule abuse detection, async storage and tiered queries">
</p>

- **Strict Owned vs. Actually Used Separation**: `OwnedPermissions` is captured solely as a reference snapshot. A permission node is counted in `UsedPermissionCounts` **only** when the admin actually executes the corresponding command during the round.
- **Non-Invasive & Zero Main-Thread Blocking**: Never cancels or alters `CommandExecuting.IsAllowed`; all file I/O runs on a single background async queue (`AuditStorageService`) so server TPS is unaffected.
- **Honest Uncollected Tagging**: Unknown third-party commands without a mapping in `command_translations.json` are never fabricated—they are explicitly tagged as `[未采集]` (`Uncollected`) while preserving the raw command, arguments, and result.

---

## Permanent Categorized Logs

<p align="center">
  <img src="./assets/readme/log-structure.en.svg" width="100%" alt="Permanent log folder structure under SCP Secret Laboratory\LabAPI\Logs organized by port, year-month, month-day, and round start time">
</p>

- Resolved automatically via LabAPI's `PathManager.LabApi` to `SCP Secret Laboratory\LabAPI\Logs` (cross-platform Windows / Linux).
- `.log` files are created lazily only when an admin executes a command in that round (avoiding empty files) and are **never auto-deleted** by `retention_days`.

---

## Abuse Detection Rules

The rule engine uses **sliding time windows + configurable risk weights + cooldown anti-spam + whitelist exemptions** to emit Low / Medium / High risk alerts with full evidence IDs. It **never auto-punishes admins**—final judgment always stays with the server owner:

| Category | Rules (13 Total) | Default Window / Threshold |
| --- | --- | --- |
| **Punishment** | `FrequentKick`, `FrequentBan`, `ConsecutiveNoReasonPunishment` | 3 kicks / 60s · 2 bans / 120s · 2 no-reason targets / 180s |
| **Gameplay** | `FrequentForceClass`, `FrequentGameplayAlter` | 4 forceclass / 90s · 5 god/give/tp/heal / 90s |
| **Targeting** | `RepeatedTargetAction`, `SelfTargetAbuse` | 4 actions on same player / 120s · 2 self-buffs / 180s |
| **Frequency & Risk** | `HighFrequencyOverall`, `HighRiskPermissionBurst`, `MultiHighRiskBurst`, `RepeatedSamePermission` | 10 actions / 60s · 4 high-risk or 3 distinct high-risk cmds / 120s |
| **Duty & Combos** | `RoleDutyMismatch`, `SuspiciousCommandCombo` | Instant alert on restricted group commands / e.g. `god + give + teleport` |

---

## Configuration & Build

### Key Options (`config.yml`)

See [`defaults/config.example.yml`](defaults/config.example.yml) for the full configuration template and [`defaults/command_translations.json`](defaults/command_translations.json) for the default translation & permission mapping database.

| Option | Default | Description |
| --- | --- | --- |
| `allow_public_player_query` | `true` | Allow all players to view public audit logs via `.aa` |
| `public_hide_user_ids` | `false` | Hide SteamIDs / UserIDs when responding to regular players |
| `enable_permanent_text_log` | `true` | Enable permanent categorized `.log` files (never auto-deleted) |
| `permanent_log_directory` | `''` | Custom permanent log root (defaults to `SCP Secret Laboratory\LabAPI\Logs`) |
| `retention_days` | `30` | Retention days for `AdminAudit_Json/` archives (`0` = keep forever) |
| `whitelisted_groups` | `[owner]` | Groups exempt from abuse alerts (still audited & logged) |
| `audit_view_permission` | `adminaudit.view` | Permission node for full audit query access |
| `audit_manage_permission` | `adminaudit.manage` | Permission node for `aa save` and `aa reload` |

### Build from Source

```powershell
dotnet build AdminAudit.csproj -c Release
# Or specify a custom Dedicated Server Managed directory:
dotnet build AdminAudit.csproj -c Release -p:GameManagedDirectory="D:\SCPSL\SCPSL_Data\Managed"
```

Output binary: `bin/Release/net481/AdminAudit.dll`

---

## FAQ

<details>
<summary><b>Q1: Can AdminAudit automatically detect permission nodes of every third-party plugin?</b></summary>

Every command registered through `CommandSystem` is captured and auto-discovered into `command_translations.json`. Because LabAPI's `CommandExecuted` does not expose internal permission strings checked inside third-party command code, unmapped commands are honestly marked as `Uncollected` (`[未采集]`). You can add their Chinese description and `PermissionNode` in `command_translations.json` and run `aa reload` to apply without restarting. Kick and ban events are also cross-correlated via `PlayerEvents.Kicked` and `PlayerEvents.Banned`.
</details>

<details>
<summary><b>Q2: How do I disable public player queries or hide SteamIDs?</b></summary>

Set `allow_public_player_query: false` in `config.yml` to restrict queries to authorized staff only, or set `public_hide_user_ids: true` to keep public oversight enabled while masking SteamIDs.
</details>

<details>
<summary><b>Q3: Does a high-risk alert automatically kick or demote an admin?</b></summary>

No. High-frequency admin actions can be legitimate (e.g., handling a raid or hosting an event). AdminAudit only records evidence, writes permanent logs, and alerts server owners so humans make the final call.
</details>

---

## License

Released under the [MIT License](LICENSE).

Issues, pull requests for additional third-party command translations, and ⭐ Stars are always welcome!
