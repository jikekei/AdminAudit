using System;
using System.Collections.Generic;
using System.Linq;
using AdminAudit.Configuration;
using AdminAudit.Models;

namespace AdminAudit.Services
{
    /// <summary>
    /// 独立的管理员滥用权限（乱权）监测引擎。
    /// 采用可配置规则、滑动时间窗口、风险评分与冷却机制，保留完整证据链，由服务器负责人最终裁定。
    /// </summary>
    public sealed class AbuseDetectionService
    {
        private readonly object _cooldownSync = new object();
        private readonly Dictionary<string, DateTime> _ruleCooldowns = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        public void ResetRound()
        {
            lock (_cooldownSync)
            {
                _ruleCooldowns.Clear();
            }
        }

        public List<AbuseAlertRecord> Evaluate(
            AdminActionRecord currentAction,
            AuditTrackerService tracker,
            AdminAuditConfig config)
        {
            List<AbuseAlertRecord> alerts = new List<AbuseAlertRecord>();

            if (currentAction == null || tracker == null || config == null || config.AbuseDetection == null || !config.AbuseDetection.Enabled)
                return alerts;

            // 服务端控制台操作不参与管理员乱权判定
            if (currentAction.IsServerConsole)
                return alerts;

            // 检查白名单管理员 / 白名单权限组（审计仍记录，仅跳过乱权告警）
            if (IsWhitelisted(currentAction, config))
                return alerts;

            AbuseDetectionConfig rules = config.AbuseDetection;
            DateTime now = currentAction.TimestampUtc;

            // 一次获取最大窗口内的该管理员操作历史，减少重复遍历
            int maxWindow = new[]
            {
                rules.FrequentKickWindowSeconds,
                rules.FrequentBanWindowSeconds,
                rules.NoReasonPunishmentWindowSeconds,
                rules.FrequentForceClassWindowSeconds,
                rules.FrequentGameplayAlterWindowSeconds,
                rules.RepeatedTargetWindowSeconds,
                rules.SelfAbuseWindowSeconds,
                rules.OverallHighFrequencyWindowSeconds,
                rules.HighRiskBurstWindowSeconds,
                rules.MultiHighRiskDistinctWindowSeconds,
                rules.RepeatedSamePermissionWindowSeconds,
                rules.SuspiciousCombos?.Select(c => c.WindowSeconds).DefaultIfEmpty(60).Max() ?? 60
            }.Max();

            List<AdminActionRecord> history = tracker.GetRecentActionsByAdmin(
                currentAction.AdminUserId,
                now.AddSeconds(-Math.Max(30, maxWindow)));

            // 1. 短时间内频繁踢出玩家
            if (currentAction.CommandName.Equals("kick", StringComparison.OrdinalIgnoreCase))
            {
                List<AdminActionRecord> kicks = FilterWindow(history, now, rules.FrequentKickWindowSeconds,
                    a => a.CommandName.Equals("kick", StringComparison.OrdinalIgnoreCase));
                if (kicks.Count >= rules.FrequentKickThreshold)
                {
                    TryEmitAlert(alerts, currentAction, AbuseRuleType.FrequentKick, "短时间频繁踢出玩家",
                        kicks.Sum(a => a.RiskWeight) + 4.0, rules,
                        $"在 {rules.FrequentKickWindowSeconds} 秒内执行了 {kicks.Count} 次 kick（阈值 {rules.FrequentKickThreshold}）",
                        kicks);
                }
            }

            // 2. 短时间内频繁封禁玩家
            if (currentAction.CommandName.Equals("ban", StringComparison.OrdinalIgnoreCase) ||
                currentAction.CommandName.Equals("offlineban", StringComparison.OrdinalIgnoreCase))
            {
                List<AdminActionRecord> bans = FilterWindow(history, now, rules.FrequentBanWindowSeconds,
                    a => a.CommandName.Equals("ban", StringComparison.OrdinalIgnoreCase) ||
                         a.CommandName.Equals("offlineban", StringComparison.OrdinalIgnoreCase));
                if (bans.Count >= rules.FrequentBanThreshold)
                {
                    TryEmitAlert(alerts, currentAction, AbuseRuleType.FrequentBan, "短时间频繁封禁玩家",
                        bans.Sum(a => a.RiskWeight) + 6.0, rules,
                        $"在 {rules.FrequentBanWindowSeconds} 秒内执行了 {bans.Count} 次封禁（阈值 {rules.FrequentBanThreshold}）",
                        bans);
                }
            }

            // 3. 无明显管理原因连续处罚多名玩家
            if ((currentAction.CommandName.Equals("kick", StringComparison.OrdinalIgnoreCase) ||
                 currentAction.CommandName.Equals("ban", StringComparison.OrdinalIgnoreCase) ||
                 currentAction.CommandName.Equals("offlineban", StringComparison.OrdinalIgnoreCase)) &&
                !currentAction.HasExplicitReason)
            {
                List<AdminActionRecord> noReasonPunishments = FilterWindow(history, now, rules.NoReasonPunishmentWindowSeconds,
                    a => (a.CommandName.Equals("kick", StringComparison.OrdinalIgnoreCase) ||
                          a.CommandName.Equals("ban", StringComparison.OrdinalIgnoreCase) ||
                          a.CommandName.Equals("offlineban", StringComparison.OrdinalIgnoreCase)) &&
                         !a.HasExplicitReason);

                int distinctTargets = noReasonPunishments
                    .SelectMany(a => a.Targets ?? Enumerable.Empty<TargetPlayerInfo>())
                    .Select(t => t.UserId)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count();

                if (noReasonPunishments.Count >= rules.NoReasonPunishmentThreshold && distinctTargets >= rules.NoReasonPunishmentThreshold)
                {
                    TryEmitAlert(alerts, currentAction, AbuseRuleType.ConsecutiveNoReasonPunishment, "无明确原因连续处罚多名玩家",
                        noReasonPunishments.Sum(a => a.RiskWeight) + 6.0, rules,
                        $"在 {rules.NoReasonPunishmentWindowSeconds} 秒内无明确原因处罚了 {distinctTargets} 名玩家（共 {noReasonPunishments.Count} 次）",
                        noReasonPunishments);
                }
            }

            // 4. 频繁使用强制更换角色指令
            if (currentAction.CommandName.Equals("forceclass", StringComparison.OrdinalIgnoreCase))
            {
                List<AdminActionRecord> fcs = FilterWindow(history, now, rules.FrequentForceClassWindowSeconds,
                    a => a.CommandName.Equals("forceclass", StringComparison.OrdinalIgnoreCase));
                if (fcs.Count >= rules.FrequentForceClassThreshold)
                {
                    TryEmitAlert(alerts, currentAction, AbuseRuleType.FrequentForceClass, "频繁强制更换角色",
                        fcs.Sum(a => a.RiskWeight) + 2.0, rules,
                        $"在 {rules.FrequentForceClassWindowSeconds} 秒内执行了 {fcs.Count} 次 forceclass（阈值 {rules.FrequentForceClassThreshold}）",
                        fcs);
                }
            }

            // 5. 频繁使用传送、无敌、给予物品等玩法干预管理功能
            if (currentAction.Category == CommandCategory.GameplayAlter)
            {
                List<AdminActionRecord> alters = FilterWindow(history, now, rules.FrequentGameplayAlterWindowSeconds,
                    a => a.Category == CommandCategory.GameplayAlter);
                if (alters.Count >= rules.FrequentGameplayAlterThreshold)
                {
                    TryEmitAlert(alerts, currentAction, AbuseRuleType.FrequentGameplayAlter, "频繁使用玩法干预指令",
                        alters.Sum(a => a.RiskWeight), rules,
                        $"在 {rules.FrequentGameplayAlterWindowSeconds} 秒内执行了 {alters.Count} 次传送/无敌/刷物/治疗类指令（阈值 {rules.FrequentGameplayAlterThreshold}）",
                        alters);
                }
            }

            // 6. 对同一玩家重复执行管理操作
            if (currentAction.Targets != null && currentAction.Targets.Count > 0)
            {
                foreach (TargetPlayerInfo target in currentAction.Targets)
                {
                    if (target == null || target.IsSelf)
                        continue;

                    List<AdminActionRecord> sameTargetActions = FilterWindow(history, now, rules.RepeatedTargetWindowSeconds,
                        a => a.Targets != null && a.Targets.Any(t => t.UserId.Equals(target.UserId, StringComparison.OrdinalIgnoreCase)));

                    if (sameTargetActions.Count >= rules.RepeatedTargetThreshold)
                    {
                        TryEmitAlert(alerts, currentAction, AbuseRuleType.RepeatedTargetAction, "对同一玩家重复执行管理操作",
                            sameTargetActions.Sum(a => a.RiskWeight) + 2.0, rules,
                            $"在 {rules.RepeatedTargetWindowSeconds} 秒内对玩家 {target.Nickname}({target.UserId}) 连续执行了 {sameTargetActions.Count} 次管理操作",
                            sameTargetActions,
                            cooldownSuffix: target.UserId);
                    }
                }
            }

            // 7. 对自己执行不合理的管理操作
            if (currentAction.IsSelfTargeted &&
                rules.SelfAbuseMonitoredCommands != null &&
                rules.SelfAbuseMonitoredCommands.Any(c => c.Equals(currentAction.CommandName, StringComparison.OrdinalIgnoreCase)))
            {
                List<AdminActionRecord> selfActions = FilterWindow(history, now, rules.SelfAbuseWindowSeconds,
                    a => a.IsSelfTargeted &&
                         rules.SelfAbuseMonitoredCommands.Any(c => c.Equals(a.CommandName, StringComparison.OrdinalIgnoreCase)));

                if (selfActions.Count >= rules.SelfAbuseThreshold)
                {
                    TryEmitAlert(alerts, currentAction, AbuseRuleType.SelfTargetAbuse, "对自己执行高危/增益类管理操作",
                        selfActions.Sum(a => a.RiskWeight) + 4.0, rules,
                        $"在 {rules.SelfAbuseWindowSeconds} 秒内对自己执行了 {selfActions.Count} 次受监控指令（本次：{currentAction.CommandName}）",
                        selfActions);
                }
            }

            // 8. 超出正常管理需求的高频权限使用
            List<AdminActionRecord> overallRecent = FilterWindow(history, now, rules.OverallHighFrequencyWindowSeconds, _ => true);
            if (overallRecent.Count >= rules.OverallHighFrequencyThreshold)
            {
                TryEmitAlert(alerts, currentAction, AbuseRuleType.HighFrequencyOverall, "短时间高频使用管理权限",
                    overallRecent.Sum(a => a.RiskWeight), rules,
                    $"在 {rules.OverallHighFrequencyWindowSeconds} 秒内累计执行了 {overallRecent.Count} 次管理指令（阈值 {rules.OverallHighFrequencyThreshold}）",
                    overallRecent);
            }

            // 9. 高风险权限使用次数异常
            if (currentAction.IsHighRisk)
            {
                List<AdminActionRecord> highRiskRecent = FilterWindow(history, now, rules.HighRiskBurstWindowSeconds, a => a.IsHighRisk);
                if (highRiskRecent.Count >= rules.HighRiskBurstThreshold)
                {
                    TryEmitAlert(alerts, currentAction, AbuseRuleType.HighRiskPermissionBurst, "高风险权限短时间集中调用",
                        highRiskRecent.Sum(a => a.RiskWeight) + 3.0, rules,
                        $"在 {rules.HighRiskBurstWindowSeconds} 秒内调用高风险权限 {highRiskRecent.Count} 次（阈值 {rules.HighRiskBurstThreshold}）",
                        highRiskRecent);
                }

                // 10. 短时间内集中使用多种高权限指令
                List<AdminActionRecord> multiRecent = FilterWindow(history, now, rules.MultiHighRiskDistinctWindowSeconds, a => a.IsHighRisk);
                List<string> distinctCmds = multiRecent
                    .Select(a => a.CommandName)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (distinctCmds.Count >= rules.MultiHighRiskDistinctThreshold)
                {
                    TryEmitAlert(alerts, currentAction, AbuseRuleType.MultiHighRiskBurst, "短时间集中使用多种高权限指令",
                        multiRecent.Sum(a => a.RiskWeight) + 4.0, rules,
                        $"在 {rules.MultiHighRiskDistinctWindowSeconds} 秒内连续使用了 {distinctCmds.Count} 种不同高风险指令：{string.Join(", ", distinctCmds)}",
                        multiRecent);
                }
            }

            // 11. 使用与其管理职责明显不匹配的操作
            if (rules.GroupRestrictedCommands != null &&
                !string.IsNullOrWhiteSpace(currentAction.AdminGroupName))
            {
                foreach (var kvp in rules.GroupRestrictedCommands)
                {
                    if (!kvp.Key.Equals(currentAction.AdminGroupName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (kvp.Value != null && kvp.Value.Any(item =>
                            item.Equals(currentAction.CommandName, StringComparison.OrdinalIgnoreCase) ||
                            (!string.IsNullOrEmpty(currentAction.PermissionNode) &&
                             item.Equals(currentAction.PermissionNode, StringComparison.OrdinalIgnoreCase))))
                    {
                        TryEmitAlert(alerts, currentAction, AbuseRuleType.RoleDutyMismatch, "操作与权限组职责不匹配",
                            Math.Max(rules.HighRiskScoreThreshold, currentAction.RiskWeight * 4.0), rules,
                            $"权限组 [{currentAction.AdminGroupName}] 执行了受限/越责指令 {currentAction.CommandName}（权限：{currentAction.PermissionNode}）",
                            new List<AdminActionRecord> { currentAction },
                            cooldownSuffix: currentAction.CommandName);
                    }
                }
            }

            // 12. 同一权限在短时间内被重复调用
            if (!string.IsNullOrWhiteSpace(currentAction.PermissionNode) &&
                currentAction.PermissionCaptureState != PermissionCaptureState.Uncollected)
            {
                List<AdminActionRecord> samePerm = FilterWindow(history, now, rules.RepeatedSamePermissionWindowSeconds,
                    a => a.PermissionNode.Equals(currentAction.PermissionNode, StringComparison.OrdinalIgnoreCase));
                if (samePerm.Count >= rules.RepeatedSamePermissionThreshold)
                {
                    TryEmitAlert(alerts, currentAction, AbuseRuleType.RepeatedSamePermission, "同一权限短时间重复调用",
                        samePerm.Sum(a => a.RiskWeight), rules,
                        $"在 {rules.RepeatedSamePermissionWindowSeconds} 秒内重复调用权限 {currentAction.PermissionNode} 共 {samePerm.Count} 次（阈值 {rules.RepeatedSamePermissionThreshold}）",
                        samePerm,
                        cooldownSuffix: currentAction.PermissionNode);
                }
            }

            // 13. 非预期的管理操作组合
            if (rules.SuspiciousCombos != null)
            {
                foreach (SuspiciousComboRule combo in rules.SuspiciousCombos)
                {
                    if (combo == null || combo.Commands == null || combo.Commands.Count < 2)
                        continue;

                    if (!combo.Commands.Any(c => c.Equals(currentAction.CommandName, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    List<AdminActionRecord> comboWindow = FilterWindow(history, now, combo.WindowSeconds,
                        a => combo.Commands.Any(c => c.Equals(a.CommandName, StringComparison.OrdinalIgnoreCase)));

                    bool allPresent = combo.Commands.All(req =>
                        comboWindow.Any(a => a.CommandName.Equals(req, StringComparison.OrdinalIgnoreCase)));

                    if (allPresent)
                    {
                        RiskLevel? forcedLevel = ParseRiskLevel(combo.RiskLevel);
                        TryEmitAlert(alerts, currentAction, AbuseRuleType.SuspiciousCommandCombo, $"可疑指令组合：{combo.Name}",
                            combo.RiskScore, rules,
                            $"在 {combo.WindowSeconds} 秒内触发组合 [{string.Join(" + ", combo.Commands)}]",
                            comboWindow,
                            cooldownSuffix: combo.Name,
                            forcedRiskLevel: forcedLevel);
                    }
                }
            }

            return alerts;
        }

        private void TryEmitAlert(
            List<AbuseAlertRecord> output,
            AdminActionRecord triggerAction,
            AbuseRuleType ruleType,
            string ruleDisplayName,
            double riskScore,
            AbuseDetectionConfig rules,
            string triggerReason,
            List<AdminActionRecord> evidenceActions,
            string cooldownSuffix = "",
            RiskLevel? forcedRiskLevel = null)
        {
            string cooldownKey = $"{triggerAction.AdminUserId}|{ruleType}|{cooldownSuffix}";
            DateTime now = triggerAction.TimestampUtc;

            lock (_cooldownSync)
            {
                if (_ruleCooldowns.TryGetValue(cooldownKey, out DateTime lastTrigger) &&
                    (now - lastTrigger).TotalSeconds < Math.Max(1, rules.AlertCooldownSeconds))
                {
                    return;
                }
                _ruleCooldowns[cooldownKey] = now;
            }

            RiskLevel level = forcedRiskLevel ?? ScoreToRiskLevel(riskScore, rules);

            List<string> involvedPlayers = evidenceActions
                .SelectMany(a => a.Targets ?? Enumerable.Empty<TargetPlayerInfo>())
                .Select(t => $"{t.Nickname}({t.UserId})")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            output.Add(new AbuseAlertRecord
            {
                TimestampUtc = now,
                AdminUserId = triggerAction.AdminUserId,
                AdminNickname = triggerAction.AdminNickname,
                AdminGroupName = triggerAction.AdminGroupName,
                RuleType = ruleType,
                RuleDisplayName = ruleDisplayName,
                RiskLevel = level,
                RiskScore = Math.Round(riskScore, 2),
                PermissionNode = string.IsNullOrWhiteSpace(triggerAction.PermissionNode) ? "[未采集]" : triggerAction.PermissionNode,
                CommandName = triggerAction.CommandName,
                ChineseCommandName = string.IsNullOrWhiteSpace(triggerAction.ChineseName) ? triggerAction.CommandName : triggerAction.ChineseName,
                InvolvedPlayers = involvedPlayers,
                TriggerReason = triggerReason,
                EvidenceRecordIds = evidenceActions.Select(a => a.RecordId).Distinct().ToList()
            });
        }

        private static List<AdminActionRecord> FilterWindow(
            List<AdminActionRecord> history,
            DateTime nowUtc,
            int windowSeconds,
            Func<AdminActionRecord, bool> predicate)
        {
            DateTime cutoff = nowUtc.AddSeconds(-Math.Max(1, windowSeconds));
            return history.Where(a => a.TimestampUtc >= cutoff && predicate(a)).ToList();
        }

        private static bool IsWhitelisted(AdminActionRecord action, AdminAuditConfig config)
        {
            if (config.WhitelistedAdminUserIds != null &&
                config.WhitelistedAdminUserIds.Any(id => id.Equals(action.AdminUserId, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (config.WhitelistedGroups != null &&
                !string.IsNullOrWhiteSpace(action.AdminGroupName) &&
                config.WhitelistedGroups.Any(g => g.Equals(action.AdminGroupName, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            return false;
        }

        private static RiskLevel ScoreToRiskLevel(double score, AbuseDetectionConfig rules)
        {
            if (score >= rules.HighRiskScoreThreshold)
                return RiskLevel.High;
            if (score >= rules.MediumRiskScoreThreshold)
                return RiskLevel.Medium;
            return RiskLevel.Low;
        }

        private static RiskLevel? ParseRiskLevel(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            if (Enum.TryParse(text.Trim(), true, out RiskLevel parsed))
                return parsed;
            return null;
        }
    }
}
