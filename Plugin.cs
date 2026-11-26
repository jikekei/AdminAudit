using System;
using System.IO;
using AdminAudit.Configuration;
using AdminAudit.Handlers;
using AdminAudit.Services;
using LabApi.Features.Console;
using LabApi.Loader;
using LabApi.Loader.Features.Paths;
using LabApi.Loader.Features.Plugins;

namespace AdminAudit
{
    /// <summary>
    /// SCP:SL LabAPI 管理权限审计与滥权监测插件主入口。
    /// </summary>
    public sealed class AdminAuditPlugin : Plugin<AdminAuditConfig>
    {
        public static AdminAuditPlugin Instance { get; private set; }

        public override string Name => "AdminAudit";
        public override string Description => "SCP:SL 管理权限使用审计、指令中文翻译与疑似滥权行为监测插件（LabAPI）";
        public override string Author => "jikekei";
        public override Version Version => new Version(1, 0, 0);
        public override Version RequiredApiVersion => new Version(1, 1, 7);

        public string DataDirectory => ConfigurationLoader.GetConfigDirectory(this, false).FullName;

        public CommandTranslationService Translations { get; private set; }
        public AuditTrackerService Tracker { get; private set; }
        public AbuseDetectionService AbuseDetector { get; private set; }
        public AuditStorageService Storage { get; private set; }
        public AuditEventHandler EventHandler { get; private set; }

        public override void Enable()
        {
            if (Instance == this)
                return;

            if (Config == null || !Config.IsEnabled)
            {
                Logger.Info("[AdminAudit] 插件已在配置中禁用。");
                return;
            }

            Instance = this;

            try
            {
                string translationPath = string.IsNullOrWhiteSpace(Config.TranslationFilePath)
                    ? Path.Combine(DataDirectory, "command_translations.json")
                    : Config.TranslationFilePath;

                string defaultLabApiLogsDir = Path.Combine(PathManager.LabApi.FullName, "Logs");

                string storageDir = string.IsNullOrWhiteSpace(Config.DataStorageDirectory)
                    ? Path.Combine(defaultLabApiLogsDir, "AdminAudit_Json")
                    : Config.DataStorageDirectory;

                string permanentLogDir = string.IsNullOrWhiteSpace(Config.PermanentLogDirectory)
                    ? defaultLabApiLogsDir
                    : Config.PermanentLogDirectory;

                Translations = new CommandTranslationService();
                Translations.Initialize(translationPath);

                if (Config.AutoDiscoverRegisteredCommands)
                {
                    Translations.DiscoverRegisteredCommands(Config.SaveAutoDiscoveredTranslations);
                }

                Tracker = new AuditTrackerService();
                Tracker.ResetRound(seedOnlinePlayers: true);

                AbuseDetector = new AbuseDetectionService();
                Storage = new AuditStorageService();
                Storage.Start(storageDir, Config.RetentionDays, permanentLogDir, Config.EnablePermanentTextLog);

                EventHandler = new AuditEventHandler(this);
                EventHandler.Subscribe();

                Logger.Info($"[AdminAudit] 插件已启用 v{Version} | 翻译条目: {Translations.Count} | 归档目录: {storageDir} | 永久日志: {(Config.EnablePermanentTextLog ? permanentLogDir : "已关闭")}");
                Logger.Info("[AdminAudit] 声明：本插件为免费开源插件，如果你是付费购买的，说明你被坑了！作者 GitHub: https://github.com/jikekei?tab=repositories");
            }
            catch (Exception ex)
            {
                Logger.Error($"[AdminAudit] 启动失败，正在回滚资源：{ex}");
                Disable();
            }
        }

        public override void Disable()
        {
            try
            {
                if (Config != null && Config.AutoSaveOnDisable)
                {
                    EventHandler?.SaveCurrentRoundIfNeeded();
                }

                EventHandler?.Unsubscribe();
                Storage?.Dispose();
            }
            catch (Exception ex)
            {
                Logger.Error($"[AdminAudit] 卸载清理时出现异常：{ex}");
            }
            finally
            {
                EventHandler = null;
                Storage = null;
                AbuseDetector = null;
                Tracker = null;
                Translations = null;

                if (Instance == this)
                    Instance = null;
            }
        }
    }
}
