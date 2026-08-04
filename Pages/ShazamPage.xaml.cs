namespace AnimeShazam.Pages;

public partial class ShazamPage : ContentPage
{
    private enum State { Idle, Busy, Result, Error }

    private readonly SongRecognizerService _recognizer;
    private readonly LogViewerPage _logViewerPage;
    private CancellationTokenSource? _cts;

    public ShazamPage(SongRecognizerService recognizer, LogViewerPage logViewerPage)
    {
        InitializeComponent();
        _recognizer = recognizer;
        _logViewerPage = logViewerPage;
        SetState(State.Idle);
    }

    private async void OnLogsClicked(object? sender, EventArgs e) =>
        await Navigation.PushModalAsync(new NavigationPage(_logViewerPage));

    private async void OnMicButtonClicked(object? sender, EventArgs e)
    {
        _cts = new CancellationTokenSource();
        SetState(State.Busy);
        TogglePulse(true);

        try
        {
            var result = await _recognizer.IdentifyAsync(_cts.Token);
            TogglePulse(false);

            if (result is null)
            {
                ErrorLabel.Text = "Song nicht erkannt. Nochmal versuchen.";
                SetState(State.Error);
            }
            else
            {
                SongTitleLabel.Text = result.Title;
                SongArtistLabel.Text = result.Artist;
                SongAnimeLabel.Text = string.IsNullOrWhiteSpace(result.AnimeName)
                    ? "Anime nicht gefunden"
                    : result.AnimeName;
                SetState(State.Result);
            }
        }
        catch (PermissionException)
        {
            TogglePulse(false);
            ErrorLabel.Text = "Mikrofon-Berechtigung wurde verweigert.";
            SetState(State.Error);
        }
        catch (OperationCanceledException)
        {
            TogglePulse(false);
            SetState(State.Idle);
        }
        catch (Exception ex)
        {
            TogglePulse(false);
            ErrorLabel.Text = ex.Message;
            SetState(State.Error);
        }
    }

    private void OnResetClicked(object? sender, EventArgs e) => SetState(State.Idle);

    private void SetState(State state)
    {
        MicButton.BackgroundColor = state == State.Busy
            ? Color.FromArgb("#FF3A5C")
            : Color.FromArgb("#2A2A4A");

        StatusLabel.Text = state switch
        {
            State.Idle   => "Tippen zum Erkennen",
            State.Busy   => "Höre zu und erkenne...",
            State.Result => "Erkannt!",
            State.Error  => "Nicht gefunden",
            _            => string.Empty
        };

        ResultCard.IsVisible  = state == State.Result;
        ErrorLabel.IsVisible  = state == State.Error;
        RetryButton.IsVisible = state == State.Error;
        MicButton.IsEnabled   = state is State.Idle or State.Result or State.Error;
    }

    private void TogglePulse(bool active)
    {
        if (active)
        {
            PulseRing.Opacity = 0.6;
            var animation = new Animation(v =>
            {
                PulseRing.Scale = v;
                PulseRing.Opacity = 0.6 * (1.2 - v) / 0.4;
            }, 0.8, 1.2);
            animation.Commit(PulseRing, "Pulse", length: 1000, easing: Easing.SinInOut, repeat: () => true);
        }
        else
        {
            PulseRing.AbortAnimation("Pulse");
            PulseRing.Scale = 1;
            PulseRing.Opacity = 0;
        }
    }
}
