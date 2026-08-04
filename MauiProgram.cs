using Microsoft.Extensions.Logging;
using Microsoft.Maui.Storage;
using AnimeShazam.Services.Logging;

namespace AnimeShazam
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                    fonts.AddFont("FluentSystemIcons-Regular.ttf", FluentUI.FontFamily);
                });

#if DEBUG
            builder.Logging.AddDebug();
#endif
            var logDirectory = OperatingSystem.IsWindows() ? AppContext.BaseDirectory : FileSystem.AppDataDirectory;
            var logFiles = new LogFileManager(logDirectory, retainDays: 7);
            logFiles.CleanupOldLogs();
            builder.Logging.AddProvider(new FileLoggerProvider(logFiles));

            builder.Services.AddSingleton(logFiles);
            builder.Services.AddTransient<ShazamPage>();
            builder.Services.AddTransient<LogViewerPage>();
            builder.Services.AddSingleton<HttpClient>();
            builder.Services.AddSingleton<AnimeThemesService>();
            builder.Services.AddSingleton<AcrCredentialsService>();
            builder.Services.AddSingleton<SongRecognizerService>();

            return builder.Build();
        }
    }
}
