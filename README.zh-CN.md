<div align="center">

# AdminAudit

**SCP: Secret Laboratory (LabAPI) 管理权限审计、指令中文翻译与疑似乱权监测插件**

[![LabAPI](https://img.shields.io/badge/LabAPI-1.1.7-0078D4?style=flat-square)](https://github.com/northwood-studios/LabAPI)
[![.NET](https://img.shields.io/badge/.NET%20Framework-4.8.1-512BD4?style=flat-square)](https://dotnet.microsoft.com/)
[![Zero Dependencies](https://img.shields.io/badge/Dependencies-Zero-2EA44F?style=flat-square)](#30-秒快速上手)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg?style=flat-square)](LICENSE)
[![Author](https://img.shields.io/badge/Author-jikekei-24292F?style=flat-square&logo=github)](https://github.com/jikekei?tab=repositories)

<p>
  <b>中文</b> | <a href="README.md">English</a>
</p>

<p>
  <a href="#30-秒快速上手">快速上手</a> ·
  <a href="#极简指令手册">极简指令</a> ·
  <a href="#系统架构">系统架构</a> ·
  <a href="#永久本地分类日志">永久日志</a> ·
  <a href="#乱权监测规则">乱权规则</a> ·
  <a href="#配置与编译">配置与编译</a> ·
  <a href="#常见问题">常见问题</a>
</p>

</div>

---

## 游戏内实际效果

管理员在 RA/控制台输入 `aa`，或普通玩家按 `~` 打开客户端控制台输入 `.aa`，即可实时查看本局管理透明报告：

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
<summary>展开查看：疑似乱权告警（<code>.aa w</code>）与永久日志（<code>Round_*.log</code>）输出样例</summary>

**疑似乱权告警（`.aa w`）：**
```text
=== 疑似滥用权限（乱权）监测报告（共 2 条）===
注：以下记录为规则引擎自动留存的异常证据，最终定性由服务器负责人裁定。
[14:06:33] [高风险 | 评分:14.0] TestMod (76561198xxx@steam) [moderator]
  异常类型: 可疑指令组合：无敌+刷物+传送组合 | 指令: teleport(传送玩家) | 权限: ra.teleport
  触发原因: 在 120 秒内触发组合 [god + give + teleport]
  涉及玩家: TestMod(76561198xxx@steam) | 证据记录数: 3
```

**永久本地日志（`SCP Secret Laboratory\LabAPI\Logs\7777\2026-11\11-26\Round_14-05-12_a1b2c3.log`）：**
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

## 30 秒快速上手

无需安装任何第三方依赖 DLL（JSON 序列化直接复用服务端内置 `System.Text.Json.dll`），适用于 **LabAPI >= 1.1.7**：

1. 获取 `AdminAudit.dll`（下载 Release 或见下方编译步骤）。
2. 放入 LabAPI 插件目录：
   - **Windows**：`%APPDATA%\SCP Secret Laboratory\LabAPI\plugins\global\`
   - **Linux**：`~/.config/SCP Secret Laboratory/LabAPI/plugins/global/`
3. 重启服务器，在客户端控制台输入 `.aa`（或在 RA / 控制台输入 `aa`）即可看到实时统计。

---

## 极简指令手册

玩家在客户端控制台（按 `~`）输入 `.aa`，管理员在 RA / 服务端控制台直接输入 `aa`（同时兼容 `audit` / `adminaudit` 及完整子指令名）：

| 指令 | 作用 | 示例 | 权限 |
| --- | --- | --- | --- |
| `.aa` | 直接查看本局总览 | `.aa` | 公开只读 |
| `.aa l [名字\|条数\|high]` | 查看本局管理操作记录 | `.aa l` / `.aa l 10` / `.aa l 小明` / `.aa l high` | 公开只读 |
| `.aa w [high\|名字]` | 查看疑似乱权警告与证据 | `.aa w` / `.aa w high` / `.aa w 小明` | 公开只读 |
| `.aa a [名字]` | 不带名字看管理员列表；带名字看详情（拥有 vs 实际使用） | `.aa a` / `.aa a 小明` | 公开只读 |
| `.aa p [玩家名]` | 不带参数看权限排行；管理员带参数查指定玩家记录 | `.aa p` / `aa p 玩家1` | 排行公开 / 玩家记录仅管理 |
| `.aa t [指令]` | 查询管理指令中文解释与权限映射 | `.aa t fc` / `.aa t kick` | 公开只读 |
| `.aa ?` | 查看简明帮助 | `.aa ?` | 公开只读 |
| `aa save` | 手动将本局完整数据异步导出为 JSON | `aa save` | 仅负责人 / 控制台 |
| `aa reload` | 热重载中文翻译库并重新扫描已注册指令 | `aa reload` | 仅负责人 / 控制台 |

---

## 系统架构

<p align="center">
  <img src="./assets/readme/architecture.svg" width="100%" alt="AdminAudit 四阶段架构图：LabAPI 原生事件采集、中文翻译与目标解析、单局统计与 13 类乱权监测、异步落盘与分级查询">
</p>

- **严格区分「拥有权限」与「实际使用权限」**：`OwnedPermissions` 仅作为对照快照，只有管理员在当前回合**实际执行**了对应指令，才会将对应权限节点记入 `UsedPermissionCounts`。
- **只读非侵入、零主线程阻塞**：不修改 `CommandExecuting.IsAllowed`，不干扰任何原版或第三方指令逻辑；所有文件写入均由 `AuditStorageService` 单后台异步队列完成，不影响服务器 TPS。
- **如实标注未知权限**：对于未在 `command_translations.json` 中映射权限节点的第三方指令，绝不伪造权限数据，统一标记为 `[未采集]` 并保留原始指令、参数与执行结果。

---

## 永久本地分类日志

<p align="center">
  <img src="./assets/readme/log-structure.svg" width="100%" alt="AdminAudit 永久本地日志目录结构：SCP Secret Laboratory\LabAPI\Logs 下按端口号、年月、月-日和回合时间分类存储">
</p>

- 默认根目录由 LabAPI 原生 `PathManager.LabApi` 动态解析为 `SCP Secret Laboratory\LabAPI\Logs`（跨平台兼容 Windows / Linux）。
- 回合内仅在出现管理指令时才创建 `.log` 文件，避免空回合产生冗余空文件；UTF-8（带 BOM）编码，记事本直接打开中文无乱码。

---

## 乱权监测规则

规则引擎基于**滑动时间窗口 + 风险权重 + 冷却防刷屏 + 白名单豁免**运行，分为低/中/高三级风险，**只留证告警、不自动处罚管理员**，最终由服务器负责人裁定：

| 规则类别 | 包含规则（共 13 类） | 默认阈值参考 |
| --- | --- | --- |
| **处罚异常** | `FrequentKick`、`FrequentBan`、`ConsecutiveNoReasonPunishment` | 60s 踢 3 人 / 120s 封 2 人 / 180s 无理由连罚 2 人 |
| **玩法干预** | `FrequentForceClass`、`FrequentGameplayAlter` | 90s 改角色 4 次 / 90s 传物无敌治疗 5 次 |
| **目标异常** | `RepeatedTargetAction`、`SelfTargetAbuse` | 120s 对同玩家 4 次 / 180s 自刷增益 2 次 |
| **频率与权限** | `HighFrequencyOverall`、`HighRiskPermissionBurst`、`MultiHighRiskBurst`、`RepeatedSamePermission` | 60s 总操作 10 次 / 120s 高危 4 次或 3 种高危指令 |
| **职责与组合** | `RoleDutyMismatch`、`SuspiciousCommandCombo` | 权限组越责即时告警 / 如 `god + give + teleport` 组合 |

---

## 配置与编译

### 关键配置项（`config.yml`）

完整默认配置模板见 [`defaults/config.example.yml`](defaults/config.example.yml)，默认中文翻译库见 [`defaults/command_translations.json`](defaults/command_translations.json)。

| 配置项 | 默认值 | 说明 |
| --- | --- | --- |
| `allow_public_player_query` | `true` | 是否允许全体普通玩家用 `.aa` 查看公开管理日志 |
| `public_hide_user_ids` | `false` | 面向普通玩家展示时是否隐藏 SteamID / UserID |
| `enable_permanent_text_log` | `true` | 是否开启永久本地分类文本日志 |
| `permanent_log_directory` | `''` | 永久日志根目录（留空默认 `SCP Secret Laboratory\LabAPI\Logs`） |
| `retention_days` | `30` | `AdminAudit_Json/` 归档保留天数（`0` 永久保留，不影响永久 `.log`） |
| `whitelisted_groups` | `[owner]` | 乱权检测白名单权限组（仍记日志，不触发乱权告警） |
| `audit_view_permission` | `adminaudit.view` | 负责人完整查询权限节点 |
| `audit_manage_permission` | `adminaudit.manage` | `aa save` / `aa reload` 管理权限节点 |

### 从源码编译

```powershell
dotnet build AdminAudit.csproj -c Release
# 如需指定自定义服务端 Managed 目录：
dotnet build AdminAudit.csproj -c Release -p:GameManagedDirectory="D:\SCPSL\SCPSL_Data\Managed"
```

编译产物位于 `bin/Release/net481/AdminAudit.dll`。

---

## 已知边界与常见问题

<details>
<summary><b>Q1：所有第三方插件指令都能自动识别权限节点吗？</b></summary>

所有通过 `CommandSystem` 注册的插件指令都会被统一记录并自动收录到 `command_translations.json`。由于 LabAPI 的 `CommandExecuted` 不回传指令内部校验的权限字符串，未知第三方指令会如实标记为 `[未采集]`；编辑 `command_translations.json` 补充中文说明与 `PermissionNode` 后执行 `aa reload` 即可热生效。对于绕过 `CommandSystem` 的特殊插件，踢出与封禁操作已额外通过 `PlayerEvents.Kicked` / `Banned` 进行交叉补充。
</details>

<details>
<summary><b>Q2：如何关闭普通玩家查询，或隐藏玩家的 SteamID？</b></summary>

在 `config.yml` 中将 `allow_public_player_query` 设为 `false` 即可关闭普通玩家 `.aa` 查询；若希望保留公开监督但保护隐私，将 `public_hide_user_ids` 设为 `true`。
</details>

<details>
<summary><b>Q3：触发高风险乱权告警会自动踢出或撤销管理员权限吗？</b></summary>

不会。高频操作可能来自处理大规模开挂或组织活动，系统只负责按规则留证与控制台预警，绝不自动处罚管理员，最终定性由服务器负责人决定。
</details>

---

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。

欢迎提 Issue、PR 补充第三方插件中文翻译或点个 ⭐ Star！
