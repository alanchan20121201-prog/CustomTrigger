namespace CustomTrigger.Infrastructure;

public sealed class AppPaths
{
    public required string DataDirectory { get; init; }
    public required string RulesFile { get; init; }
    public required string SettingsFile { get; init; }
    public required string LogsDirectory { get; init; }
    public required string BackupsDirectory { get; init; }
    public required IReadOnlyList<string> EditorExpandedBlockIds { get; init; }
    public string? LogFileOverride { get; init; }
    public bool IsSmokeTest { get; init; }
    public bool IsTrayExitSmokeTest { get; init; }
    public bool IsOldRuleSmokeTest { get; init; }
    public bool IsDragAcceptanceTest { get; init; }
    public bool IsEmptyStateSmokeTest { get; init; }

    public static AppPaths FromArgs(string[] args, string baseDirectory)
    {
        string dataDirectory = Path.Combine(baseDirectory, "data");
        string? rulesOverride = null;
        string? logsOverride = null;
        bool smoke = false;
        bool trayExitSmoke = false;
        bool oldRuleSmoke = false;
        bool dragAcceptance = false;
        bool emptyStateSmoke = false;
        List<string> expandedBlockIds = [];

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--config", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                string configValue = args[++i];
                if (configValue.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    string configPath = Path.GetFullPath(configValue);
                    dataDirectory = Path.GetDirectoryName(configPath) ?? dataDirectory;
                    rulesOverride = configPath;
                }
                else
                {
                    dataDirectory = Path.GetFullPath(configValue);
                }
            }
            else if (args[i].Equals("--log", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                logsOverride = Path.GetFullPath(args[++i]);
            }
            else if (args[i].Equals("--expand-blocks", StringComparison.OrdinalIgnoreCase) &&
                     i + 1 < args.Length)
            {
                expandedBlockIds.AddRange(args[++i].Split(",",
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
            else if (args[i].Equals("--smoke-test", StringComparison.OrdinalIgnoreCase))
            {
                smoke = true;
            }
            else if (args[i].Equals("--tray-exit-smoke-test", StringComparison.OrdinalIgnoreCase))
            {
                trayExitSmoke = true;
            }
            else if (args[i].Equals("--old-rule-smoke-test", StringComparison.OrdinalIgnoreCase))
            {
                oldRuleSmoke = true;
            }
            else if (args[i].Equals("--drag-acceptance-test", StringComparison.OrdinalIgnoreCase))
            {
                dragAcceptance = true;
            }
            else if (args[i].Equals("--empty-state-smoke-test", StringComparison.OrdinalIgnoreCase))
            {
                emptyStateSmoke = true;
            }
        }

        Directory.CreateDirectory(dataDirectory);
        string logsDirectory = logsOverride is null
            ? Path.Combine(dataDirectory, "logs")
            : Path.GetDirectoryName(logsOverride) ?? Path.Combine(dataDirectory, "logs");
        string backupsDirectory = Path.Combine(dataDirectory, "backups");

        return new AppPaths
        {
            DataDirectory = dataDirectory,
            RulesFile = rulesOverride ?? Path.Combine(dataDirectory, "rules.json"),
            SettingsFile = Path.Combine(dataDirectory, "settings.json"),
            LogsDirectory = logsDirectory,
            BackupsDirectory = backupsDirectory,
            EditorExpandedBlockIds = expandedBlockIds,
            LogFileOverride = logsOverride,
            IsSmokeTest = smoke,
            IsTrayExitSmokeTest = trayExitSmoke,
            IsOldRuleSmokeTest = oldRuleSmoke,
            IsDragAcceptanceTest = dragAcceptance,
            IsEmptyStateSmokeTest = emptyStateSmoke
        };
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(BackupsDirectory);
    }
}
