using System.Collections.Generic;
using System.ComponentModel;

namespace AdminAudit.Configuration
{
    /// <summary>
    /// 可疑指令组合规则（例如短时间内 god + give + teleport）。
    /// </summary>
    public sealed class SuspiciousComboRule
    {
        [Description("规则名称（中文展示）")]
        public string Name { get; set; } = "高危玩法干预组合";

        [Description("需要共同出现的指令集合（任意顺序）")]
        public List<string> Commands { get; set; } = new List<string> { "god", "give", "teleport" };

        [Description("触发组合判定的时间窗口（秒）")]
        public int WindowSeconds { get; set; } = 90;

        [Description("触发后的风险等级（Low / Medium / High）")]
        public string RiskLevel { get; set; } = "High";

        [Description("触发时的风险加权分")]
        public double RiskScore { get; set; } = 12.0;
    }

    /// <summary>
    /// 管理员滥用权限（乱权）监测规则与阈值配置。
    /// </summary>
    public sealed class AbuseDetectionConfig
    {
        [Description("是否启用滥用权限行为监测")]
        public bool Enabled { get; set; } = true;

        [Description("同管理员同一规则的告警冷却时间（秒），防止刷屏重复告警")]
        public int AlertCooldownSeconds { get; set; } = 30;

        [Description("低风险分数阈值")]
        public double LowRiskScoreThreshold { get; set; } = 4.0;

        [Description("中风险分数阈值")]
        public double MediumRiskScoreThreshold { get; set; } = 8.0;

        [Description("高风险分数阈值")]
        public double HighRiskScoreThreshold { get; set; } = 14.0;

        [Description("短时间频繁踢人：时间窗口（秒）与触发次数阈值")]
        public int FrequentKickWindowSeconds { get; set; } = 60;
        public int FrequentKickThreshold { get; set; } = 3;

        [Description("短时间频繁封禁：时间窗口（秒）与触发次数阈值")]
        public int FrequentBanWindowSeconds { get; set; } = 120;
        public int FrequentBanThreshold { get; set; } = 2;

        [Description("无明显理由连续处罚多名玩家：时间窗口（秒）与触发次数阈值")]
        public int NoReasonPunishmentWindowSeconds { get; set; } = 180;
        public int NoReasonPunishmentThreshold { get; set; } = 2;

        [Description("频繁强制更换角色（forceclass）：时间窗口（秒）与触发次数阈值")]
        public int FrequentForceClassWindowSeconds { get; set; } = 90;
        public int FrequentForceClassThreshold { get; set; } = 4;

        [Description("频繁使用传送/无敌/给予物品/治疗等玩法干预指令：时间窗口（秒）与触发次数阈值")]
        public int FrequentGameplayAlterWindowSeconds { get; set; } = 90;
        public int FrequentGameplayAlterThreshold { get; set; } = 5;

        [Description("对同一玩家重复执行管理操作：时间窗口（秒）与触发次数阈值")]
        public int RepeatedTargetWindowSeconds { get; set; } = 120;
        public int RepeatedTargetThreshold { get; set; } = 4;

        [Description("对自己执行不合理管理操作（如给自己刷物品/无敌/改角色）：时间窗口（秒）与触发次数阈值")]
        public int SelfAbuseWindowSeconds { get; set; } = 180;
        public int SelfAbuseThreshold { get; set; } = 2;

        [Description("对自己执行时需重点监测的指令列表")]
        public List<string> SelfAbuseMonitoredCommands { get; set; } = new List<string>
        {
            "god", "give", "heal", "forceclass", "bypass", "noclip", "effect", "goto", "tp", "teleport", "ammo", "overcharge"
        };

        [Description("总体高频权限使用：时间窗口（秒）与触发次数阈值")]
        public int OverallHighFrequencyWindowSeconds { get; set; } = 60;
        public int OverallHighFrequencyThreshold { get; set; } = 10;

        [Description("高风险权限短时间集中调用：时间窗口（秒）与触发次数阈值")]
        public int HighRiskBurstWindowSeconds { get; set; } = 120;
        public int HighRiskBurstThreshold { get; set; } = 4;

        [Description("短时间内使用多种不同高风险指令：时间窗口（秒）与不同指令种类阈值")]
        public int MultiHighRiskDistinctWindowSeconds { get; set; } = 120;
        public int MultiHighRiskDistinctThreshold { get; set; } = 3;

        [Description("同一权限节点短时间内重复调用：时间窗口（秒）与触发次数阈值")]
        public int RepeatedSamePermissionWindowSeconds { get; set; } = 45;
        public int RepeatedSamePermissionThreshold { get; set; } = 5;

        [Description("按权限组配置不匹配其职责的受限指令/权限（组名 -> 受限指令或权限列表）")]
        public Dictionary<string, List<string>> GroupRestrictedCommands { get; set; } = new Dictionary<string, List<string>>
        {
            ["moderator"] = new List<string> { "server_event", "roundrestart", "warhead", "perm", "give", "god" },
            ["trial_mod"] = new List<string> { "ban", "forceclass", "give", "god", "noclip", "teleport", "warhead", "roundrestart" }
        };

        [Description("非预期/高危管理操作组合列表")]
        public List<SuspiciousComboRule> SuspiciousCombos { get; set; } = new List<SuspiciousComboRule>
        {
            new SuspiciousComboRule
            {
                Name = "无敌+刷物+传送组合",
                Commands = new List<string> { "god", "give", "teleport" },
                WindowSeconds = 120,
                RiskLevel = "High",
                RiskScore = 14.0
            },
            new SuspiciousComboRule
            {
                Name = "强改角色+刷物组合",
                Commands = new List<string> { "forceclass", "give" },
                WindowSeconds = 90,
                RiskLevel = "Medium",
                RiskScore = 9.0
            },
            new SuspiciousComboRule
            {
                Name = "穿墙+传送+刷物组合",
                Commands = new List<string> { "noclip", "teleport", "give" },
                WindowSeconds = 120,
                RiskLevel = "High",
                RiskScore = 14.0
            }
        };

        [Description("各类管理操作的基础风险权重")]
        public Dictionary<string, double> CategoryRiskWeights { get; set; } = new Dictionary<string, double>
        {
            ["General"] = 0.5,
            ["Moderation"] = 3.0,
            ["RoleControl"] = 2.5,
            ["GameplayAlter"] = 2.5,
            ["ServerControl"] = 3.5,
            ["PermissionAdmin"] = 4.0,
            ["ThirdParty"] = 1.5,
            ["Unknown"] = 1.0
        };

        [Description("针对单条指令的风险权重覆盖（指令名小写 -> 权重）")]
        public Dictionary<string, double> CommandRiskWeightOverrides { get; set; } = new Dictionary<string, double>
        {
            ["ban"] = 4.0,
            ["kick"] = 2.5,
            ["god"] = 3.0,
            ["give"] = 3.0,
            ["forceclass"] = 2.5,
            ["roundrestart"] = 4.5,
            ["warhead"] = 4.0
        };
    }

    /// <summary>
    /// AdminAudit 主配置（由 LabAPI 自动加载/生成 YAML）。
    /// </summary>
    public sealed class AdminAuditConfig
    {
        [Description("是否启用 AdminAudit 插件")]
        public bool IsEnabled { get; set; } = true;

        [Description("是否开启调试日志")]
        public bool Debug { get; set; } = false;

        [Description("是否开启管理员权限使用审计")]
        public bool EnableAudit { get; set; } = true;

        [Description("是否在新回合开始（WaitingForPlayers）时自动重置本局统计数据")]
        public bool ResetOnNewRound { get; set; } = true;

        [Description("是否在回合结束时自动异步保存本局审计记录到本地 JSON")]
        public bool AutoSaveOnRoundEnd { get; set; } = true;

        [Description("是否在插件卸载时自动保存尚未落盘的本局审计记录")]
        public bool AutoSaveOnDisable { get; set; } = true;

        [Description("是否记录服务端控制台（ServerConsole）执行的管理指令")]
        public bool RecordServerConsoleActions { get; set; } = false;

        [Description("是否记录玩家客户端控制台（.命令）中具有管理权限的指令")]
        public bool RecordClientCommandsFromAdmins { get; set; } = true;

        [Description("忽略审计的指令列表（小写，例如查询审计自身指令与纯只读列表指令）")]
        public List<string> IgnoredCommands { get; set; } = new List<string>
        {
            "audit", "aa", "adminaudit", "help", "ping", "list", "players", "request_data"
        };

        [Description("查询审计信息所需的 LabAPI 权限节点")]
        public string AuditViewPermission { get; set; } = "adminaudit.view";

        [Description("执行审计管理操作（如 reload / export）所需的 LabAPI 权限节点")]
        public string AuditManagePermission { get; set; } = "adminaudit.manage";

        [Description("允许查看审计信息的原版 RA 权限组名称列表（小写，除权限节点外的备选授权）")]
        public List<string> AllowedAuditGroups { get; set; } = new List<string>
        {
            "owner", "headadmin", "admin"
        };

        [Description("是否允许服务端控制台直接查询审计信息")]
        public bool AllowServerConsoleQuery { get; set; } = true;

        [Description("是否允许全体普通玩家通过客户端控制台（.audit / .aa）查看公开的管理员审计日志（监督管理透明化）")]
        public bool AllowPublicPlayerQuery { get; set; } = true;

        [Description("允许普通玩家查询的公开只读子指令列表（仅在 AllowPublicPlayerQuery 为 true 时生效；不支持 export/reload）")]
        public List<string> PublicAllowedSubcommands { get; set; } = new List<string>
        {
            "help", "overview", "admins", "admin", "perms", "logs", "alerts", "translate"
        };

        [Description("普通玩家单次查询 logs / alerts 最多返回的条数上限（防刷屏）")]
        public int PublicMaxQueryLimit { get; set; } = 20;

        [Description("面向普通玩家展示时是否隐藏/脱敏 UserID（true 则不显示 SteamID，仅显示昵称与权限组）")]
        public bool PublicHideUserIds { get; set; } = false;

        [Description("乱权检测白名单管理员 UserID（仍会正常记录审计日志，但不触发滥权告警）")]
        public List<string> WhitelistedAdminUserIds { get; set; } = new List<string>();

        [Description("乱权检测白名单权限组（小写，仍会正常记录审计日志，但不触发滥权告警）")]
        public List<string> WhitelistedGroups { get; set; } = new List<string> { "owner" };

        [Description("指令中文翻译 JSON 文件路径（留空时默认位于插件配置目录下的 command_translations.json）")]
        public string TranslationFilePath { get; set; } = string.Empty;

        [Description("是否自动扫描服务器已注册指令并补全到翻译库中")]
        public bool AutoDiscoverRegisteredCommands { get; set; } = true;

        [Description("是否将自动发现的新指令回写到翻译 JSON 文件中，便于负责人补充中文说明")]
        public bool SaveAutoDiscoveredTranslations { get; set; } = true;

        [Description("历史审计 JSON 归档目录（留空时默认位于 SCP Secret Laboratory\\LabAPI\\Logs\\AdminAudit_Json）")]
        public string DataStorageDirectory { get; set; } = string.Empty;

        [Description("历史审计记录保留天数（超过该天数的 JSON 归档文件会自动清理；0 表示永久保留；不影响永久文本日志）")]
        public int RetentionDays { get; set; } = 30;

        [Description("是否开启永久本地文本日志（只要管理员使用指令即永久记录，永不自动清理）")]
        public bool EnablePermanentTextLog { get; set; } = true;

        [Description("永久本地文本日志根目录（留空时默认位于 SCP Secret Laboratory\\LabAPI\\Logs，按 端口号/年月/月-日/回合时间.log 分类）")]
        public string PermanentLogDirectory { get; set; } = string.Empty;

        [Description("是否在永久文本日志中同步追加疑似乱权告警记录")]
        public bool PermanentLogIncludeAlerts { get; set; } = true;

        [Description("触发高风险告警时是否在服务端控制台输出醒目提示")]
        public bool LogHighRiskAlertsToConsole { get; set; } = true;

        [Description("管理员滥用权限（乱权）行为检测配置")]
        public AbuseDetectionConfig AbuseDetection { get; set; } = new AbuseDetectionConfig();
    }
}
