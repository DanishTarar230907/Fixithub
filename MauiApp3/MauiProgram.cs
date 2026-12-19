using FixItHub.Application;
using FixItHub.Client.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MauiApp3.Services;

namespace MauiApp3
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
                });
            builder.Services.AddMauiBlazorWebView();
            builder.Services.AddAuthorizationCore();

            // ---- Environment settings (Development / Docker / Production) and the API address ----
            ClientEnvironment.AddTo(builder.Configuration);
            var apiBaseAddress = ClientEnvironment.ResolveApiBaseAddress(builder.Configuration);
            builder.Services.AddSingleton(apiBaseAddress);
            var readCacheOptions = new ReadCacheOptions();
            if (int.TryParse(builder.Configuration["ReadCache:FreshSeconds"], out var fresh)) readCacheOptions.FreshSeconds = fresh;
            if (int.TryParse(builder.Configuration["ReadCache:RemoteTimeoutSeconds"], out var timeout)) readCacheOptions.RemoteTimeoutSeconds = timeout;
            builder.Services.AddSingleton<IOptions<ReadCacheOptions>>(Options.Create(readCacheOptions));

            // ---- Offline queue / drafts (kept separate from the expiring read cache) ----
            builder.Services.AddSingleton<OfflineStore>();
            builder.Services.AddSingleton<OfflineSyncService>();
            builder.Services.AddSingleton<CategoryCache>();

            // Platform services (connectivity/device info) and native navigation, injected into Razor components and the native About page.
            builder.Services.AddSingleton<IConnectivity>(Connectivity.Current);
            builder.Services.AddSingleton<IPlatformInfoService, PlatformInfoService>();
            builder.Services.AddSingleton<INativeNavigation, ShellNativeNavigation>();
            builder.Services.AddTransient<AboutPage>();
            builder.Services.AddSingleton<TokenStore>();
            builder.Services.AddSingleton<ICurrentUser, TokenStoreCurrentUser>();
            builder.Services.AddSingleton<FixItHubAuthenticationStateProvider>();
            builder.Services.AddSingleton<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>(sp => sp.GetRequiredService<FixItHubAuthenticationStateProvider>());
            builder.Services.AddSingleton(sp =>
            {
                var handler = new ApiAuthenticationHandler(sp.GetRequiredService<TokenStore>(), apiBaseAddress)
                {
                    InnerHandler = new HttpClientHandler() // default certificate validation stays ON; trust the API certificate on the device instead
                };
                return new HttpClient(handler) { BaseAddress = apiBaseAddress, Timeout = TimeSpan.FromSeconds(60) };
            });

            // ---- Module 1: Strategy + Decorator, selected through DI (no selection logic in Razor pages) ----
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddSingleton(sp => new SwitchableNetworkState(new ConnectivityNetworkState(sp.GetRequiredService<IConnectivity>())));
            builder.Services.AddSingleton<INetworkState>(sp => sp.GetRequiredService<SwitchableNetworkState>());
            // ---- Module 2: persistent per-user client read cache (SQLite) ----
            builder.Services.AddSingleton<IClientReadCache>(sp => new SqliteClientReadCache(Path.Combine(FileSystem.AppDataDirectory, "fixithub.db3"), sp.GetRequiredService<TimeProvider>()));
            builder.Services.AddSingleton<IReadCacheInvalidator, ReadCacheInvalidator>();
            builder.Services.AddSingleton<RemoteApiRequestStrategy>();
            builder.Services.AddSingleton<LocalSqliteRequestStrategy>();
            builder.Services.AddSingleton<IRequestReadStrategySelector, NetworkRequestStrategySelector>();
            builder.Services.AddSingleton<IOperationLog, InMemoryOperationLog>();
            builder.Services.AddSingleton<RequestReadService>();
            builder.Services.AddSingleton<IRequestReadService>(sp => new LoggingRequestReadService(sp.GetRequiredService<RequestReadService>(), sp.GetRequiredService<IOperationLog>(), sp.GetRequiredService<TimeProvider>()));

            // ---- Module 5: assistant client (talks to the API only; no provider secret on the device) ----
            builder.Services.AddSingleton<IAssistantClient, HttpAssistantClient>();

#if DEBUG
    		builder.Logging.AddDebug();
#endif

            return builder.Build();
        }
    }
}
