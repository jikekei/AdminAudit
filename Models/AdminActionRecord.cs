using System;
using System.Collections.Generic;

namespace AdminAudit.Models
{
    /// <summary>
    /// 目标玩家摘要信息。
    /// </summary>
    public sealed class TargetPlayerInfo
    {
        public string UserId { get; set; } = string.Empty;
        public string Nickname { get; set; } = string.Empty;
        public int PlayerId { get; set; }
        public bool IsSelf { get; set; }
    }

    /// <summary>
    /// 单条管理操作审计记录。
    /// </summary>
    public sealed class AdminActionRecord
    {
        public string RecordId { get; set; } = Guid.NewGuid().ToString("N").Substring(0, 12);
        public string RoundId { get; set; } = string.Empty;
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;

        // 管理员身份
        public string AdminUserId { get; set; } = string.Empty;
        public string AdminNickname { get; set; } = string.Empty;
        public string AdminGroupName { get; set; } = string.Empty;
        public bool IsServerConsole { get; set; }

        // 指令与中文翻译
        public string CommandChannel { get; set; } = string.Empty; // RemoteAdmin / Console / Client
        public string CommandName { get; set; } = string.Empty;    // 规范指令名
        public string RawCommandName { get; set; } = string.Empty; // 实际输入的指令名或别名
        public string RawArguments { get; set; } = string.Empty;
        public string FullCommandText { get; set; } = string.Empty;
        public string ChineseName { get; set; } = string.Empty;
        public string ChineseDescription { get; set; } = string.Empty;
        public bool HasTranslation { get; set; }

        // 权限与分类
        public string PermissionNode { get; set; } = string.Empty;
        public PermissionCaptureState PermissionCaptureState { get; set; } = PermissionCaptureState.Uncollected;
        public CommandCategory Category { get; set; } = CommandCategory.Unknown;
        public bool IsHighRisk { get; set; }
        public double RiskWeight { get; set; } = 1.0;

        // 目标与结果
        public List<TargetPlayerInfo> Targets { get; set; } = new List<TargetPlayerInfo>();
        public bool TargetsResolved { get; set; }
        public bool IsSelfTargeted { get; set; }
        public bool Succeeded { get; set; }
        public string ResponseSummary { get; set; } = string.Empty;
        public string ReasonText { get; set; } = string.Empty;
        public bool HasExplicitReason { get; set; }
    }
}
