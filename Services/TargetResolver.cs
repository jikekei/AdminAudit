using System;
using System.Collections.Generic;
using System.Linq;
using AdminAudit.Models;
using LabApi.Features.Wrappers;

namespace AdminAudit.Services
{
    /// <summary>
    /// 从管理指令参数中安全解析操作目标玩家（支持 SCP:SL RA 的 PlayerId、多目标 1.2.3、UserID 与昵称）。
    /// 对无法可靠识别的目标返回空并标记未解析，绝不猜测伪造。
    /// </summary>
    public static class TargetResolver
    {
        public static List<TargetPlayerInfo> ResolveTargets(
            IReadOnlyList<string> args,
            CommandTranslationEntry translation,
            Player actor,
            out bool resolved)
        {
            List<TargetPlayerInfo> results = new List<TargetPlayerInfo>();
            resolved = false;

            if (args == null || args.Count == 0 || translation == null || translation.TargetArgIndex < 0)
                return results;

            if (translation.TargetArgIndex >= args.Count)
                return results;

            string rawToken = args[translation.TargetArgIndex]?.Trim();
            if (string.IsNullOrWhiteSpace(rawToken))
                return results;

            // 支持全服通配符 "*" / "all"
            if (rawToken.Equals("*", StringComparison.OrdinalIgnoreCase) ||
                rawToken.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                foreach (Player p in Player.ReadyList)
                {
                    if (p == null || p.IsHost || p.IsNpc)
                        continue;

                    AddUniqueTarget(results, p, actor);
                }

                resolved = results.Count > 0;
                return results;
            }

            // 支持 RA 常见的点号/逗号分隔多目标，如 "3.5.12." 或 "3,5"
            string[] tokens = rawToken.Split(new[] { '.', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
                return results;

            // 特殊情况：如果包含 '@' 说明可能是 UserId（如 76561198xxx@steam），不应按点号拆分
            if (rawToken.Contains("@"))
            {
                tokens = new[] { rawToken };
            }

            foreach (string token in tokens)
            {
                string t = token.Trim();
                if (string.IsNullOrEmpty(t))
                    continue;

                if (t.Equals("me", StringComparison.OrdinalIgnoreCase) || t.Equals("self", StringComparison.OrdinalIgnoreCase))
                {
                    if (actor != null && !actor.IsHost)
                        AddUniqueTarget(results, actor, actor);
                    continue;
                }

                if (int.TryParse(t, out int playerId))
                {
                    if (Player.TryGet(playerId, out Player byId) && byId != null)
                        AddUniqueTarget(results, byId, actor);
                    continue;
                }

                if (Player.TryGet(t, out Player byUserId) && byUserId != null)
                {
                    AddUniqueTarget(results, byUserId, actor);
                    continue;
                }

                Player byNick = Player.ReadyList.FirstOrDefault(p =>
                    p != null &&
                    !p.IsHost &&
                    (!string.IsNullOrEmpty(p.Nickname) && p.Nickname.Equals(t, StringComparison.OrdinalIgnoreCase) ||
                     !string.IsNullOrEmpty(p.DisplayName) && p.DisplayName.Equals(t, StringComparison.OrdinalIgnoreCase)));

                if (byNick != null)
                {
                    AddUniqueTarget(results, byNick, actor);
                }
            }

            resolved = results.Count > 0;
            return results;
        }

        public static string ExtractReason(IReadOnlyList<string> args, CommandTranslationEntry translation, out bool hasExplicitReason)
        {
            hasExplicitReason = false;
            if (args == null || translation == null || translation.ReasonArgIndex < 0 || translation.ReasonArgIndex >= args.Count)
                return string.Empty;

            string reason = string.Join(" ", args.Skip(translation.ReasonArgIndex)).Trim();
            if (string.IsNullOrWhiteSpace(reason))
                return string.Empty;

            // 排除过短的无意义占位符（如 "."、"-"、"1"）
            if (reason.Length >= 2 && !reason.All(c => c == '.' || c == '-' || c == '_'))
            {
                hasExplicitReason = true;
            }

            return reason;
        }

        private static void AddUniqueTarget(List<TargetPlayerInfo> list, Player target, Player actor)
        {
            if (target == null)
                return;

            string uid = target.UserId ?? $"pid:{target.PlayerId}";
            if (list.Any(x => x.UserId.Equals(uid, StringComparison.OrdinalIgnoreCase)))
                return;

            bool isSelf = actor != null &&
                          !string.IsNullOrEmpty(actor.UserId) &&
                          !string.IsNullOrEmpty(target.UserId) &&
                          actor.UserId.Equals(target.UserId, StringComparison.OrdinalIgnoreCase);

            list.Add(new TargetPlayerInfo
            {
                UserId = uid,
                Nickname = target.Nickname ?? target.DisplayName ?? uid,
                PlayerId = target.PlayerId,
                IsSelf = isSelf
            });
        }
    }
}
