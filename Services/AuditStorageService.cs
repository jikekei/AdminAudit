using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using AdminAudit.Models;
using LabApi.Features.Console;

namespace AdminAudit.Services
{
    /// <summary>
    /// 异步审计存储服务：通过内存队列 + 单后台写入线程落盘，完全避免主线程同步磁盘 I/O。
    /// 支持：
    /// 1. 单局 JSON 快照归档与 NDJSON 实时流（按 RetentionDays 清理）；
    /// 2. 永久本地可读文本日志（按 端口号/年/月/日/回合时间.log 分类，永不自动删除）。
    /// </summary>
    public sealed class AuditStorageService : IDisposable
    {
        private readonly ConcurrentQueue<Func<Task>> _workQueue = new ConcurrentQueue<Func<Task>>();
        private readonly SemaphoreSlim _signal = new SemaphoreSlim(0);
        private CancellationTokenSource _cts;
        private Task _workerTask;
        private string _storageDirectory = string.Empty;
        private string _permanentLogDirectory = string.Empty;
        private bool _enablePermanentTextLog = true;
        private int _retentionDays = 30;
        private bool _isRunning;

        private static readonly JsonSerializerOptions PrettyJsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() }
        };

        private static readonly JsonSerializerOptions CompactJsonOptions = new JsonSerializerOptions
        {
            WriteIndented = false,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() }
        };

        public string StorageDirectory => _storageDirectory;
        public string PermanentLogDirectory => _permanentLogDirectory;

        public void Start(string storageDirectory, int retentionDays, string permanentLogDirectory = null, bool enablePermanentTextLog = true)
        {
            if (_isRunning)
                return;

            _storageDirectory = storageDirectory;
            _retentionDays = retentionDays;
            _enablePermanentTextLog = enablePermanentTextLog;
            _permanentLogDirectory = string.IsNullOrWhiteSpace(permanentLogDirectory)
                ? Path.Combine(storageDirectory, "permanent_logs")
                : permanentLogDirectory;

            if (!Directory.Exists(_storageDirectory))
                Directory.CreateDirectory(_storageDirectory);

            if (_enablePermanentTextLog && !Directory.Exists(_permanentLogDirectory))
                Directory.CreateDirectory(_permanentLogDirectory);

            _cts = new CancellationTokenSource();
            _isRunning = true;
            _workerTask = Task.Run(() => WorkerLoopAsync(_cts.Token));

            EnqueueCleanupExpiredArchives();
        }

        /// <summary>
        /// 计算永久本地日志路径：&lt;根目录&gt;/&lt;端口号&gt;/&lt;年-月&gt;/&lt;月-日&gt;/Round_&lt;时-分-秒&gt;_&lt;回合短ID&gt;.log
        /// </summary>
        public string BuildPermanentLogFilePath(int serverPort, DateTime roundStartedUtc, string roundId)
        {
            DateTime localStart = roundStartedUtc.ToLocalTime();
            string portFolder = serverPort > 0 ? serverPort.ToString() : "unknown_port";
            string yearMonthFolder = localStart.ToString("yyyy-MM");
            string dayFolder = localStart.ToString("M-dd");

            string shortRound = string.IsNullOrWhiteSpace(roundId)
                ? "round"
                : SanitizeFileName(roundId.Length > 6 ? roundId.Substring(roundId.Length - 6) : roundId);

            string fileName = $"Round_{localStart:HH-mm-ss}_{shortRound}.log";
            return Path.Combine(_permanentLogDirectory, portFolder, yearMonthFolder, dayFolder, fileName);
        }

        /// <summary>
        /// 永久记录管理员执行的指令到本地分类日志文件（永不自动清理）。
        /// </summary>
        public string EnqueuePermanentActionLog(AdminActionRecord record, int serverPort, DateTime roundStartedUtc)
        {
            if (!_isRunning || !_enablePermanentTextLog || record == null)
                return string.Empty;

            string filePath = BuildPermanentLogFilePath(serverPort, roundStartedUtc, record.RoundId);
            DateTime localStart = roundStartedUtc.ToLocalTime();

            EnqueueWork(async () =>
            {
                EnsurePermanentLogFileHeader(filePath, serverPort, localStart, record.RoundId);

                string targets = record.Targets != null && record.Targets.Count > 0
                    ? string.Join(", ", record.Targets.Select(t => $"{t.Nickname}({t.UserId}){(t.IsSelf ? "[自己]" : string.Empty)}"))
                    : "无/未识别";

                string perm = record.PermissionCaptureState == PermissionCaptureState.Uncollected || string.IsNullOrWhiteSpace(record.PermissionNode)
                    ? "[未采集]"
                    : record.PermissionNode;

                string zh = record.HasTranslation ? record.ChineseName : $"{record.CommandName}(未配置中文翻译)";
                string riskTag = record.IsHighRisk ? "[高危]" : string.Empty;
                string resultStr = record.Succeeded ? "成功" : "失败";
                string replyPart = string.IsNullOrWhiteSpace(record.ResponseSummary) ? string.Empty : $" | 返回: {record.ResponseSummary}";

                string line =
                    $"[{record.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}] [{record.CommandChannel}] {riskTag}" +
                    $"管理员: {record.AdminNickname} ({record.AdminUserId} | 组:{record.AdminGroupName}) | " +
                    $"指令: {record.FullCommandText} | 中文: {zh} | 权限: {perm} | 目标: {targets} | 结果: {resultStr}{replyPart}" +
                    Environment.NewLine;

                await AppendTextAsync(filePath, line).ConfigureAwait(false);
            });

            return filePath;
        }

        /// <summary>
        /// 在同一回合永久文本日志中追加疑似乱权告警记录（便于负责人对照上下文）。
        /// </summary>
        public void EnqueuePermanentAlertLog(AbuseAlertRecord alert, int serverPort, DateTime roundStartedUtc)
        {
            if (!_isRunning || !_enablePermanentTextLog || alert == null)
                return;

            string filePath = BuildPermanentLogFilePath(serverPort, roundStartedUtc, alert.RoundId);
            DateTime localStart = roundStartedUtc.ToLocalTime();

            EnqueueWork(async () =>
            {
                EnsurePermanentLogFileHeader(filePath, serverPort, localStart, alert.RoundId);

                string riskCn = alert.RiskLevel switch
                {
                    RiskLevel.High => "高风险",
                    RiskLevel.Medium => "中风险",
                    _ => "低风险"
                };

                string involved = alert.InvolvedPlayers != null && alert.InvolvedPlayers.Count > 0
                    ? string.Join(", ", alert.InvolvedPlayers)
                    : "无明确目标";

                string line =
                    $"[{alert.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}] [乱权告警-{riskCn} | 评分:{alert.RiskScore:F1}] " +
                    $"管理员: {alert.AdminNickname} ({alert.AdminUserId} | 组:{alert.AdminGroupName}) | " +
                    $"规则: {alert.RuleDisplayName} | 指令: {alert.CommandName}({alert.ChineseCommandName}) | 权限: {alert.PermissionNode} | " +
                    $"涉及玩家: {involved} | 原因: {alert.TriggerReason}" +
                    Environment.NewLine;

                await AppendTextAsync(filePath, line).ConfigureAwait(false);
            });
        }

        private static void EnsurePermanentLogFileHeader(string filePath, int serverPort, DateTime localRoundStart, string roundId)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            if (!File.Exists(filePath))
            {
                StringBuilder header = new StringBuilder();
                header.AppendLine("======================================================================");
                header.AppendLine($"AdminAudit 永久管理指令审计日志");
                header.AppendLine("声明       : 本插件为免费开源插件，如果你是付费购买的，说明你被坑了！");
                header.AppendLine("作者GitHub : https://github.com/jikekei?tab=repositories");
                header.AppendLine($"服务器端口 : {serverPort}");
                header.AppendLine($"回合开始   : {localRoundStart:yyyy-MM-dd HH:mm:ss}");
                header.AppendLine($"回合编号   : {roundId}");
                header.AppendLine("======================================================================");
                File.WriteAllText(filePath, header.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            }
        }

        public void EnqueueAppendAction(AdminActionRecord record)
        {
            if (!_isRunning || record == null)
                return;

            EnqueueWork(async () =>
            {
                string liveDir = Path.Combine(_storageDirectory, "live");
                if (!Directory.Exists(liveDir))
                    Directory.CreateDirectory(liveDir);

                string filePath = Path.Combine(liveDir, $"actions_{record.RoundId}.ndjson");
                string line = JsonSerializer.Serialize(record, CompactJsonOptions) + Environment.NewLine;
                await AppendTextAsync(filePath, line).ConfigureAwait(false);
            });
        }

        public void EnqueueAppendAlert(AbuseAlertRecord alert)
        {
            if (!_isRunning || alert == null)
                return;

            EnqueueWork(async () =>
            {
                string liveDir = Path.Combine(_storageDirectory, "live");
                if (!Directory.Exists(liveDir))
                    Directory.CreateDirectory(liveDir);

                string filePath = Path.Combine(liveDir, $"alerts_{alert.RoundId}.ndjson");
                string line = JsonSerializer.Serialize(alert, CompactJsonOptions) + Environment.NewLine;
                await AppendTextAsync(filePath, line).ConfigureAwait(false);
            });
        }

        public string EnqueueSaveRoundSnapshot(RoundAuditSnapshot snapshot)
        {
            if (!_isRunning || snapshot == null)
                return string.Empty;

            string safeRoundId = SanitizeFileName(snapshot.RoundId);
            string filePath = Path.Combine(_storageDirectory, $"round_{safeRoundId}.json");

            EnqueueWork(async () =>
            {
                if (!Directory.Exists(_storageDirectory))
                    Directory.CreateDirectory(_storageDirectory);

                string json = JsonSerializer.Serialize(snapshot, PrettyJsonOptions);
                string tempPath = filePath + ".tmp";
                await WriteAllTextAsync(tempPath, json).ConfigureAwait(false);

                if (File.Exists(filePath))
                    File.Delete(filePath);
                File.Move(tempPath, filePath);
            });

            return filePath;
        }

        public void EnqueueCleanupExpiredArchives()
        {
            if (!_isRunning || _retentionDays <= 0)
                return;

            int days = _retentionDays;
            EnqueueWork(() =>
            {
                try
                {
                    DateTime cutoff = DateTime.UtcNow.AddDays(-days);
                    DeleteExpiredFiles(_storageDirectory, "round_*.json", cutoff);
                    string liveDir = Path.Combine(_storageDirectory, "live");
                    if (Directory.Exists(liveDir))
                    {
                        DeleteExpiredFiles(liveDir, "*.ndjson", cutoff);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn($"[AdminAudit] 清理过期审计归档失败：{ex.Message}");
                }
                return Task.CompletedTask;
            });
        }

        public void StopAndFlush(TimeSpan timeout)
        {
            if (!_isRunning)
                return;

            _isRunning = false;

            try
            {
                _cts?.Cancel();
                _signal.Release();
                _workerTask?.Wait(timeout);
            }
            catch (Exception ex)
            {
                Logger.Warn($"[AdminAudit] 等待审计写入队列刷盘时出现异常：{ex.Message}");
            }
        }

        public void Dispose()
        {
            StopAndFlush(TimeSpan.FromSeconds(3));
            _cts?.Dispose();
            _signal?.Dispose();
        }

        private void EnqueueWork(Func<Task> work)
        {
            _workQueue.Enqueue(work);
            _signal.Release();
        }

        private async Task WorkerLoopAsync(CancellationToken token)
        {
            while (true)
            {
                await DrainQueueAsync().ConfigureAwait(false);

                if (token.IsCancellationRequested)
                    return;

                try
                {
                    await _signal.WaitAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    await DrainQueueAsync().ConfigureAwait(false);
                    return;
                }
            }
        }

        private async Task DrainQueueAsync()
        {
            while (_workQueue.TryDequeue(out Func<Task> work))
            {
                try
                {
                    await work().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    try { Logger.Error($"[AdminAudit] 异步写入审计数据失败：{ex.Message}"); } catch { }
                }
            }
        }

        private static async Task AppendTextAsync(string path, string content)
        {
            using (StreamWriter writer = new StreamWriter(path, append: true, encoding: System.Text.Encoding.UTF8))
            {
                await writer.WriteAsync(content).ConfigureAwait(false);
            }
        }

        private static async Task WriteAllTextAsync(string path, string content)
        {
            using (StreamWriter writer = new StreamWriter(path, append: false, encoding: System.Text.Encoding.UTF8))
            {
                await writer.WriteAsync(content).ConfigureAwait(false);
            }
        }

        private static void DeleteExpiredFiles(string dir, string pattern, DateTime cutoffUtc)
        {
            if (!Directory.Exists(dir))
                return;

            foreach (string file in Directory.GetFiles(dir, pattern))
            {
                try
                {
                    DateTime lastWrite = File.GetLastWriteTimeUtc(file);
                    if (lastWrite < cutoffUtc)
                    {
                        File.Delete(file);
                    }
                }
                catch
                {
                    // 跳过占用中的文件
                }
            }
        }

        private static string SanitizeFileName(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
                return DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");

            foreach (char c in Path.GetInvalidFileNameChars())
            {
                input = input.Replace(c, '_');
            }
            return input;
        }
    }
}
