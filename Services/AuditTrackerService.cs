using System;
using System.Collections.Generic;
using System.Linq;
using AdminAudit.Configuration;
using AdminAudit.Models;
using LabApi.Features.Permissions;
using LabApi.Features.Wrappers;

namespace AdminAudit.Services
{
    /// <summary>
    /// 权限使用排行条目。
    /// </summary>
    public sealed class PermissionRankItem
    {
        public string PermissionNode { get; set; } = string.Empty;
        public int UsageCount { get; set; }
        public int DistinctAdminCount { get; set; }
        public bool IsUncollected { get; set; }
    }

    /// <summary>
    /// 本局审计统计概览。
    /// </summary>
    public sealed class RoundOverviewSummary
    {
        public string RoundId { get; set; } = string.Empty;
        public DateTime RoundStartedUtc { get; set; }
        public int OnlinePlayerCount { get; set; }
        public int TotalPlayersSeen { get; set; }
        public int OnlineAdminCount { get; set; }
        public int TotalAdminsSeen { get; set; }
        public int ActiveAdminCount { get; set; }
        public int IdleAdminCount { get; set; }
        public int TotalActions { get; set; }
        public int SuccessfulActions { get; set; }
        public int FailedActions { get; set; }
        public int HighRiskActions { get; set; }
        public int UncollectedPermissionActions { get; set; }
        public int TotalAlerts { get; set; }
        public int HighRiskAlerts { get; set; }
        public int MediumRiskAlerts { get; set; }
        public int LowRiskAlerts { get; set; }
        public AdminRoundProfile TopAdmin { get; set; }
        public List<AdminRoundProfile> IdleAdmins { get; set; } = new List<AdminRoundProfile>();
        public List<AdminRoundProfile> AbnormalFrequencyAdmins { get; set; } = new List<AdminRoundProfile>();
        public List<PermissionRankItem> TopPermissions { get; set; } = new List<PermissionRankItem>();
    }

    /// <summary>
    /// 单局审计与统计核心服务。
    /// 严格区分“管理员拥有的权限”与“本局实际使用过的权限”。
    /// </summary>
    public sealed class AuditTrackerService
    {
        private readonly object _sync = new object();
        private readonly Dictionary<string, AdminRoundProfile> _admins = new Dictionary<string, AdminRoundProfile>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PlayerRoundRecord> _players = new Dictionary<string, PlayerRoundRecord>(StringComparer.OrdinalIgnoreCase);
        private readonly List<AdminActionRecord> _actions = new List<AdminActionRecord>();
        private readonly List<AbuseAlertRecord> _alerts = new List<AbuseAlertRecord>();

        private string _roundId = GenerateRoundId();
        private DateTime _roundStartedUtc = DateTime.UtcNow;

        public string CurrentRoundId
        {
            get { lock (_sync) return _roundId; }
        }

        public DateTime RoundStartedUtc
        {
            get { lock (_sync) return _roundStartedUtc; }
        }

        public void ResetRound(bool seedOnlinePlayers = true)
        {
            lock (_sync)
            {
                _admins.Clear();
                _players.Clear();
                _actions.Clear();
                _alerts.Clear();
                _roundId = GenerateRoundId();
                _roundStartedUtc = DateTime.UtcNow;
            }

            if (seedOnlinePlayers)
            {
                foreach (Player player in Player.ReadyList)
                {
                    if (player == null || player.IsHost || player.IsNpc)
                        continue;

                    TrackPlayerJoined(player);
                }
            }
        }

        public void TrackPlayerJoined(Player player)
        {
            if (player == null || player.IsHost || player.IsNpc)
                return;

            string userId = GetStableUserId(player);
            string nickname = GetDisplayNickname(player, userId);
            bool isAdmin = IsAdminPlayer(player);
            string groupName = GetAdminGroupName(player);
            HashSet<string> ownedPerms = isAdmin ? SnapshotOwnedPermissions(player) : null;
            DateTime now = DateTime.UtcNow;

            lock (_sync)
            {
                if (!_players.TryGetValue(userId, out PlayerRoundRecord pRec))
                {
                    pRec = new PlayerRoundRecord
                    {
                        UserId = userId,
                        Nickname = nickname,
                        LastPlayerId = player.PlayerId,
                        IsOnline = true,
                        IsAdmin = isAdmin,
                        GroupName = groupName,
                        FirstJoinedUtc = now
                    };
                    _players[userId] = pRec;
                }
                else
                {
                    pRec.Nickname = nickname;
                    pRec.LastPlayerId = player.PlayerId;
                    pRec.IsOnline = true;
                    pRec.IsAdmin = isAdmin;
                    pRec.GroupName = groupName;
                }

                pRec.JoinCount++;
                pRec.SessionEvents.Add(new PlayerSessionEvent { TimestampUtc = now, EventType = "Joined" });

                if (isAdmin)
                {
                    UpsertAdminProfileUnsafe(userId, nickname, groupName, isOnline: true, isConsole: false, ownedPerms, now);
                }
            }
        }

        public void TrackPlayerLeft(Player player)
        {
            if (player == null || player.IsHost || player.IsNpc)
                return;

            string userId = GetStableUserId(player);
            DateTime now = DateTime.UtcNow;

            lock (_sync)
            {
                if (_players.TryGetValue(userId, out PlayerRoundRecord pRec))
                {
                    pRec.IsOnline = false;
                    pRec.LastLeftUtc = now;
                    pRec.LeaveCount++;
                    pRec.SessionEvents.Add(new PlayerSessionEvent { TimestampUtc = now, EventType = "Left" });
                }

                if (_admins.TryGetValue(userId, out AdminRoundProfile admin))
                {
                    admin.IsOnline = false;
                    admin.LastSeenUtc = now;
                }
            }
        }

        public void TrackPlayerGroupChanged(Player player)
        {
            if (player == null || player.IsHost || player.IsNpc)
                return;

            string userId = GetStableUserId(player);
            string nickname = GetDisplayNickname(player, userId);
            bool isAdmin = IsAdminPlayer(player);
            string groupName = GetAdminGroupName(player);
            HashSet<string> ownedPerms = isAdmin ? SnapshotOwnedPermissions(player) : null;
            DateTime now = DateTime.UtcNow;

            lock (_sync)
            {
                if (_players.TryGetValue(userId, out PlayerRoundRecord pRec))
                {
                    pRec.IsAdmin = isAdmin;
                    pRec.GroupName = groupName;
                }

                if (isAdmin)
                {
                    UpsertAdminProfileUnsafe(userId, nickname, groupName, isOnline: !player.IsDestroyed, isConsole: false, ownedPerms, now);
                }
            }
        }

        /// <summary>
        /// 记录一条管理员实际执行的操作，并严格只将本次实际触发的权限节点计入 UsedPermissionCounts。
        /// </summary>
        public void RecordAdminAction(AdminActionRecord record, Player actorPlayer)
        {
            if (record == null)
                return;

            HashSet<string> ownedPerms = actorPlayer != null && !actorPlayer.IsHost
                ? SnapshotOwnedPermissions(actorPlayer)
                : null;

            lock (_sync)
            {
                record.RoundId = _roundId;
                _actions.Add(record);

                AdminRoundProfile admin = UpsertAdminProfileUnsafe(
                    record.AdminUserId,
                    record.AdminNickname,
                    record.AdminGroupName,
                    isOnline: record.IsServerConsole || (actorPlayer != null && !actorPlayer.IsDestroyed),
                    isConsole: record.IsServerConsole,
                    ownedPerms,
                    record.TimestampUtc);

                admin.LastActionUtc = record.TimestampUtc;
                admin.TotalActions++;
                if (record.Succeeded)
                    admin.SuccessfulActions++;
                else
                    admin.FailedActions++;

                if (record.IsHighRisk)
                    admin.HighRiskActions++;

                admin.CumulativeRiskScore += record.RiskWeight;

                // 记录实际使用过的指令
                string cmdKey = string.IsNullOrWhiteSpace(record.CommandName) ? record.RawCommandName : record.CommandName;
                if (!string.IsNullOrWhiteSpace(cmdKey))
                {
                    admin.UsedCommandCounts.TryGetValue(cmdKey, out int cmdCount);
                    admin.UsedCommandCounts[cmdKey] = cmdCount + 1;
                }

                // 严格只将实际使用过的权限节点计入 UsedPermissionCounts；未采集的权限明确标记
                if (record.PermissionCaptureState == PermissionCaptureState.Uncollected || string.IsNullOrWhiteSpace(record.PermissionNode))
                {
                    admin.UncollectedPermissionActions++;
                }
                else
                {
                    admin.UsedPermissionCounts.TryGetValue(record.PermissionNode, out int permCount);
                    admin.UsedPermissionCounts[record.PermissionNode] = permCount + 1;
                }

                // 关联受影响的玩家记录
                if (record.Targets != null)
                {
                    foreach (TargetPlayerInfo target in record.Targets)
                    {
                        if (target == null || string.IsNullOrWhiteSpace(target.UserId))
                            continue;

                        admin.AffectedPlayerIds.Add(target.UserId);

                        if (!_players.TryGetValue(target.UserId, out PlayerRoundRecord pRec))
                        {
                            pRec = new PlayerRoundRecord
                            {
                                UserId = target.UserId,
                                Nickname = target.Nickname,
                                LastPlayerId = target.PlayerId,
                                IsOnline = true,
                                FirstJoinedUtc = record.TimestampUtc
                            };
                            _players[target.UserId] = pRec;
                        }

                        pRec.AdminActionInvolvementCount++;
                        pRec.RelatedActionRecordIds.Add(record.RecordId);
                    }
                }
            }
        }

        /// <summary>
        /// 从 LabAPI 原生踢出/封禁事件补充玩家处罚记录（避免因第三方插件或原生快捷面板绕过指令文本而漏记处罚）。
        /// </summary>
        public void RecordPunishmentEvent(
            string targetUserId,
            string targetNickname,
            int targetPlayerId,
            string punishmentType,
            string issuerUserId,
            string issuerNickname,
            string reason,
            long durationSeconds,
            string sourceCommand)
        {
            if (string.IsNullOrWhiteSpace(targetUserId))
                return;

            DateTime now = DateTime.UtcNow;

            lock (_sync)
            {
                if (!_players.TryGetValue(targetUserId, out PlayerRoundRecord pRec))
                {
                    pRec = new PlayerRoundRecord
                    {
                        UserId = targetUserId,
                        Nickname = string.IsNullOrWhiteSpace(targetNickname) ? targetUserId : targetNickname,
                        LastPlayerId = targetPlayerId,
                        IsOnline = false,
                        FirstJoinedUtc = now
                    };
                    _players[targetUserId] = pRec;
                }

                // 防止短时间内同一处罚重复登记
                bool duplicate = pRec.Punishments.Any(p =>
                    p.PunishmentType.Equals(punishmentType, StringComparison.OrdinalIgnoreCase) &&
                    p.IssuerUserId.Equals(issuerUserId ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs((now - p.TimestampUtc).TotalSeconds) <= 3.0);

                if (!duplicate)
                {
                    pRec.Punishments.Add(new PlayerPunishmentRecord
                    {
                        TimestampUtc = now,
                        PunishmentType = punishmentType,
                        IssuerUserId = issuerUserId ?? string.Empty,
                        IssuerNickname = issuerNickname ?? "Server",
                        Reason = reason ?? string.Empty,
                        DurationSeconds = durationSeconds,
                        SourceCommand = sourceCommand ?? string.Empty
                    });
                }
            }
        }

        public void RecordAlerts(IEnumerable<AbuseAlertRecord> alerts)
        {
            if (alerts == null)
                return;

            lock (_sync)
            {
                foreach (AbuseAlertRecord alert in alerts)
                {
                    if (alert == null)
                        continue;

                    alert.RoundId = _roundId;
                    _alerts.Add(alert);

                    if (!string.IsNullOrWhiteSpace(alert.AdminUserId) &&
                        _admins.TryGetValue(alert.AdminUserId, out AdminRoundProfile admin))
                    {
                        admin.AlertCount++;
                    }
                }
            }
        }

        public List<AdminActionRecord> GetRecentActionsByAdmin(string adminUserId, DateTime sinceUtc)
        {
            lock (_sync)
            {
                return _actions
                    .Where(a => a.AdminUserId.Equals(adminUserId, StringComparison.OrdinalIgnoreCase) && a.TimestampUtc >= sinceUtc)
                    .ToList();
            }
        }

        public RoundOverviewSummary GetOverview(AdminAuditConfig config)
        {
            int abnormalThreshold = config?.AbuseDetection?.OverallHighFrequencyThreshold ?? 10;

            lock (_sync)
            {
                List<AdminRoundProfile> allAdmins = _admins.Values.ToList();
                List<AdminRoundProfile> idleAdmins = allAdmins
                    .Where(a => !a.IsServerConsole && a.TotalActions == 0)
                    .OrderBy(a => a.Nickname, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                AdminRoundProfile topAdmin = allAdmins
                    .Where(a => a.TotalActions > 0)
                    .OrderByDescending(a => a.TotalActions)
                    .ThenByDescending(a => a.CumulativeRiskScore)
                    .FirstOrDefault();

                List<AdminRoundProfile> abnormalAdmins = allAdmins
                    .Where(a => a.AlertCount > 0 || a.TotalActions >= abnormalThreshold)
                    .OrderByDescending(a => a.AlertCount)
                    .ThenByDescending(a => a.TotalActions)
                    .ToList();

                List<PermissionRankItem> permRanks = GetPermissionRankingsUnsafe();

                return new RoundOverviewSummary
                {
                    RoundId = _roundId,
                    RoundStartedUtc = _roundStartedUtc,
                    OnlinePlayerCount = _players.Values.Count(p => p.IsOnline),
                    TotalPlayersSeen = _players.Count,
                    OnlineAdminCount = allAdmins.Count(a => a.IsOnline && !a.IsServerConsole),
                    TotalAdminsSeen = allAdmins.Count(a => !a.IsServerConsole),
                    ActiveAdminCount = allAdmins.Count(a => a.TotalActions > 0),
                    IdleAdminCount = idleAdmins.Count,
                    TotalActions = _actions.Count,
                    SuccessfulActions = _actions.Count(a => a.Succeeded),
                    FailedActions = _actions.Count(a => !a.Succeeded),
                    HighRiskActions = _actions.Count(a => a.IsHighRisk),
                    UncollectedPermissionActions = _actions.Count(a => a.PermissionCaptureState == PermissionCaptureState.Uncollected),
                    TotalAlerts = _alerts.Count,
                    HighRiskAlerts = _alerts.Count(a => a.RiskLevel == RiskLevel.High),
                    MediumRiskAlerts = _alerts.Count(a => a.RiskLevel == RiskLevel.Medium),
                    LowRiskAlerts = _alerts.Count(a => a.RiskLevel == RiskLevel.Low),
                    TopAdmin = topAdmin != null ? CloneAdmin(topAdmin) : null,
                    IdleAdmins = idleAdmins.Select(CloneAdmin).ToList(),
                    AbnormalFrequencyAdmins = abnormalAdmins.Select(CloneAdmin).ToList(),
                    TopPermissions = permRanks.Take(10).ToList()
                };
            }
        }

        public List<AdminRoundProfile> GetAdmins(bool onlineOnly = false, bool activeOnly = false)
        {
            lock (_sync)
            {
                IEnumerable<AdminRoundProfile> query = _admins.Values;
                if (onlineOnly)
                    query = query.Where(a => a.IsOnline);
                if (activeOnly)
                    query = query.Where(a => a.TotalActions > 0);

                return query
                    .OrderByDescending(a => a.TotalActions)
                    .ThenByDescending(a => a.AlertCount)
                    .ThenBy(a => a.Nickname, StringComparer.OrdinalIgnoreCase)
                    .Select(CloneAdmin)
                    .ToList();
            }
        }

        public AdminRoundProfile FindAdmin(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return null;

            string q = query.Trim();
            lock (_sync)
            {
                if (_admins.TryGetValue(q, out AdminRoundProfile exact))
                    return CloneAdmin(exact);

                AdminRoundProfile matched = _admins.Values.FirstOrDefault(a =>
                    a.UserId.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    a.Nickname.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);

                return matched != null ? CloneAdmin(matched) : null;
            }
        }

        public List<PermissionRankItem> GetPermissionRankings()
        {
            lock (_sync)
            {
                return GetPermissionRankingsUnsafe();
            }
        }

        public List<AdminActionRecord> QueryActions(
            string adminFilter = null,
            string playerFilter = null,
            string permissionFilter = null,
            bool highRiskOnly = false,
            int limit = 30)
        {
            lock (_sync)
            {
                IEnumerable<AdminActionRecord> query = _actions;

                if (!string.IsNullOrWhiteSpace(adminFilter))
                {
                    string af = adminFilter.Trim();
                    query = query.Where(a =>
                        a.AdminUserId.IndexOf(af, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        a.AdminNickname.IndexOf(af, StringComparison.OrdinalIgnoreCase) >= 0);
                }

                if (!string.IsNullOrWhiteSpace(playerFilter))
                {
                    string pf = playerFilter.Trim();
                    query = query.Where(a => a.Targets != null && a.Targets.Any(t =>
                        t.UserId.IndexOf(pf, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        t.Nickname.IndexOf(pf, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        t.PlayerId.ToString().Equals(pf, StringComparison.OrdinalIgnoreCase)));
                }

                if (!string.IsNullOrWhiteSpace(permissionFilter))
                {
                    string perf = permissionFilter.Trim();
                    query = query.Where(a =>
                        (!string.IsNullOrEmpty(a.PermissionNode) && a.PermissionNode.IndexOf(perf, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        a.CommandName.IndexOf(perf, StringComparison.OrdinalIgnoreCase) >= 0);
                }

                if (highRiskOnly)
                {
                    query = query.Where(a => a.IsHighRisk);
                }

                return query
                    .OrderByDescending(a => a.TimestampUtc)
                    .Take(Math.Max(1, Math.Min(limit, 200)))
                    .ToList();
            }
        }

        public PlayerRoundRecord FindPlayer(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return null;

            string q = query.Trim();
            lock (_sync)
            {
                if (_players.TryGetValue(q, out PlayerRoundRecord exact))
                    return ClonePlayer(exact);

                if (int.TryParse(q, out int pid))
                {
                    PlayerRoundRecord byPid = _players.Values.FirstOrDefault(p => p.LastPlayerId == pid);
                    if (byPid != null)
                        return ClonePlayer(byPid);
                }

                PlayerRoundRecord matched = _players.Values.FirstOrDefault(p =>
                    p.UserId.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.Nickname.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);

                return matched != null ? ClonePlayer(matched) : null;
            }
        }

        public List<AbuseAlertRecord> QueryAlerts(string adminFilter = null, RiskLevel? minRisk = null, int limit = 30)
        {
            lock (_sync)
            {
                IEnumerable<AbuseAlertRecord> query = _alerts;

                if (!string.IsNullOrWhiteSpace(adminFilter))
                {
                    string af = adminFilter.Trim();
                    query = query.Where(a =>
                        a.AdminUserId.IndexOf(af, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        a.AdminNickname.IndexOf(af, StringComparison.OrdinalIgnoreCase) >= 0);
                }

                if (minRisk.HasValue)
                {
                    query = query.Where(a => a.RiskLevel >= minRisk.Value);
                }

                return query
                    .OrderByDescending(a => a.TimestampUtc)
                    .Take(Math.Max(1, Math.Min(limit, 200)))
                    .ToList();
            }
        }

        public RoundAuditSnapshot BuildSnapshot()
        {
            lock (_sync)
            {
                DateTime now = DateTime.UtcNow;
                return new RoundAuditSnapshot
                {
                    RoundId = _roundId,
                    ServerPort = Server.Port,
                    RoundStartedUtc = _roundStartedUtc,
                    SavedAtUtc = now,
                    RoundDurationSeconds = Math.Max(0, (now - _roundStartedUtc).TotalSeconds),
                    TotalPlayersSeen = _players.Count,
                    TotalAdminsSeen = _admins.Values.Count(a => !a.IsServerConsole),
                    ActiveAdminsCount = _admins.Values.Count(a => a.TotalActions > 0),
                    IdleAdminsCount = _admins.Values.Count(a => !a.IsServerConsole && a.TotalActions == 0),
                    TotalAdminActions = _actions.Count,
                    TotalAbuseAlerts = _alerts.Count,
                    Admins = _admins.Values.Select(CloneAdmin).ToList(),
                    Players = _players.Values.Select(ClonePlayer).ToList(),
                    Actions = _actions.ToList(),
                    Alerts = _alerts.ToList()
                };
            }
        }

        public static bool IsAdminPlayer(Player player)
        {
            if (player == null || player.IsHost || player.IsNpc)
                return false;

            if (player.RemoteAdminAccess)
                return true;

            if (player.UserGroup != null && player.UserGroup.Permissions != 0)
                return true;

            string[] labPerms = PermissionsManager.GetPermissions(player);
            return labPerms != null && labPerms.Length > 0;
        }

        public static string GetAdminGroupName(Player player)
        {
            if (player == null)
                return "unknown";
            if (!string.IsNullOrWhiteSpace(player.PermissionsGroupName))
                return player.PermissionsGroupName;
            if (!string.IsNullOrWhiteSpace(player.GroupName))
                return player.GroupName;
            if (player.UserGroup != null && !string.IsNullOrWhiteSpace(player.UserGroup.BadgeText))
                return player.UserGroup.BadgeText;
            return "default";
        }

        public static string GetStableUserId(Player player)
        {
            if (player == null)
                return "unknown";
            return !string.IsNullOrWhiteSpace(player.UserId) ? player.UserId : $"pid:{player.PlayerId}";
        }

        public static string GetDisplayNickname(Player player, string fallback)
        {
            if (player == null)
                return fallback;
            if (!string.IsNullOrWhiteSpace(player.Nickname))
                return player.Nickname;
            if (!string.IsNullOrWhiteSpace(player.DisplayName))
                return player.DisplayName;
            return fallback;
        }

        /// <summary>
        /// 仅采集“管理员当前拥有的权限”快照，用于与“实际使用过的权限”进行对比。
        /// </summary>
        public static HashSet<string> SnapshotOwnedPermissions(Player player)
        {
            HashSet<string> perms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (player == null)
                return perms;

            // 1. LabAPI 权限节点
            try
            {
                string[] labPerms = PermissionsManager.GetPermissions(player);
                if (labPerms != null)
                {
                    foreach (string p in labPerms)
                    {
                        if (!string.IsNullOrWhiteSpace(p))
                            perms.Add(p.Trim());
                    }
                }
            }
            catch
            {
                // 忽略第三方权限提供器异常，避免影响主流程
            }

            // 2. SCP:SL 原版 PlayerPermissions 位掩码
            if (player.UserGroup != null && player.UserGroup.Permissions != 0)
            {
                ulong mask = player.UserGroup.Permissions;
                foreach (PlayerPermissions flag in Enum.GetValues(typeof(PlayerPermissions)))
                {
                    ulong flagVal = (ulong)flag;
                    if (flagVal != 0 && (mask & flagVal) == flagVal)
                    {
                        perms.Add($"vanilla.{flag}");
                    }
                }
            }

            return perms;
        }

        private List<PermissionRankItem> GetPermissionRankingsUnsafe()
        {
            Dictionary<string, (int count, HashSet<string> admins, bool uncollected)> map =
                new Dictionary<string, (int, HashSet<string>, bool)>(StringComparer.OrdinalIgnoreCase);

            foreach (AdminActionRecord action in _actions)
            {
                bool uncollected = action.PermissionCaptureState == PermissionCaptureState.Uncollected ||
                                   string.IsNullOrWhiteSpace(action.PermissionNode);

                string key = uncollected
                    ? $"[未采集] {action.CommandName}"
                    : action.PermissionNode;

                if (!map.TryGetValue(key, out var tuple))
                {
                    tuple = (0, new HashSet<string>(StringComparer.OrdinalIgnoreCase), uncollected);
                }

                tuple.count++;
                tuple.admins.Add(action.AdminUserId);
                map[key] = tuple;
            }

            return map.Select(kvp => new PermissionRankItem
            {
                PermissionNode = kvp.Key,
                UsageCount = kvp.Value.count,
                DistinctAdminCount = kvp.Value.admins.Count,
                IsUncollected = kvp.Value.uncollected
            })
            .OrderByDescending(x => x.UsageCount)
            .ThenBy(x => x.PermissionNode, StringComparer.OrdinalIgnoreCase)
            .ToList();
        }

        private AdminRoundProfile UpsertAdminProfileUnsafe(
            string userId,
            string nickname,
            string groupName,
            bool isOnline,
            bool isConsole,
            HashSet<string> ownedPermissions,
            DateTime now)
        {
            if (!_admins.TryGetValue(userId, out AdminRoundProfile profile))
            {
                profile = new AdminRoundProfile
                {
                    UserId = userId,
                    Nickname = nickname,
                    GroupName = groupName,
                    IsOnline = isOnline,
                    IsServerConsole = isConsole,
                    FirstSeenUtc = now,
                    LastSeenUtc = now
                };
                _admins[userId] = profile;
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(nickname))
                    profile.Nickname = nickname;
                if (!string.IsNullOrWhiteSpace(groupName))
                    profile.GroupName = groupName;
                profile.IsOnline = isOnline;
                profile.LastSeenUtc = now;
            }

            if (ownedPermissions != null)
            {
                foreach (string p in ownedPermissions)
                {
                    profile.OwnedPermissions.Add(p);
                }
            }

            return profile;
        }

        private static AdminRoundProfile CloneAdmin(AdminRoundProfile src)
        {
            return new AdminRoundProfile
            {
                UserId = src.UserId,
                Nickname = src.Nickname,
                GroupName = src.GroupName,
                IsOnline = src.IsOnline,
                IsServerConsole = src.IsServerConsole,
                FirstSeenUtc = src.FirstSeenUtc,
                LastSeenUtc = src.LastSeenUtc,
                LastActionUtc = src.LastActionUtc,
                OwnedPermissions = new HashSet<string>(src.OwnedPermissions, StringComparer.OrdinalIgnoreCase),
                UsedPermissionCounts = new Dictionary<string, int>(src.UsedPermissionCounts, StringComparer.OrdinalIgnoreCase),
                UsedCommandCounts = new Dictionary<string, int>(src.UsedCommandCounts, StringComparer.OrdinalIgnoreCase),
                AffectedPlayerIds = new HashSet<string>(src.AffectedPlayerIds, StringComparer.OrdinalIgnoreCase),
                TotalActions = src.TotalActions,
                SuccessfulActions = src.SuccessfulActions,
                FailedActions = src.FailedActions,
                HighRiskActions = src.HighRiskActions,
                UncollectedPermissionActions = src.UncollectedPermissionActions,
                AlertCount = src.AlertCount,
                CumulativeRiskScore = src.CumulativeRiskScore
            };
        }

        private static PlayerRoundRecord ClonePlayer(PlayerRoundRecord src)
        {
            return new PlayerRoundRecord
            {
                UserId = src.UserId,
                Nickname = src.Nickname,
                LastPlayerId = src.LastPlayerId,
                IsOnline = src.IsOnline,
                IsAdmin = src.IsAdmin,
                GroupName = src.GroupName,
                FirstJoinedUtc = src.FirstJoinedUtc,
                LastLeftUtc = src.LastLeftUtc,
                JoinCount = src.JoinCount,
                LeaveCount = src.LeaveCount,
                AdminActionInvolvementCount = src.AdminActionInvolvementCount,
                SessionEvents = src.SessionEvents.ToList(),
                Punishments = src.Punishments.ToList(),
                RelatedActionRecordIds = src.RelatedActionRecordIds.ToList()
            };
        }

        private static string GenerateRoundId()
        {
            return $"{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N").Substring(0, 6)}";
        }
    }
}
