using AnimeShazam.Services.Logging;

namespace AnimeShazam.Pages;

public partial class LogViewerPage : ContentPage
{
    private readonly LogFileManager _logFiles;
    private readonly AcrCredentialsService _acrCredentials;
    private IReadOnlyList<string> _paths = [];

    public LogViewerPage(LogFileManager logFiles, AcrCredentialsService acrCredentials)
    {
        InitializeComponent();
        _logFiles = logFiles;
        _acrCredentials = acrCredentials;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        SettingsStatusLabel.Text = string.Empty;
        var (host, key, secret) = await _acrCredentials.GetRawAsync();
        HostEntry.Text = host;
        AccessKeyEntry.Text = key;
        AccessSecretEntry.Text = secret;

        _paths = _logFiles.GetLogFiles();

        LogPicker.ItemsSource = _paths.Select(Path.GetFileName).ToList();
        var hasLogs = _paths.Count > 0;

        EmptyLabel.IsVisible = !hasLogs;
        LogScrollView.IsVisible = hasLogs;
        LogPicker.IsVisible = hasLogs;

        if (hasLogs)
            LogPicker.SelectedIndex = 0;
    }

    private async void OnSaveSettingsClicked(object? sender, EventArgs e)
    {
        var key = AccessKeyEntry.Text?.Trim() ?? string.Empty;
        var secret = AccessSecretEntry.Text?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(secret))
        {
            SettingsStatusLabel.TextColor = Color.FromArgb("#FF6B6B");
            SettingsStatusLabel.Text = "Access Key und Secret werden benötigt.";
            return;
        }

        await _acrCredentials.SaveAsync(HostEntry.Text ?? string.Empty, key, secret);

        SettingsStatusLabel.TextColor = Color.FromArgb("#7CFC9A");
        SettingsStatusLabel.Text = "Gespeichert.";
    }

    private async void OnLogSelected(object? sender, EventArgs e)
    {
        var index = LogPicker.SelectedIndex;
        if (index < 0 || index >= _paths.Count)
            return;

        LogEditor.Text = await File.ReadAllTextAsync(_paths[index]);
    }

    private async void OnCloseClicked(object? sender, EventArgs e) => await Navigation.PopModalAsync();
}
