namespace AdminAudit.Models
{
    /// <summary>
    /// 疑似滥权行为的风险等级。
    /// </summary>
    public enum RiskLevel
    {
        Low = 1,
        Medium = 2,
        High = 3
    }

    /// <summary>
    /// 权限节点采集状态：严格区分已精确映射与未采集状态，不伪造数据。
    /// </summary>
    public enum PermissionCaptureState
    {
        /// <summary>
        /// 已通过原版或映射库精确识别实际使用的权限节点。
        /// </summary>
        Mapped = 0,

        /// <summary>
        /// 来自原生事件（如 Kick/Ban）的补充记录。
        /// </summary>
        EventCorrelated = 1,

        /// <summary>
        /// 未在映射库中定义权限节点（例如未知第三方插件指令），明确标记为未采集。
        /// </summary>
        Uncollected = 2
    }

    /// <summary>
    /// 管理指令的风险分类。
    /// </summary>
    public enum CommandCategory
    {
        General = 0,
        Moderation = 1,      // kick, ban, mute, unban
        RoleControl = 2,     // forceclass, overwatch
        GameplayAlter = 3,   // god, noclip, give, heal, teleport, effect, bypass
        ServerControl = 4,   // roundrestart, warhead, cassie, broadcast, server_event
        PermissionAdmin = 5, // perm, setgroup, reload
        ThirdParty = 6,
        Unknown = 7
    }

    /// <summary>
    /// 异常行为规则类型。
    /// </summary>
    public enum AbuseRuleType
    {
        FrequentKick = 1,
        FrequentBan = 2,
        ConsecutiveNoReasonPunishment = 3,
        FrequentForceClass = 4,
        FrequentGameplayAlter = 5,
        RepeatedTargetAction = 6,
        SelfTargetAbuse = 7,
        HighFrequencyOverall = 8,
        HighRiskPermissionBurst = 9,
        MultiHighRiskBurst = 10,
        RoleDutyMismatch = 11,
        RepeatedSamePermission = 12,
        SuspiciousCommandCombo = 13
    }
}
