using System;
using System.Collections.Generic;

namespace AdminAudit.Models
{
    /// <summary>
    /// 管理员在当前回合内的权限使用与行为档案。
    /// 严格区分 OwnedPermissions（拥有的权限）与 UsedPermissionCounts（本局实际使用过的权限）。
    /// </summary>
    public sealed class AdminRoundProfile
    {
        public string UserId { get; set; } = string.Empty;
        public string Nickname { get; set; } = string.Empty;
        public string GroupName { get; set; } = string.Empty;
        public bool IsOnline { get; set; }
        public bool IsServerConsole { get; set; }
        public DateTime FirstSeenUtc { get; set; } = DateTime.UtcNow;
        public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
        public DateTime? LastActionUtc { get; set; }

        /// <summary>
        /// 管理员拥有的权限快照（仅作参照，绝不计入实际使用）。
        /// </summary>
        public HashSet<string> OwnedPermissions { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 本局实际使用过的权限节点及其使用次数。
        /// </summary>
        public Dictionary<string, int> UsedPermissionCounts { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 本局实际执行过的指令及其次数。
        /// </summary>
        public Dictionary<string, int> UsedCommandCounts { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 本局操作涉及的唯一玩家 UserId 集合。
        /// </summary>
        public HashSet<string> AffectedPlayerIds { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public int TotalActions { get; set; }
        public int SuccessfulActions { get; set; }
        public int FailedActions { get; set; }
        public int HighRiskActions { get; set; }
        public int UncollectedPermissionActions { get; set; }
        public int AlertCount { get; set; }
        public double CumulativeRiskScore { get; set; }
    }

    /// <summary>
    /// 玩家进离服记录。
    /// </summary>
    public sealed class PlayerSessionEvent
    {
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
        public string EventType { get; set; } = string.Empty; // Joined / Left
    }

    /// <summary>
    /// 玩家受到的处罚记录（踢出、封禁、禁言等）。
    /// </summary>
    public sealed class PlayerPunishmentRecord
    {
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
        public string PunishmentType { get; set; } = string.Empty; // Kick / Ban / Mute / Other
        public string IssuerUserId { get; set; } = string.Empty;
        public string IssuerNickname { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public long DurationSeconds { get; set; }
        public string SourceCommand { get; set; } = string.Empty;
    }

    /// <summary>
    /// 玩家在当前回合内的统计档案。
    /// </summary>
    public sealed class PlayerRoundRecord
    {
        public string UserId { get; set; } = string.Empty;
        public string Nickname { get; set; } = string.Empty;
        public int LastPlayerId { get; set; }
        public bool IsOnline { get; set; }
        public bool IsAdmin { get; set; }
        public string GroupName { get; set; } = string.Empty;
        public DateTime FirstJoinedUtc { get; set; } = DateTime.UtcNow;
        public DateTime? LastLeftUtc { get; set; }
        public int JoinCount { get; set; }
        public int LeaveCount { get; set; }
        public int AdminActionInvolvementCount { get; set; }
        public List<PlayerSessionEvent> SessionEvents { get; set; } = new List<PlayerSessionEvent>();
        public List<PlayerPunishmentRecord> Punishments { get; set; } = new List<PlayerPunishmentRecord>();
        public List<string> RelatedActionRecordIds { get; set; } = new List<string>();
    }
}
