using System.Net.Http.Json;
using FixItHub.Application;

namespace MauiApp3.Services;

/// <summary>
/// Keeps the on-device copy of the service categories fresh so a resident can start a request draft while offline.
/// Called after sign-in and whenever the app starts with a valid session; failures are silent because the app must work offline.
/// </summary>
public sealed class CategoryCache(HttpClient http, OfflineStore store)
{
    public async Task RefreshAsync()
    {
        try
        {
            var categories = await http.GetFromJsonAsync<List<CategoryDto>>("api/categories");
            if (categories is not null) await store.SaveCategoriesAsync(categories);
        }
        catch
        {
            // Offline or signed out: keep whatever is already saved.
        }
    }
}
