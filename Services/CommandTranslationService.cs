using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AdminAudit.Models;
using CommandSystem;
using LabApi.Features.Console;
using LabApi.Features.Wrappers;

namespace AdminAudit.Services
{
    /// <summary>
    /// 管理指令中文翻译与权限节点映射服务。
    /// 支持内置原生+常见第三方指令库、JSON 自定义覆盖、自动扫描已注册指令，绝不修改原有指令逻辑。
    /// </summary>
    public sealed class CommandTranslationService
    {
        private readonly object _sync = new object();
        private readonly Dictionary<string, CommandTranslationEntry> _byCommand = new Dictionary<string, CommandTranslationEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _aliasToCommand = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private string _filePath = string.Empty;

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() }
        };

        public string FilePath => _filePath;

        public void Initialize(string translationFilePath)
        {
            _filePath = translationFilePath;

            lock (_sync)
            {
                _byCommand.Clear();
                _aliasToCommand.Clear();

                foreach (CommandTranslationEntry builtIn in BuildDefaultEntries())
                {
                    RegisterEntryUnsafe(builtIn);
                }
            }

            if (File.Exists(_filePath))
            {
                LoadFromFile(_filePath);
            }
            else
            {
                SaveToFile();
            }
        }

        public bool Reload()
        {
            if (string.IsNullOrWhiteSpace(_filePath))
                return false;

            Initialize(_filePath);
            return true;
        }

        /// <summary>
        /// 自动扫描 LabAPI / CommandSystem 已注册的管理与控制台指令，收录未知指令并保留原始名称。
        /// </summary>
        public int DiscoverRegisteredCommands(bool saveIfChanged)
        {
            int addedCount = 0;

            try
            {
                IEnumerable<ICommand>[] sources =
                {
                    Server.RemoteAdminCommandHandler?.AllCommands,
                    Server.GameConsoleCommandHandler?.AllCommands,
                    Server.ClientCommandHandler?.AllCommands
                };

                lock (_sync)
                {
                    foreach (IEnumerable<ICommand> source in sources)
                    {
                        if (source == null)
                            continue;

                        foreach (ICommand cmd in source)
                        {
                            if (cmd == null || string.IsNullOrWhiteSpace(cmd.Command))
                                continue;

                            string key = cmd.Command.Trim().ToLowerInvariant();
                            if (_byCommand.ContainsKey(key) || _aliasToCommand.ContainsKey(key))
                            {
                                // 补充可能新增的别名映射
                                if (_byCommand.TryGetValue(key, out CommandTranslationEntry existing) && cmd.Aliases != null)
                                {
                                    foreach (string alias in cmd.Aliases)
                                    {
                                        if (string.IsNullOrWhiteSpace(alias))
                                            continue;

                                        string normAlias = alias.Trim().ToLowerInvariant();
                                        if (!_aliasToCommand.ContainsKey(normAlias))
                                        {
                                            _aliasToCommand[normAlias] = existing.Command;
                                            if (!existing.Aliases.Contains(normAlias, StringComparer.OrdinalIgnoreCase))
                                                existing.Aliases.Add(normAlias);
                                        }
                                    }
                                }
                                continue;
                            }

                            CommandTranslationEntry discovered = new CommandTranslationEntry
                            {
                                Command = key,
                                Aliases = cmd.Aliases?.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim().ToLowerInvariant()).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? new List<string>(),
                                ChineseName = string.Empty,
                                Description = string.IsNullOrWhiteSpace(cmd.Description) ? "自动发现的已注册指令（尚未配置中文翻译）" : cmd.Description.Trim(),
                                Usage = cmd is IUsageProvider usage && usage.Usage != null && usage.Usage.Length > 0
                                    ? string.Join(" ", usage.Usage)
                                    : string.Empty,
                                PermissionNode = string.Empty,
                                Category = CommandCategory.ThirdParty,
                                IsHighRisk = false,
                                DefaultRiskWeight = 1.0,
                                TargetArgIndex = -1,
                                ReasonArgIndex = -1,
                                IsAutoDiscovered = true
                            };

                            RegisterEntryUnsafe(discovered);
                            addedCount++;
                        }
                    }
                }

                if (addedCount > 0 && saveIfChanged)
                {
                    SaveToFile();
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"[AdminAudit] 自动扫描已注册指令时发生异常：{ex.Message}");
            }

            return addedCount;
        }

        public CommandTranslationEntry Resolve(string commandNameOrAlias, ICommand commandInstance = null)
        {
            string lookup = !string.IsNullOrWhiteSpace(commandInstance?.Command)
                ? commandInstance.Command.Trim().ToLowerInvariant()
                : (commandNameOrAlias ?? string.Empty).Trim().ToLowerInvariant();

            string rawLookup = (commandNameOrAlias ?? string.Empty).Trim().ToLowerInvariant();

            lock (_sync)
            {
                if (!string.IsNullOrEmpty(lookup))
                {
                    if (_byCommand.TryGetValue(lookup, out CommandTranslationEntry direct))
                        return direct;

                    if (_aliasToCommand.TryGetValue(lookup, out string canonical) && _byCommand.TryGetValue(canonical, out CommandTranslationEntry viaAlias))
                        return viaAlias;
                }

                if (!string.IsNullOrEmpty(rawLookup))
                {
                    if (_byCommand.TryGetValue(rawLookup, out CommandTranslationEntry directRaw))
                        return directRaw;

                    if (_aliasToCommand.TryGetValue(rawLookup, out string canonicalRaw) && _byCommand.TryGetValue(canonicalRaw, out CommandTranslationEntry viaRawAlias))
                        return viaRawAlias;
                }
            }

            // 未知指令：保留原始名称，权限节点留空（标记为未采集）
            return new CommandTranslationEntry
            {
                Command = string.IsNullOrEmpty(lookup) ? rawLookup : lookup,
                ChineseName = string.Empty,
                Description = commandInstance?.Description ?? string.Empty,
                PermissionNode = string.Empty,
                Category = CommandCategory.Unknown,
                IsHighRisk = false,
                DefaultRiskWeight = 1.0,
                TargetArgIndex = -1,
                ReasonArgIndex = -1,
                IsAutoDiscovered = true
            };
        }

        public List<CommandTranslationEntry> Search(string keyword)
        {
            string q = (keyword ?? string.Empty).Trim();

            lock (_sync)
            {
                if (string.IsNullOrEmpty(q))
                {
                    return _byCommand.Values.OrderBy(e => e.Command, StringComparer.OrdinalIgnoreCase).ToList();
                }

                return _byCommand.Values
                    .Where(e =>
                        e.Command.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        e.Aliases.Any(a => a.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(e.ChineseName) && e.ChineseName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(e.Description) && e.Description.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(e.PermissionNode) && e.PermissionNode.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                    .OrderBy(e => e.Command, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }

        public int Count
        {
            get
            {
                lock (_sync)
                {
                    return _byCommand.Count;
                }
            }
        }

        private void LoadFromFile(string path)
        {
            try
            {
                List<CommandTranslationEntry> entries;
                using (FileStream fs = File.OpenRead(path))
                {
                    entries = JsonSerializer.Deserialize<List<CommandTranslationEntry>>(fs, JsonOptions);
                }
                if (entries == null)
                    return;

                lock (_sync)
                {
                    foreach (CommandTranslationEntry entry in entries)
                    {
                        if (entry == null || string.IsNullOrWhiteSpace(entry.Command))
                            continue;

                        entry.Command = entry.Command.Trim().ToLowerInvariant();
                        RegisterEntryUnsafe(entry);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"[AdminAudit] 读取指令中文翻译文件失败 ({path})：{ex.Message}");
            }
        }

        public void SaveToFile()
        {
            if (string.IsNullOrWhiteSpace(_filePath))
                return;

            try
            {
                string dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                List<CommandTranslationEntry> snapshot;
                lock (_sync)
                {
                    snapshot = _byCommand.Values
                        .OrderBy(e => e.IsAutoDiscovered)
                        .ThenBy(e => e.Command, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }

                string json = JsonSerializer.Serialize(snapshot, JsonOptions);
                File.WriteAllText(_filePath, json);
            }
            catch (Exception ex)
            {
                Logger.Error($"[AdminAudit] 保存指令中文翻译文件失败 ({_filePath})：{ex.Message}");
            }
        }

        private void RegisterEntryUnsafe(CommandTranslationEntry entry)
        {
            string key = entry.Command.Trim().ToLowerInvariant();
            entry.Command = key;
            entry.Aliases ??= new List<string>();
            _byCommand[key] = entry;
            _aliasToCommand[key] = key;

            foreach (string alias in entry.Aliases)
            {
                if (string.IsNullOrWhiteSpace(alias))
                    continue;
                _aliasToCommand[alias.Trim().ToLowerInvariant()] = key;
            }
        }

        public static List<CommandTranslationEntry> BuildDefaultEntries()
        {
            return new List<CommandTranslationEntry>
            {
                // 处罚与纪律管理
                Create("kick", new[] { "k" }, "踢出玩家", "将指定玩家踢出当前服务器", "kick <玩家ID> [原因]", "ra.kick", CommandCategory.Moderation, true, 2.5, 0, 1),
                Create("ban", new[] { "b" }, "封禁玩家", "按时长封禁指定玩家", "ban <玩家ID> <时长> [原因]", "ra.ban", CommandCategory.Moderation, true, 4.0, 0, 2),
                Create("unban", new[] { "ub" }, "解除封禁", "解除指定 UserID 或 IP 的封禁", "unban <id/ip> <目标>", "ra.unban", CommandCategory.Moderation, true, 3.0, -1, -1),
                Create("offlineban", new[] { "oban" }, "离线封禁", "封禁当前不在线的玩家", "offlineban <UserID/IP> <时长> [原因]", "ra.ban", CommandCategory.Moderation, true, 4.0, -1, 2),
                Create("mute", Array.Empty<string>(), "语音禁言", "禁止指定玩家使用语音聊天", "mute <玩家ID>", "ra.mute", CommandCategory.Moderation, false, 1.5, 0, -1),
                Create("unmute", Array.Empty<string>(), "解除语音禁言", "恢复指定玩家的语音聊天权限", "unmute <玩家ID>", "ra.mute", CommandCategory.Moderation, false, 1.0, 0, -1),
                Create("imute", Array.Empty<string>(), "广播室禁言", "禁止指定玩家使用设施广播（Intercom）", "imute <玩家ID>", "ra.mute", CommandCategory.Moderation, false, 1.5, 0, -1),
                Create("iunmute", Array.Empty<string>(), "解除广播室禁言", "恢复指定玩家的设施广播权限", "iunmute <玩家ID>", "ra.mute", CommandCategory.Moderation, false, 1.0, 0, -1),

                // 角色控制
                Create("forceclass", new[] { "fc", "class" }, "强制更换角色", "强制修改指定玩家的阵营或角色", "forceclass <玩家ID> <角色ID/名称>", "ra.forceclass", CommandCategory.RoleControl, true, 2.5, 0, -1),
                Create("overwatch", new[] { "ovr" }, "切换监视模式", "开启或关闭玩家的监视者（Overwatch）模式", "overwatch <玩家ID> [enable/disable]", "ra.overwatch", CommandCategory.RoleControl, false, 1.5, 0, -1),

                // 玩法干预与属性修改
                Create("god", Array.Empty<string>(), "开启/关闭无敌模式", "为指定玩家开启或关闭无敌状态", "god <玩家ID> [enable/disable]", "ra.god", CommandCategory.GameplayAlter, true, 3.0, 0, -1),
                Create("give", new[] { "g" }, "给予物品", "向指定玩家背包发放指定物品", "give <玩家ID> <物品ID/名称>", "ra.give", CommandCategory.GameplayAlter, true, 3.0, 0, -1),
                Create("clearinventory", new[] { "ci", "clearinv" }, "清空背包", "清空指定玩家的所有物品", "clearinventory <玩家ID>", "ra.inventory", CommandCategory.GameplayAlter, false, 1.5, 0, -1),
                Create("heal", new[] { "hp" }, "治疗玩家", "恢复或设置指定玩家的生命值", "heal <玩家ID> [数值]", "ra.heal", CommandCategory.GameplayAlter, true, 2.0, 0, -1),
                Create("bring", Array.Empty<string>(), "拉取玩家到身边", "将指定玩家传送至管理员当前位置", "bring <玩家ID>", "ra.teleport", CommandCategory.GameplayAlter, true, 2.0, 0, -1),
                Create("goto", Array.Empty<string>(), "传送到玩家身边", "将管理员传送至指定玩家所在位置", "goto <玩家ID>", "ra.teleport", CommandCategory.GameplayAlter, false, 1.5, 0, -1),
                Create("tp", new[] { "teleport" }, "传送玩家", "将指定玩家传送到目标位置或房间", "tp <玩家ID> <目标>", "ra.teleport", CommandCategory.GameplayAlter, true, 2.0, 0, -1),
                Create("noclip", new[] { "nc" }, "穿墙模式", "开启或关闭指定玩家的穿墙飞行模式", "noclip <玩家ID> [enable/disable]", "ra.noclip", CommandCategory.GameplayAlter, true, 2.5, 0, -1),
                Create("bypass", new[] { "bp" }, "权限绕过模式", "开启或关闭无视门禁权限的 Bypass 模式", "bypass <玩家ID> [enable/disable]", "ra.bypass", CommandCategory.GameplayAlter, true, 2.5, 0, -1),
                Create("effect", new[] { "pfx" }, "施加状态效果", "为指定玩家添加或移除状态效果（如加速/207等）", "effect <玩家ID> <效果名> <强度> [时长]", "ra.effect", CommandCategory.GameplayAlter, true, 2.5, 0, -1),
                Create("kill", Array.Empty<string>(), "处决玩家", "立即击杀指定玩家", "kill <玩家ID>", "ra.kill", CommandCategory.GameplayAlter, true, 2.5, 0, -1),
                Create("size", Array.Empty<string>(), "修改玩家体型", "修改指定玩家的模型缩放比例", "size <玩家ID> <x> <y> <z>", "ra.size", CommandCategory.GameplayAlter, false, 1.5, 0, -1),
                Create("ammo", Array.Empty<string>(), "给予弹药", "为指定玩家补充弹药", "ammo <玩家ID> <弹药类型> <数量>", "ra.give", CommandCategory.GameplayAlter, true, 2.0, 0, -1),
                Create("strip", Array.Empty<string>(), "缴械玩家", "移除指定玩家身上的武器和物品", "strip <玩家ID>", "ra.inventory", CommandCategory.GameplayAlter, false, 1.5, 0, -1),
                Create("jail", Array.Empty<string>(), "关押玩家", "将指定玩家传送至小黑屋/临时关押区", "jail <玩家ID>", "ra.jail", CommandCategory.Moderation, true, 2.0, 0, -1),

                // 服务器与回合控制
                Create("roundrestart", new[] { "rr", "restart" }, "重启回合", "强制结束并重启当前回合", "roundrestart", "ra.roundrestart", CommandCategory.ServerControl, true, 4.5, -1, -1),
                Create("roundlock", new[] { "rl" }, "锁定回合", "开启或关闭回合锁定，阻止回合自动结束", "roundlock", "ra.roundlock", CommandCategory.ServerControl, true, 2.5, -1, -1),
                Create("lobbylock", new[] { "ll" }, "锁定大厅", "阻止大厅自动开始回合", "lobbylock", "ra.lobbylock", CommandCategory.ServerControl, false, 1.5, -1, -1),
                Create("forcestart", new[] { "fs" }, "强制开始回合", "立即结束等待阶段并开始回合", "forcestart", "ra.forcestart", CommandCategory.ServerControl, false, 1.5, -1, -1),
                Create("warhead", new[] { "alpha", "nuke" }, "控制阿尔法核弹", "启动、取消、锁定或立即引爆设施核弹", "warhead <start/stop/detonate/lock>", "ra.warhead", CommandCategory.ServerControl, true, 4.0, -1, -1),
                Create("cassie", Array.Empty<string>(), "发送设施语音广播", "播放 C.A.S.S.I.E 设施播报", "cassie <播报内容>", "ra.cassie", CommandCategory.ServerControl, false, 1.0, -1, -1),
                Create("broadcast", new[] { "bc" }, "全服文字公告", "向全服玩家屏幕顶部发送公告", "broadcast <时长> <内容>", "ra.broadcast", CommandCategory.ServerControl, false, 1.0, -1, -1),
                Create("pbc", new[] { "playerbroadcast" }, "私聊文字公告", "向指定玩家发送屏幕公告", "pbc <玩家ID> <时长> <内容>", "ra.broadcast", CommandCategory.ServerControl, false, 1.0, 0, -1),
                Create("server_event", new[] { "event" }, "触发服务器事件", "触发刷新波次（MTF/混沌）等服务器事件", "server_event <事件名>", "ra.server_event", CommandCategory.ServerControl, true, 3.0, -1, -1),
                Create("open", Array.Empty<string>(), "强制开门", "远程打开指定设施门", "open <门名称>", "ra.doors", CommandCategory.ServerControl, false, 1.5, -1, -1),
                Create("close", Array.Empty<string>(), "强制关门", "远程关闭指定设施门", "close <门名称>", "ra.doors", CommandCategory.ServerControl, false, 1.5, -1, -1),
                Create("lock", Array.Empty<string>(), "锁定设施门", "远程锁定指定设施门", "lock <门名称>", "ra.doors", CommandCategory.ServerControl, false, 1.5, -1, -1),
                Create("unlock", Array.Empty<string>(), "解锁设施门", "远程解锁指定设施门", "unlock <门名称>", "ra.doors", CommandCategory.ServerControl, false, 1.0, -1, -1),
                Create("destroy", Array.Empty<string>(), "摧毁设施门", "远程摧毁指定设施门", "destroy <门名称>", "ra.doors", CommandCategory.ServerControl, true, 2.5, -1, -1),
                Create("overcharge", new[] { "oc" }, "设施断电", "触发全设施或区域断电效果", "overcharge <时长>", "ra.facility", CommandCategory.ServerControl, false, 2.0, -1, -1),
                Create("cleanup", Array.Empty<string>(), "清理地图实体", "清理地面掉落物品或尸体", "cleanup <items/ragdolls>", "ra.cleanup", CommandCategory.ServerControl, false, 1.0, -1, -1),

                // 权限与配置管理
                Create("setgroup", Array.Empty<string>(), "临时设置权限组", "临时修改指定玩家的 RA 权限组", "setgroup <玩家ID> <组名>", "ra.setgroup", CommandCategory.PermissionAdmin, true, 5.0, 0, -1),
                Create("perm", new[] { "permissions", "perms" }, "管理插件权限", "查看或修改 LabAPI/插件权限配置", "perm <子指令>", "labapi.permissions", CommandCategory.PermissionAdmin, true, 4.5, -1, -1),
                Create("reload", Array.Empty<string>(), "重载服务器配置", "重新加载服务器配置或权限文件", "reload [目标]", "ra.reload", CommandCategory.PermissionAdmin, true, 3.0, -1, -1),

                // 常见第三方插件指令示例（AutoEvent / CustomRoles / CustomItems / RespawnTimer 等）
                Create("ev", new[] { "autoevent" }, "小游戏活动控制（AutoEvent）", "启动、停止或管理 AutoEvent 小游戏活动", "ev <run/stop/list>", "plugin.autoevent", CommandCategory.ThirdParty, true, 2.5, -1, -1),
                Create("cr", new[] { "customrole", "ucr" }, "自定义角色管理", "为玩家赋予或管理第三方自定义角色", "cr <子指令> <玩家ID>", "plugin.customroles", CommandCategory.ThirdParty, true, 2.5, 1, -1),
                Create("ci", new[] { "customitem" }, "自定义物品管理", "向玩家发放第三方自定义物品", "ci <give> <物品> <玩家ID>", "plugin.customitems", CommandCategory.ThirdParty, true, 2.5, 2, -1),
                Create("rocket", Array.Empty<string>(), "发射火箭恶搞（第三方）", "将指定玩家以火箭形式发射升空并击杀", "rocket <玩家ID>", "plugin.fun.rocket", CommandCategory.ThirdParty, true, 2.0, 0, -1),
                Create("explode", Array.Empty<string>(), "引爆玩家（第三方）", "在指定玩家位置生成爆炸", "explode <玩家ID>", "plugin.fun.explode", CommandCategory.ThirdParty, true, 2.5, 0, -1)
            };
        }

        private static CommandTranslationEntry Create(
            string cmd,
            string[] aliases,
            string zhName,
            string desc,
            string usage,
            string perm,
            CommandCategory category,
            bool isHighRisk,
            double riskWeight,
            int targetArgIndex,
            int reasonArgIndex)
        {
            return new CommandTranslationEntry
            {
                Command = cmd,
                Aliases = aliases.ToList(),
                ChineseName = zhName,
                Description = desc,
                Usage = usage,
                PermissionNode = perm,
                Category = category,
                IsHighRisk = isHighRisk,
                DefaultRiskWeight = riskWeight,
                TargetArgIndex = targetArgIndex,
                ReasonArgIndex = reasonArgIndex,
                IsAutoDiscovered = false
            };
        }
    }
}
