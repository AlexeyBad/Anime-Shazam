namespace AnimeShazam.Services.Logging;

public sealed class LogFileManager(string directory, int retainDays = 7)
{
    private const string FilePattern = "animeshazam-*.log";

    public string GetTodayLogPath()
    {
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, $"animeshazam-{DateTime.Now:yyyy-MM-dd}.log");
    }

    public IReadOnlyList<string> GetLogFiles()
    {
        if (!Directory.Exists(directory))
            return [];

        return [.. Directory.GetFiles(directory, FilePattern).OrderDescending()];
    }

    public void CleanupOldLogs()
    {
        if (!Directory.Exists(directory))
            return;

        var cutoff = DateTime.UtcNow - TimeSpan.FromDays(retainDays);
        foreach (var file in Directory.GetFiles(directory, FilePattern))
        {
            if (File.GetLastWriteTimeUtc(file) < cutoff)
                File.Delete(file);
        }
    }
}
