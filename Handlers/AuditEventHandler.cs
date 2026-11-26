using System;
using System.Collections.Generic;
using System.Linq;
using AdminAudit.Configuration;
using AdminAudit.Models;
using AdminAudit.Services;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Arguments.ServerEvents;
using LabApi.Events.Handlers;
using LabApi.Features.Console;
using LabApi.Features.Enums;
using LabApi.Features.Wrappers;

namespace AdminAudit.Handlers
{
    /// <summary>
    /// 统一管理 LabAPI 事件订阅与解绑（防重复订阅、不修改原有指令执行逻辑）。
    /// </summary>
    public sealed class AuditEventHandler
    {
        private readonly AdminAuditPlugin _plugin;
        private bool _subscribed;
        private bool _currentRoundSaved;

        public AuditEventHandler(AdminAuditPlugin plugin)
        {
            _plugin = plugin;
        }

        public void Subscribe()
        {
            if (_subscribed)
                return;

            ServerEvents.WaitingForPlayers += OnWaitingForPlayers;
            ServerEvents.RoundEnded += OnRoundEnded;
            ServerEvents.CommandExecuted += OnCommandExecuted;

            PlayerEvents.Joined += OnPlayerJoined;
            PlayerEvents.Left += OnPlayerLeft;
            PlayerEvents.GroupChanged += OnPlayerGroupChanged;
            PlayerEvents.Kicked += OnPlayerKicked;
            PlayerEvents.Banned += OnPlayerBanned;

            _subscribed = true;
        }

        public void Unsubscribe()
        {
            if (!_subscribed)
                return;

            ServerEvents.WaitingForPlayers -= OnWaitingForPlayers;
            ServerEvents.RoundEnded -= OnRoundEnded;
            ServerEvents.CommandExecuted -= OnCommandExecuted;

            PlayerEvents.Joined -= OnPlayerJoined;
            PlayerEvents.Left -= OnPlayerLeft;
            PlayerEvents.GroupChanged -= OnPlayerGroupChanged;
            PlayerEvents.Kicked -= OnPlayerKicked;
            PlayerEvents.Banned -= OnPlayerBanned;

            _subscribed = false;
        }

        public void SaveCurrentRoundIfNeeded()
        {
            if (_currentRoundSaved || _plugin.Tracker == null || _plugin.Storage == null)
                return;

            RoundAuditSnapshot snapshot = _plugin.Tracker.BuildSnapshot();
            if (snapshot.TotalAdminActions == 0 && snapshot.TotalPlayersSeen == 0 && snapshot.TotalAbuseAlerts == 0)
                return;

            string path = _plugin.Storage.EnqueueSaveRoundSnapshot(snapshot);
            _currentRoundSaved = true;

            if (_plugin.Config.Debug)
                Logger.Debug($"[AdminAudit] 已将本局审计快照加入异步保存队列：{path}");
        }

        private void OnWaitingForPlayers()
        {
            try
            {
                AdminAuditConfig cfg = _plugin.Config;
                if (cfg == null || !cfg.IsEnabled)
                    return;

                if (cfg.AutoDiscoverRegisteredCommands && _plugin.Translations != null)
                {
                    int discovered = _plugin.Translations.DiscoverRegisteredCommands(cfg.SaveAutoDiscoveredTranslations);
                    if (discovered > 0 && cfg.Debug)
                        Logger.Debug($"[AdminAudit] 新回合扫描并收录了 {discovered} 条已注册指令。");
                }

                if (cfg.AutoSaveOnRoundEnd && !_currentRoundSaved)
                {
                    SaveCurrentRoundIfNeeded();
                }

                if (cfg.ResetOnNewRound)
                {
                    _plugin.Tracker?.ResetRound(seedOnlinePlayers: true);
                    _plugin.AbuseDetector?.ResetRound();
                    _currentRoundSaved = false;
                    _plugin.Storage?.EnqueueCleanupExpiredArchives();

                    if (cfg.Debug)
                        Logger.Debug($"[AdminAudit] 已重置新回合审计统计（RoundId={_plugin.Tracker?.CurrentRoundId}）。");
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[AdminAudit] OnWaitingForPlayers 处理异常：{ex}");
            }
        }

        private void OnRoundEnded(RoundEndedEventArgs ev)
        {
            try
            {
                AdminAuditConfig cfg = _plugin.Config;
                if (cfg == null || !cfg.IsEnabled || !cfg.AutoSaveOnRoundEnd)
                    return;

                SaveCurrentRoundIfNeeded();
            }
            catch (Exception ex)
            {
                Logger.Error($"[AdminAudit] OnRoundEnded 处理异常：{ex}");
            }
        }

        private void OnPlayerJoined(PlayerJoinedEventArgs ev)
        {
            try
            {
                if (_plugin.Config == null || !_plugin.Config.IsEnabled || !_plugin.Config.EnableAudit)
                    return;

                _plugin.Tracker?.TrackPlayerJoined(ev.Player);
            }
            catch (Exception ex)
            {
                Logger.Error($"[AdminAudit] OnPlayerJoined 处理异常：{ex}");
            }
        }

        private void OnPlayerLeft(PlayerLeftEventArgs ev)
        {
            try
            {
                if (_plugin.Config == null || !_plugin.Config.IsEnabled || !_plugin.Config.EnableAudit)
                    return;

                _plugin.Tracker?.TrackPlayerLeft(ev.Player);
            }
            catch (Exception ex)
            {
                Logger.Error($"[AdminAudit] OnPlayerLeft 处理异常：{ex}");
            }
        }

        private void OnPlayerGroupChanged(PlayerGroupChangedEventArgs ev)
        {
            try
            {
                if (_plugin.Config == null || !_plugin.Config.IsEnabled || !_plugin.Config.EnableAudit)
                    return;

                _plugin.Tracker?.TrackPlayerGroupChanged(ev.Player);
            }
            catch (Exception ex)
            {
                Logger.Error($"[AdminAudit] OnPlayerGroupChanged 处理异常：{ex}");
            }
        }

        private void OnPlayerKicked(PlayerKickedEventArgs ev)
        {
            try
            {
                if (_plugin.Config == null || !_plugin.Config.IsEnabled || !_plugin.Config.EnableAudit)
                    return;

                if (ev.Player == null)
                    return;

                string targetId = AuditTrackerService.GetStableUserId(ev.Player);
                string targetNick = AuditTrackerService.GetDisplayNickname(ev.Player, targetId);
                string issuerId = ev.Issuer != null ? AuditTrackerService.GetStableUserId(ev.Issuer) : "SERVER_CONSOLE";
                string issuerNick = ev.Issuer != null ? AuditTrackerService.GetDisplayNickname(ev.Issuer, issuerId) : "ServerConsole";

                _plugin.Tracker?.RecordPunishmentEvent(
                    targetId,
                    targetNick,
                    ev.Player.PlayerId,
                    "Kick",
                    issuerId,
                    issuerNick,
                    ev.Reason,
                    0,
                    "kick");
            }
            catch (Exception ex)
            {
                Logger.Error($"[AdminAudit] OnPlayerKicked 处理异常：{ex}");
            }
        }

        private void OnPlayerBanned(PlayerBannedEventArgs ev)
        {
            try
            {
                if (_plugin.Config == null || !_plugin.Config.IsEnabled || !_plugin.Config.EnableAudit)
                    return;

                string targetId = ev.Player != null
                    ? AuditTrackerService.GetStableUserId(ev.Player)
                    : (ev.PlayerId ?? string.Empty);

                if (string.IsNullOrWhiteSpace(targetId))
                    return;

                string targetNick = ev.Player != null
                    ? AuditTrackerService.GetDisplayNickname(ev.Player, targetId)
                    : targetId;
                int pid = ev.Player?.PlayerId ?? 0;

                string issuerId = ev.Issuer != null ? AuditTrackerService.GetStableUserId(ev.Issuer) : "SERVER_CONSOLE";
                string issuerNick = ev.Issuer != null ? AuditTrackerService.GetDisplayNickname(ev.Issuer, issuerId) : "ServerConsole";

                _plugin.Tracker?.RecordPunishmentEvent(
                    targetId,
                    targetNick,
                    pid,
                    "Ban",
                    issuerId,
                    issuerNick,
                    ev.Reason,
                    ev.Duration,
                    "ban");
            }
            catch (Exception ex)
            {
                Logger.Error($"[AdminAudit] OnPlayerBanned 处理异常：{ex}");
            }
        }

        private void OnCommandExecuted(CommandExecutedEventArgs ev)
        {
            try
            {
                AdminAuditConfig cfg = _plugin.Config;
                if (cfg == null || !cfg.IsEnabled || !cfg.EnableAudit || ev == null)
                    return;

                // 忽略配置中的无审计价值指令（如查询审计自身）
                string rawCmdName = (ev.CommandName ?? ev.Command?.Command ?? string.Empty).Trim().ToLowerInvariant();
                string canonicalFromInstance = (ev.Command?.Command ?? rawCmdName).Trim().ToLowerInvariant();

                if (string.IsNullOrEmpty(rawCmdName))
                    return;

                if (cfg.IgnoredCommands != null &&
                    (cfg.IgnoredCommands.Any(c => c.Equals(rawCmdName, StringComparison.OrdinalIgnoreCase)) ||
                     cfg.IgnoredCommands.Any(c => c.Equals(canonicalFromInstance, StringComparison.OrdinalIgnoreCase))))
                {
                    return;
                }

                // 判断执行者身份
                Player actor = null;
                if (ev.Sender != null)
                {
                    Player.TryGet(ev.Sender, out actor);
                }

                bool isConsole = actor == null || actor.IsHost || ev.CommandType == CommandType.Console;
                if (isConsole && !cfg.RecordServerConsoleActions)
                    return;

                // 客户端控制台（.命令）仅审计管理员执行的指令，避免记录普通玩家指令
                if (!isConsole && ev.CommandType == CommandType.Client)
                {
                    if (!cfg.RecordClientCommandsFromAdmins || !AuditTrackerService.IsAdminPlayer(actor))
                        return;
                }

                // 若在 RA 渠道但不是管理员（理论上会被原版拒绝），仍只在具有管理身份时纳入管理员审计
                if (!isConsole && !AuditTrackerService.IsAdminPlayer(actor))
                    return;

                CommandTranslationEntry translation = _plugin.Translations.Resolve(rawCmdName, ev.Command);
                string canonicalCmd = string.IsNullOrWhiteSpace(translation.Command) ? canonicalFromInstance : translation.Command;

                string[] argsArray = ev.Arguments.Array != null && ev.Arguments.Count > 0
                    ? ev.Arguments.ToArray()
                    : Array.Empty<string>();

                string rawArgsText = argsArray.Length > 0 ? string.Join(" ", argsArray) : string.Empty;
                string fullCmdText = string.IsNullOrEmpty(rawArgsText) ? rawCmdName : $"{rawCmdName} {rawArgsText}";

                List<TargetPlayerInfo> targets = TargetResolver.ResolveTargets(argsArray, translation, actor, out bool targetsResolved);
                string reasonText = TargetResolver.ExtractReason(argsArray, translation, out bool hasExplicitReason);

                // 确定权限采集状态：绝不伪造未映射指令的权限节点
                PermissionCaptureState captureState = !string.IsNullOrWhiteSpace(translation.PermissionNode)
                    ? PermissionCaptureState.Mapped
                    : PermissionCaptureState.Uncollected;

                double riskWeight = ResolveRiskWeight(canonicalCmd, translation, cfg.AbuseDetection);

                AdminActionRecord record = new AdminActionRecord
                {
                    TimestampUtc = DateTime.UtcNow,
                    AdminUserId = isConsole ? "SERVER_CONSOLE" : AuditTrackerService.GetStableUserId(actor),
                    AdminNickname = isConsole ? "ServerConsole" : AuditTrackerService.GetDisplayNickname(actor, actor.UserId),
                    AdminGroupName = isConsole ? "console" : AuditTrackerService.GetAdminGroupName(actor),
                    IsServerConsole = isConsole,

                    CommandChannel = ev.CommandType.ToString(),
                    CommandName = canonicalCmd,
                    RawCommandName = rawCmdName,
                    RawArguments = rawArgsText,
                    FullCommandText = fullCmdText,
                    ChineseName = string.IsNullOrWhiteSpace(translation.ChineseName) ? canonicalCmd : translation.ChineseName,
                    ChineseDescription = translation.Description ?? string.Empty,
                    HasTranslation = !string.IsNullOrWhiteSpace(translation.ChineseName),

                    PermissionNode = translation.PermissionNode ?? string.Empty,
                    PermissionCaptureState = captureState,
                    Category = translation.Category,
                    IsHighRisk = translation.IsHighRisk,
                    RiskWeight = riskWeight,

                    Targets = targets,
                    TargetsResolved = targetsResolved,
                    IsSelfTargeted = targets.Any(t => t.IsSelf),
                    Succeeded = ev.ExecutedSuccessfully,
                    ResponseSummary = Truncate(ev.Response, 180),
                    ReasonText = reasonText,
                    HasExplicitReason = hasExplicitReason
                };

                _plugin.Tracker.RecordAdminAction(record, actor);
                _plugin.Storage?.EnqueueAppendAction(record);

                if (cfg.EnablePermanentTextLog)
                {
                    _plugin.Storage?.EnqueuePermanentActionLog(record, Server.Port, _plugin.Tracker.RoundStartedUtc);
                }

                // 若为处罚类指令且成功，补充玩家处罚记录（防止某些仅文本触发的处罚未走 Kick/Ban 事件，例如 mute / jail）
                if (record.Succeeded && record.Targets.Count > 0 &&
                    (canonicalCmd == "mute" || canonicalCmd == "imute" || canonicalCmd == "jail"))
                {
                    foreach (TargetPlayerInfo t in record.Targets)
                    {
                        _plugin.Tracker.RecordPunishmentEvent(
                            t.UserId, t.Nickname, t.PlayerId,
                            canonicalCmd.ToUpperInvariant(),
                            record.AdminUserId, record.AdminNickname,
                            record.ReasonText, 0, canonicalCmd);
                    }
                }

                // 执行滥权检测
                if (cfg.AbuseDetection != null && cfg.AbuseDetection.Enabled && _plugin.AbuseDetector != null)
                {
                    List<AbuseAlertRecord> alerts = _plugin.AbuseDetector.Evaluate(record, _plugin.Tracker, cfg);
                    if (alerts.Count > 0)
                    {
                        _plugin.Tracker.RecordAlerts(alerts);
                        foreach (AbuseAlertRecord alert in alerts)
                        {
                            _plugin.Storage?.EnqueueAppendAlert(alert);

                            if (cfg.EnablePermanentTextLog && cfg.PermanentLogIncludeAlerts)
                            {
                                _plugin.Storage?.EnqueuePermanentAlertLog(alert, Server.Port, _plugin.Tracker.RoundStartedUtc);
                            }

                            if (cfg.LogHighRiskAlertsToConsole && alert.RiskLevel == RiskLevel.High)
                            {
                                Logger.Warn($"[AdminAudit][高风险疑似乱权] 管理员={alert.AdminNickname}({alert.AdminUserId}) 规则={alert.RuleDisplayName} 原因={alert.TriggerReason}");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[AdminAudit] OnCommandExecuted 处理异常：{ex}");
            }
        }

        private static double ResolveRiskWeight(string cmd, CommandTranslationEntry entry, AbuseDetectionConfig rules)
        {
            if (rules?.CommandRiskWeightOverrides != null)
            {
                foreach (var kvp in rules.CommandRiskWeightOverrides)
                {
                    if (kvp.Key.Equals(cmd, StringComparison.OrdinalIgnoreCase))
                        return kvp.Value;
                }
            }

            if (rules?.CategoryRiskWeights != null)
            {
                string catName = entry.Category.ToString();
                if (rules.CategoryRiskWeights.TryGetValue(catName, out double catWeight))
                    return Math.Max(catWeight, entry.DefaultRiskWeight);
            }

            return entry.DefaultRiskWeight;
        }

        private static string Truncate(string text, int maxLen)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            string singleLine = text.Replace("\r", " ").Replace("\n", " ").Trim();
            return singleLine.Length <= maxLen ? singleLine : singleLine.Substring(0, maxLen) + "...";
        }
    }
}
