using System;
using System.Collections.Generic;

namespace AdminAudit.Models
{
    /// <summary>
    /// 疑似滥用管理权限（乱权）异常报告。
    /// 仅作为审计告警与证据留存，最终定性由服务器负责人裁定。
    /// </summary>
    public sealed class AbuseAlertRecord
    {
        public string AlertId { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 12);
        public string RoundId { get; set; } = string.Empty;
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;

        public string AdminUserId { get; set; } = string.Empty;
        public string AdminNickname { get; set; } = string.Empty;
        public string AdminGroupName { get; set; } = string.Empty;

        public AbuseRuleType RuleType { get; set; }
        public string RuleDisplayName { get; set; } = string.Empty;
        public RiskLevel RiskLevel { get; set; } = RiskLevel.Low;
        public double RiskScore { get; set; }

        public string PermissionNode { get; set; } = string.Empty;
        public string CommandName { get; set; } = string.Empty;
        public string ChineseCommandName { get; set; } = string.Empty;
        public List<string> InvolvedPlayers { get; set; } = new List<string>();
        public string TriggerReason { get; set; } = string.Empty;
        public List<string> EvidenceRecordIds { get; set; } = new List<string>();
    }

    /// <summary>
    /// 管理指令中文翻译与权限映射条目。
    /// </summary>
    public sealed class CommandTranslationEntry
    {
        public string Command { get; set; } = string.Empty;
        public List<string> Aliases { get; set; } = new List<string>();
        public string ChineseName { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Usage { get; set; } = string.Empty;

        /// <summary>
        /// 该指令对应的标准权限节点（如 ra.kick、ra.forceclass、plugin.xxx）。
        /// 留空表示无法确定或未映射。
        /// </summary>
        public string PermissionNode { get; set; } = string.Empty;

        public CommandCategory Category { get; set; } = CommandCategory.General;
        public bool IsHighRisk { get; set; }
        public double DefaultRiskWeight { get; set; } = 1.0;

        /// <summary>
        /// 目标玩家参数在 Arguments 中的起始索引；-1 表示该指令通常不以玩家为目标。
        /// </summary>
        public int TargetArgIndex { get; set; } = -1;

        /// <summary>
        /// 理由参数在 Arguments 中的起始索引（如 kick [player] [reason]、ban [player] [duration] [reason]）；-1 表示无理由参数。
        /// </summary>
        public int ReasonArgIndex { get; set; } = -1;

        /// <summary>
        /// 标记是否为自动扫描发现且尚未人工翻译的条目。
        /// </summary>
        public bool IsAutoDiscovered { get; set; }
    }

    /// <summary>
    /// 单局完整审计快照（用于 JSON 持久化保存）。
    /// </summary>
    public sealed class RoundAuditSnapshot
    {
        public string RoundId { get; set; } = string.Empty;
        public int ServerPort { get; set; }
        public DateTime RoundStartedUtc { get; set; }
        public DateTime SavedAtUtc { get; set; } = DateTime.UtcNow;
        public double RoundDurationSeconds { get; set; }

        public int TotalPlayersSeen { get; set; }
        public int TotalAdminsSeen { get; set; }
        public int ActiveAdminsCount { get; set; }
        public int IdleAdminsCount { get; set; }
        public int TotalAdminActions { get; set; }
        public int TotalAbuseAlerts { get; set; }

        public List<AdminRoundProfile> Admins { get; set; } = new List<AdminRoundProfile>();
        public List<PlayerRoundRecord> Players { get; set; } = new List<PlayerRoundRecord>();
        public List<AdminActionRecord> Actions { get; set; } = new List<AdminActionRecord>();
        public List<AbuseAlertRecord> Alerts { get; set; } = new List<AbuseAlertRecord>();
    }
}
