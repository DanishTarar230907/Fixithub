using MauiApp3.Services;

namespace MauiApp3;

/// <summary>Native MAUI About/Diagnostics page. Opened from the Blazor UI through <see cref="INativeNavigation"/>; "Back" returns to the hybrid view.</summary>
public partial class AboutPage : ContentPage
{
    private readonly IPlatformInfoService platform;
    private readonly HttpClient http;

    public AboutPage(IPlatformInfoService platform, HttpClient http)
    {
        InitializeComponent();
        this.platform = platform;
        this.http = http;
        Connectivity.Current.ConnectivityChanged += (_, _) => MainThread.BeginInvokeOnMainThread(Render);
    }

    protected override void OnAppearing() { base.OnAppearing(); Render(); }

    private void Render()
    {
        var info = platform.Snapshot();
        PlatformBanner.Text = DeviceInfo.Current.Platform == DevicePlatform.WinUI
            ? "Running as a desktop (Windows) app"
            : $"Running on {info.Platform} ({info.Idiom})";
        InfoGrid.Children.Clear();
        InfoGrid.RowDefinitions.Clear();
        var rows = new (string, string)[]
        {
            ("App", info.AppName), ("Version", info.AppVersion), ("Platform", info.Platform), ("OS version", info.OsVersion),
            ("Device", info.DeviceModel), ("Network", info.Network), ("API address", info.ApiAddress), ("Local data", info.DataFolder)
        };
        for (var i = 0; i < rows.Length; i++)
        {
            InfoGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            InfoGrid.Add(new Label { Text = rows[i].Item1, FontAttributes = FontAttributes.Bold }, 0, i);
            InfoGrid.Add(new Label { Text = rows[i].Item2, LineBreakMode = LineBreakMode.CharacterWrap }, 1, i);
        }
    }

    private void OnRefresh(object? sender, EventArgs e) => Render();

    private async void OnCheckApi(object? sender, EventArgs e)
    {
        ApiStatus.Text = "Checking…";
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var response = await http.GetAsync("api/categories", cts.Token);
            // 401 still proves the server is reachable (the check is made before sign-in too).
            ApiStatus.Text = $"API reachable (HTTP {(int)response.StatusCode}).";
        }
        catch (Exception ex) { ApiStatus.Text = "API not reachable: " + ex.Message; }
    }

    private async void OnBack(object? sender, EventArgs e) => await Shell.Current.GoToAsync("..");
}
