using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AdminAudit.Configuration;
using AdminAudit.Models;
using AdminAudit.Services;
using CommandSystem;
using LabApi.Features.Permissions;
using LabApi.Features.Wrappers;

namespace AdminAudit.Commands
{
    /// <summary>
    /// 服务器管理审计查询指令：audit（别名 aa / adminaudit）。
    /// 注册到 RA 管理台、服务端控制台以及玩家客户端控制台（.audit / .aa）。
    /// 支持总览、管理员列表、管理员详情、权限统计、操作记录、玩家记录、乱权检测、指令翻译、导出与重载。
    /// 支持权限分级：管理操作仅限负责人/控制台；开启 AllowPublicPlayerQuery 后，全体普通玩家可只读监督管理日志。
    /// </summary>
    [CommandHandler(typeof(RemoteAdminCommandHandler))]
    [CommandHandler(typeof(GameConsoleCommandHandler))]
    [CommandHandler(typeof(ClientCommandHandler))]
    public sealed class AuditCommand : ICommand, IUsageProvider
    {
        public string Command => "audit";
        public string[] Aliases => new[] { "aa", "adminaudit" };
        public string Description => "管理权限审计与乱权监督（极简用法：.aa / .aa l / .aa w / .aa a / .aa p / .aa t）";
        public string[] Usage => new[] { "[l|w|a|p|t|save|reload|?]" };

        public bool Execute(ArraySegment<string> arguments, ICommandSender sender, out string response)
        {
            AdminAuditPlugin plugin = AdminAuditPlugin.Instance;
            if (plugin == null || plugin.Config == null || !plugin.Config.IsEnabled)
            {
                response = "AdminAudit 插件当前未启用。";
                return false;
            }

            bool isPrivilegedViewer = HasViewPermission(sender, plugin.Config);
            bool isPublicViewer = !isPrivilegedViewer && plugin.Config.AllowPublicPlayerQuery;

            if (!isPrivilegedViewer && !isPublicViewer)
            {
                response = $"权限不足：需要权限节点 '{plugin.Config.AuditViewPermission}' 或指定审计管理组权限。";
                return false;
            }

            string[] args = arguments.Array != null && arguments.Count > 0
                ? arguments.ToArray()
                : Array.Empty<string>();

            bool hideIds = isPublicViewer && plugin.Config.PublicHideUserIds;
            int maxLimit = isPublicViewer ? Math.Max(1, plugin.Config.PublicMaxQueryLimit) : 200;

            // 直接输入 aa / .aa（无参数）：直接显示本局总览，省去记忆子指令
            if (args.Length == 0)
            {
                if (isPublicViewer && !IsPublicSubcommandAllowed("overview", plugin.Config))
                {
                    response = BuildHelpText(isPublicViewer, plugin.Config);
                    return true;
                }

                string prefix = isPublicViewer ? ".aa" : "aa";
                response = HandleOverview(plugin, hideIds) +
                           $"\n\n[快捷指令] {prefix} l (操作记录) | {prefix} w (乱权警告) | {prefix} a [名字] (管理员) | {prefix} p (权限排行) | {prefix} t <指令> (翻译) | {prefix} ? (帮助)";
                return true;
            }

            string rawSub = args[0].Trim().ToLowerInvariant();
            string canonicalSub = NormalizeSubcommand(rawSub, args.Length > 1);

            if (isPublicViewer && !IsPublicSubcommandAllowed(canonicalSub, plugin.Config))
            {
                response = $"该指令 '{rawSub}' 未对普通玩家开放。输入 .aa ? 查看可用指令。";
                return false;
            }

            switch (canonicalSub)
            {
                case "help":
                    response = BuildHelpText(isPublicViewer, plugin.Config);
                    return true;

                case "overview":
                    response = HandleOverview(plugin, hideIds);
                    return true;

                case "admins":
                    response = HandleAdmins(plugin, args, hideIds);
                    return true;

                case "admin":
                    if (args.Length < 2)
                    {
                        response = HandleAdmins(plugin, args, hideIds);
                        return true;
                    }
                    response = HandleAdminDetail(plugin, string.Join(" ", args.Skip(1)), hideIds);
                    return true;

                case "perms":
                    response = HandlePermissions(plugin);
                    return true;

                case "logs":
                    response = HandleLogs(plugin, args, hideIds, maxLimit);
                    return true;

                case "player":
                    if (args.Length < 2)
                    {
                        response = "用法：aa p <玩家昵称/ID>";
                        return false;
                    }
                    response = HandlePlayer(plugin, string.Join(" ", args.Skip(1)), hideIds);
                    return true;

                case "alerts":
                    response = HandleAlerts(plugin, args, hideIds, maxLimit);
                    return true;

                case "translate":
                    response = HandleTranslate(plugin, args.Length > 1 ? string.Join(" ", args.Skip(1)) : string.Empty);
                    return true;

                case "export":
                    if (!HasManagePermission(sender, plugin.Config))
                    {
                        response = $"权限不足：导出快照需要权限节点 '{plugin.Config.AuditManagePermission}' 或服务端控制台。";
                        return false;
                    }
                    RoundAuditSnapshot snap = plugin.Tracker.BuildSnapshot();
                    string savedPath = plugin.Storage.EnqueueSaveRoundSnapshot(snap);
                    response = $"已将本局审计快照（{snap.TotalAdminActions} 条操作，{snap.TotalAbuseAlerts} 条告警）加入异步保存队列：\n{savedPath}";
                    return true;

                case "reload":
                    if (!HasManagePermission(sender, plugin.Config))
                    {
                        response = $"权限不足：重载翻译库需要权限节点 '{plugin.Config.AuditManagePermission}' 或服务端控制台。";
                        return false;
                    }
                    plugin.Translations.Reload();
                    int discovered = plugin.Config.AutoDiscoverRegisteredCommands
                        ? plugin.Translations.DiscoverRegisteredCommands(plugin.Config.SaveAutoDiscoveredTranslations)
                        : 0;
                    response = $"已重新加载指令中文翻译库（共 {plugin.Translations.Count} 条，本次新发现 {discovered} 条）。";
                    return true;

                default:
                    response = $"未知指令 '{args[0]}'。\n\n{BuildHelpText(isPublicViewer, plugin.Config)}";
                    return false;
            }
        }

        private static string NormalizeSubcommand(string sub, bool hasExtraArgs = false)
        {
            switch (sub)
            {
                case "help":
                case "h":
                case "?":
                    return "help";
                case "overview":
                case "o":
                case "summary":
                case "总览":
                    return "overview";
                case "a":
                    return hasExtraArgs ? "admin" : "admins";
                case "admins":
                case "list":
                case "管理员列表":
                    return "admins";
                case "admin":
                case "detail":
                case "管理员详情":
                    return "admin";
                case "p":
                    return hasExtraArgs ? "player" : "perms";
                case "perms":
                case "permissions":
                case "权限统计":
                    return "perms";
                case "logs":
                case "log":
                case "l":
                case "actions":
                case "操作记录":
                    return "logs";
                case "player":
                case "玩家记录":
                    return "player";
                case "alerts":
                case "alert":
                case "w":
                case "warn":
                case "abuse":
                case "乱权检测":
                    return "alerts";
                case "translate":
                case "tr":
                case "t":
                case "指令翻译":
                    return "translate";
                case "export":
                case "save":
                    return "export";
                case "reload":
                case "r":
                    return "reload";
                default:
                    return sub;
            }
        }

        private static bool IsPublicSubcommandAllowed(string canonicalSub, AdminAuditConfig config)
        {
            if (canonicalSub == "export" || canonicalSub == "reload")
                return false;

            if (canonicalSub == "help")
                return true;

            if (config.PublicAllowedSubcommands == null)
                return false;

            return config.PublicAllowedSubcommands.Any(s =>
                NormalizeSubcommand((s ?? string.Empty).Trim().ToLowerInvariant()) == canonicalSub);
        }

        private static string FormatId(string userId, bool hideIds)
        {
            return hideIds ? string.Empty : $" ({userId})";
        }

        private static string HandleOverview(AdminAuditPlugin plugin, bool hideIds)
        {
            RoundOverviewSummary s = plugin.Tracker.GetOverview(plugin.Config);
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== 本局管理权限审计总览 (Round: {s.RoundId}) ===");
            sb.AppendLine($"玩家统计：当前在线 {s.OnlinePlayerCount} 人 | 本局累计 {s.TotalPlayersSeen} 人");
            sb.AppendLine($"管理团队：当前在线 {s.OnlineAdminCount} 人 | 本局累计 {s.TotalAdminsSeen} 人 | 已使用权限 {s.ActiveAdminCount} 人 | 未使用权限 {s.IdleAdminCount} 人");
            sb.AppendLine($"操作统计：总计 {s.TotalActions} 次（成功 {s.SuccessfulActions} / 失败 {s.FailedActions}）| 高风险操作 {s.HighRiskActions} 次 | 未采集权限节点 {s.UncollectedPermissionActions} 次");
            sb.AppendLine($"乱权监测：总告警 {s.TotalAlerts} 条（高风险 {s.HighRiskAlerts} / 中风险 {s.MediumRiskAlerts} / 低风险 {s.LowRiskAlerts}）");

            if (s.TopAdmin != null)
            {
                sb.AppendLine($"最活跃管理员：{s.TopAdmin.Nickname}{FormatId(s.TopAdmin.UserId, hideIds)} [{s.TopAdmin.GroupName}] - {s.TopAdmin.TotalActions} 次操作，实际使用 {s.TopAdmin.UsedPermissionCounts.Count} 种权限");
            }

            if (s.IdleAdmins.Count > 0)
            {
                sb.AppendLine($"本局未使用任何管理权限的管理员 ({s.IdleAdmins.Count})：{string.Join("、", s.IdleAdmins.Select(a => $"{a.Nickname}[{a.GroupName}]"))}");
            }

            if (s.AbnormalFrequencyAdmins.Count > 0)
            {
                sb.AppendLine($"需重点关注/频率异常管理员 ({s.AbnormalFrequencyAdmins.Count})：");
                foreach (AdminRoundProfile a in s.AbnormalFrequencyAdmins.Take(5))
                {
                    sb.AppendLine($"  - {a.Nickname}{FormatId(a.UserId, hideIds)} [{a.GroupName}] | 操作 {a.TotalActions} 次 | 告警 {a.AlertCount} 条 | 风险累计 {a.CumulativeRiskScore:F1}");
                }
            }

            if (s.TopPermissions.Count > 0)
            {
                sb.AppendLine("高频实际使用权限排行 Top 5：");
                foreach (PermissionRankItem p in s.TopPermissions.Take(5))
                {
                    sb.AppendLine($"  - {p.PermissionNode}：{p.UsageCount} 次（涉及 {p.DistinctAdminCount} 名管理员）");
                }
            }

            return sb.ToString().TrimEnd();
        }

        private static string HandleAdmins(AdminAuditPlugin plugin, string[] args, bool hideIds)
        {
            bool onlineOnly = args.Any(a => a.Equals("--online", StringComparison.OrdinalIgnoreCase) || a.Equals("online", StringComparison.OrdinalIgnoreCase));
            bool activeOnly = args.Any(a => a.Equals("--active", StringComparison.OrdinalIgnoreCase) || a.Equals("active", StringComparison.OrdinalIgnoreCase));

            List<AdminRoundProfile> admins = plugin.Tracker.GetAdmins(onlineOnly, activeOnly);
            if (admins.Count == 0)
                return "当前筛选条件下没有管理员记录。";

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== 管理员列表（共 {admins.Count} 人）===");
            foreach (AdminRoundProfile a in admins)
            {
                string status = a.IsOnline ? "在线" : "离线";
                string usedSummary = a.UsedPermissionCounts.Count > 0
                    ? string.Join(", ", a.UsedPermissionCounts.OrderByDescending(k => k.Value).Take(4).Select(k => $"{k.Key}×{k.Value}"))
                    : "本局未使用权限";
                sb.AppendLine($"- [{status}] {a.Nickname}{FormatId(a.UserId, hideIds)} | 组: {a.GroupName} | 操作: {a.TotalActions} | 涉及玩家: {a.AffectedPlayerIds.Count} | 告警: {a.AlertCount}");
                sb.AppendLine($"  实际使用权限({a.UsedPermissionCounts.Count}/{a.OwnedPermissions.Count}拥有): {usedSummary}");
            }
            return sb.ToString().TrimEnd();
        }

        private static string HandleAdminDetail(AdminAuditPlugin plugin, string query, bool hideIds)
        {
            AdminRoundProfile admin = plugin.Tracker.FindAdmin(query);
            if (admin == null)
                return $"未找到匹配 '{query}' 的本局管理员记录。";

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== 管理员详情：{admin.Nickname}{FormatId(admin.UserId, hideIds)} ===");
            sb.AppendLine($"状态：{(admin.IsOnline ? "在线" : "离线")} | 权限组：{admin.GroupName} | 涉及玩家数：{admin.AffectedPlayerIds.Count}");
            sb.AppendLine($"操作次数：总计 {admin.TotalActions}（成功 {admin.SuccessfulActions} / 失败 {admin.FailedActions}）| 高风险：{admin.HighRiskActions} | 乱权告警：{admin.AlertCount} | 风险分：{admin.CumulativeRiskScore:F1}");

            sb.AppendLine($"[本局实际使用过的权限]（共 {admin.UsedPermissionCounts.Count} 项，未采集权限操作 {admin.UncollectedPermissionActions} 次）：");
            if (admin.UsedPermissionCounts.Count == 0)
            {
                sb.AppendLine("  （本局尚未实际使用任何已映射管理权限）");
            }
            else
            {
                foreach (var kvp in admin.UsedPermissionCounts.OrderByDescending(k => k.Value))
                {
                    sb.AppendLine($"  - {kvp.Key}：{kvp.Value} 次");
                }
            }

            sb.AppendLine($"[管理员拥有的权限快照]（共 {admin.OwnedPermissions.Count} 项，仅作参照，未使用的不计入已使用）：");
            if (admin.OwnedPermissions.Count == 0)
            {
                sb.AppendLine("  （无快照）");
            }
            else
            {
                sb.AppendLine($"  {string.Join(", ", admin.OwnedPermissions.OrderBy(x => x).Take(20))}{(admin.OwnedPermissions.Count > 20 ? $" ... 等共 {admin.OwnedPermissions.Count} 项" : string.Empty)}");
            }

            List<AdminActionRecord> recent = plugin.Tracker.QueryActions(adminFilter: admin.UserId, limit: 10);
            if (recent.Count > 0)
            {
                sb.AppendLine("最近 10 条操作记录：");
                foreach (AdminActionRecord r in recent)
                {
                    string targetStr = r.Targets.Count > 0 ? string.Join(",", r.Targets.Select(t => t.Nickname)) : "无/未识别";
                    string permStr = r.PermissionCaptureState == PermissionCaptureState.Uncollected ? "[未采集]" : r.PermissionNode;
                    sb.AppendLine($"  [{r.TimestampUtc.ToLocalTime():HH:mm:ss}] {r.CommandName}({r.ChineseName}) | 权限:{permStr} | 目标:{targetStr} | {(r.Succeeded ? "成功" : "失败")}");
                }
            }

            return sb.ToString().TrimEnd();
        }

        private static string HandlePermissions(AdminAuditPlugin plugin)
        {
            List<PermissionRankItem> ranks = plugin.Tracker.GetPermissionRankings();
            if (ranks.Count == 0)
                return "本局暂无任何管理权限使用记录。";

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== 本局权限节点实际使用排行（共 {ranks.Count} 项）===");
            int idx = 1;
            foreach (PermissionRankItem item in ranks)
            {
                sb.AppendLine($"{idx++}. {item.PermissionNode} | 使用次数：{item.UsageCount} | 涉及管理员：{item.DistinctAdminCount} 人");
            }
            return sb.ToString().TrimEnd();
        }

        private static string HandleLogs(AdminAuditPlugin plugin, string[] args, bool hideIds, int maxLimit)
        {
            string adminFilter = null;
            string playerFilter = null;
            string permFilter = null;
            bool highRiskOnly = false;
            int limit = Math.Min(20, maxLimit);

            for (int i = 1; i < args.Length; i++)
            {
                string token = args[i];
                if (token.StartsWith("admin=", StringComparison.OrdinalIgnoreCase))
                    adminFilter = token.Substring(6);
                else if (token.StartsWith("player=", StringComparison.OrdinalIgnoreCase))
                    playerFilter = token.Substring(7);
                else if (token.StartsWith("perm=", StringComparison.OrdinalIgnoreCase))
                    permFilter = token.Substring(5);
                else if (token.StartsWith("limit=", StringComparison.OrdinalIgnoreCase) && int.TryParse(token.Substring(6), out int parsedLimit))
                    limit = Math.Min(Math.Max(1, parsedLimit), maxLimit);
                else if (token.Equals("highrisk", StringComparison.OrdinalIgnoreCase) ||
                         token.Equals("--highrisk", StringComparison.OrdinalIgnoreCase) ||
                         token.Equals("high", StringComparison.OrdinalIgnoreCase))
                    highRiskOnly = true;
                else if (int.TryParse(token, out int directLimit))
                    limit = Math.Min(Math.Max(1, directLimit), maxLimit);
                else if (string.IsNullOrEmpty(adminFilter))
                    adminFilter = token;
            }

            List<AdminActionRecord> logs = plugin.Tracker.QueryActions(adminFilter, playerFilter, permFilter, highRiskOnly, limit);
            if (logs.Count == 0)
                return "未查询到符合条件的操作记录。";

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== 本局管理操作记录（显示最新 {logs.Count} 条）===");
            foreach (AdminActionRecord r in logs)
            {
                string targets = r.Targets.Count > 0 ? string.Join(",", r.Targets.Select(t => $"{t.Nickname}{(t.IsSelf ? "[自己]" : string.Empty)}")) : "无/未识别";
                string perm = r.PermissionCaptureState == PermissionCaptureState.Uncollected ? "[未采集]" : r.PermissionNode;
                string riskTag = r.IsHighRisk ? "[高危]" : string.Empty;
                sb.AppendLine($"[{r.TimestampUtc.ToLocalTime():HH:mm:ss}] {riskTag}{r.AdminNickname}({r.AdminGroupName}) -> {r.FullCommandText}");
                sb.AppendLine($"  中文: {r.ChineseName} | 权限: {perm} | 目标: {targets} | 结果: {(r.Succeeded ? "成功" : "失败")}");
            }
            return sb.ToString().TrimEnd();
        }

        private static string HandlePlayer(AdminAuditPlugin plugin, string query, bool hideIds)
        {
            PlayerRoundRecord p = plugin.Tracker.FindPlayer(query);
            if (p == null)
                return $"未找到匹配 '{query}' 的本局玩家记录。";

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== 玩家记录：{p.Nickname}{FormatId(p.UserId, hideIds)} ===");
            sb.AppendLine($"状态：{(p.IsOnline ? "在线" : "离线")} | 最近ID：{p.LastPlayerId} | 进服 {p.JoinCount} 次 / 离服 {p.LeaveCount} 次");
            sb.AppendLine($"被管理操作涉及次数：{p.AdminActionInvolvementCount} | 处罚记录数：{p.Punishments.Count}");

            if (p.Punishments.Count > 0)
            {
                sb.AppendLine("处罚记录：");
                foreach (PlayerPunishmentRecord pun in p.Punishments)
                {
                    string dur = pun.DurationSeconds > 0 ? $" 时长:{pun.DurationSeconds}s" : string.Empty;
                    string reason = string.IsNullOrWhiteSpace(pun.Reason) ? "无原因" : pun.Reason;
                    sb.AppendLine($"  [{pun.TimestampUtc.ToLocalTime():HH:mm:ss}] {pun.PunishmentType}{dur} | 执行者: {pun.IssuerNickname} | 原因: {reason}");
                }
            }

            List<AdminActionRecord> actions = plugin.Tracker.QueryActions(playerFilter: p.UserId, limit: 15);
            if (actions.Count > 0)
            {
                sb.AppendLine("涉及的管理操作（最新 15 条）：");
                foreach (AdminActionRecord a in actions)
                {
                    sb.AppendLine($"  [{a.TimestampUtc.ToLocalTime():HH:mm:ss}] {a.AdminNickname} -> {a.CommandName}({a.ChineseName}) | 参数: {a.RawArguments} | {(a.Succeeded ? "成功" : "失败")}");
                }
            }

            return sb.ToString().TrimEnd();
        }

        private static string HandleAlerts(AdminAuditPlugin plugin, string[] args, bool hideIds, int maxLimit)
        {
            string adminFilter = null;
            RiskLevel? minRisk = null;
            int limit = Math.Min(20, maxLimit);

            for (int i = 1; i < args.Length; i++)
            {
                string token = args[i];
                if (token.StartsWith("admin=", StringComparison.OrdinalIgnoreCase))
                    adminFilter = token.Substring(6);
                else if (token.StartsWith("risk=", StringComparison.OrdinalIgnoreCase) &&
                         Enum.TryParse(token.Substring(5), true, out RiskLevel parsedRisk))
                    minRisk = parsedRisk;
                else if (token.StartsWith("limit=", StringComparison.OrdinalIgnoreCase) && int.TryParse(token.Substring(6), out int parsedLimit))
                    limit = Math.Min(Math.Max(1, parsedLimit), maxLimit);
                else if (Enum.TryParse(token, true, out RiskLevel directRisk))
                    minRisk = directRisk;
                else if (int.TryParse(token, out int directLimit))
                    limit = Math.Min(Math.Max(1, directLimit), maxLimit);
                else if (string.IsNullOrEmpty(adminFilter))
                    adminFilter = token;
            }

            List<AbuseAlertRecord> alerts = plugin.Tracker.QueryAlerts(adminFilter, minRisk, limit);
            if (alerts.Count == 0)
                return "本局暂无符合条件的疑似滥权告警记录。";

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== 疑似滥用权限（乱权）监测报告（共 {alerts.Count} 条）===");
            sb.AppendLine("注：以下记录为规则引擎自动留存的异常证据，最终定性由服务器负责人裁定。");
            foreach (AbuseAlertRecord a in alerts)
            {
                string riskCn = a.RiskLevel switch
                {
                    RiskLevel.High => "高风险",
                    RiskLevel.Medium => "中风险",
                    _ => "低风险"
                };
                string involved = a.InvolvedPlayers.Count > 0 ? string.Join(", ", a.InvolvedPlayers.Take(5)) : "无明确目标玩家";
                sb.AppendLine($"[{a.TimestampUtc.ToLocalTime():HH:mm:ss}] [{riskCn} | 评分:{a.RiskScore:F1}] {a.AdminNickname}{FormatId(a.AdminUserId, hideIds)} [{a.AdminGroupName}]");
                sb.AppendLine($"  异常类型: {a.RuleDisplayName} | 指令: {a.CommandName}({a.ChineseCommandName}) | 权限: {a.PermissionNode}");
                sb.AppendLine($"  触发原因: {a.TriggerReason}");
                sb.AppendLine($"  涉及玩家: {involved} | 证据记录数: {a.EvidenceRecordIds.Count}");
            }
            return sb.ToString().TrimEnd();
        }

        private static string HandleTranslate(AdminAuditPlugin plugin, string keyword)
        {
            List<CommandTranslationEntry> list = plugin.Translations.Search(keyword);
            if (list.Count == 0)
                return $"未找到匹配 '{keyword}' 的指令翻译条目。";

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== 管理指令中文翻译库（匹配 {list.Count} 条，最多显示 25 条）===");
            foreach (CommandTranslationEntry e in list.Take(25))
            {
                string zh = string.IsNullOrWhiteSpace(e.ChineseName) ? "[未配置中文名]" : e.ChineseName;
                string perm = string.IsNullOrWhiteSpace(e.PermissionNode) ? "[未映射权限]" : e.PermissionNode;
                string aliases = e.Aliases != null && e.Aliases.Count > 0 ? $" (别名: {string.Join("/", e.Aliases)})" : string.Empty;
                sb.AppendLine($"- {e.Command}{aliases} => {zh} | 权限: {perm}");
                if (!string.IsNullOrWhiteSpace(e.Description))
                    sb.AppendLine($"  说明: {e.Description}{(string.IsNullOrWhiteSpace(e.Usage) ? string.Empty : $" | 用法: {e.Usage}")}");
            }
            return sb.ToString().TrimEnd();
        }

        private static bool HasViewPermission(ICommandSender sender, AdminAuditConfig config)
        {
            if (sender == null)
                return false;

            if (!Player.TryGet(sender, out Player player) || player == null || player.IsHost)
                return config.AllowServerConsoleQuery;

            if (!string.IsNullOrWhiteSpace(config.AuditViewPermission) &&
                PermissionsManager.HasPermission(player, config.AuditViewPermission))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(config.AuditManagePermission) &&
                PermissionsManager.HasPermission(player, config.AuditManagePermission))
            {
                return true;
            }

            string groupName = AuditTrackerService.GetAdminGroupName(player);
            if (config.AllowedAuditGroups != null &&
                config.AllowedAuditGroups.Any(g => g.Equals(groupName, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            return false;
        }

        private static bool HasManagePermission(ICommandSender sender, AdminAuditConfig config)
        {
            if (sender == null)
                return false;

            if (!Player.TryGet(sender, out Player player) || player == null || player.IsHost)
                return config.AllowServerConsoleQuery;

            if (!string.IsNullOrWhiteSpace(config.AuditManagePermission) &&
                PermissionsManager.HasPermission(player, config.AuditManagePermission))
            {
                return true;
            }

            string groupName = AuditTrackerService.GetAdminGroupName(player);
            return groupName.Equals("owner", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildHelpText(bool isPublicViewer, AdminAuditConfig config)
        {
            string p = isPublicViewer ? ".aa" : "aa";
            List<string> lines = new List<string>
            {
                isPublicViewer ? "=== 管理监督极简指令（客户端控制台输入） ===" : "=== AdminAudit 极简指令 ===",
                $"{p}                - 本局总览",
                $"{p} l [名字/条数]   - 操作记录（如 {p} l / {p} l 小明 / {p} l 10）",
                $"{p} w [high/名字]   - 乱权警告（如 {p} w / {p} w high）",
                $"{p} a [名字]        - 管理员列表 / 查指定管理员详情",
                $"{p} p [玩家名]      - 权限使用排行" + (isPublicViewer ? string.Empty : " / 查指定玩家记录"),
                $"{p} t [指令]        - 查指令中文意思（如 {p} t fc）"
            };

            if (!isPublicViewer)
            {
                lines.Add($"{p} save            - 手动导出本局 JSON");
                lines.Add($"{p} reload          - 重载翻译库");
            }

            return string.Join("\n", lines);
        }
    }
}
