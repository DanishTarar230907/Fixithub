using System.Net.Http.Json;
using System.Text.Json;
using FixItHub.Application;

namespace FixItHub.Client.Services;

public sealed class AssistantException(string message, int statusCode = 0) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public bool IsAuthorizationFailure => StatusCode is 401 or 403;
}

/// <summary>Talks only to the FixItHub API. Provider credentials never reach the client.</summary>
public sealed class HttpAssistantClient(HttpClient http) : IAssistantClient
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<ConversationDto>> ListAsync(CancellationToken ct = default) => await SendAsync<List<ConversationDto>>(() => http.GetAsync("api/assistant/conversations", ct), ct) ?? [];
    public async Task<ConversationDto> CreateAsync(CancellationToken ct = default) => await SendAsync<ConversationDto>(() => http.PostAsync("api/assistant/conversations", null, ct), ct) ?? throw new AssistantException("Empty response.");
    public async Task<ConversationDetailDto> GetAsync(Guid id, CancellationToken ct = default) => await SendAsync<ConversationDetailDto>(() => http.GetAsync($"api/assistant/conversations/{id}", ct), ct) ?? throw new AssistantException("Empty response.");
    public async Task DeleteAsync(Guid id, CancellationToken ct = default) => await SendAsync<object>(() => http.DeleteAsync($"api/assistant/conversations/{id}", ct), ct);
    public async Task<AskResponse> AskAsync(Guid conversationId, AskRequest request, CancellationToken ct = default) =>
        await SendAsync<AskResponse>(() => http.PostAsJsonAsync($"api/assistant/conversations/{conversationId}/messages", request, Options, ct), ct) ?? throw new AssistantException("Empty response.");

    public async Task<SourceDetailDto> GetSourceAsync(string sourceId, CancellationToken ct = default) =>
        await SendAsync<SourceDetailDto>(() => http.GetAsync($"api/assistant/sources?id={Uri.EscapeDataString(sourceId)}", ct), ct) ?? throw new AssistantException("Empty response.");

    private static async Task<T?> SendAsync<T>(Func<Task<HttpResponseMessage>> call, CancellationToken ct)
    {
        HttpResponseMessage response;
        try { response = await call(); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new AssistantException("The server did not respond in time."); }
        catch (HttpRequestException) { throw new AssistantException("Cannot reach the FixItHub server."); }
        using (response)
        {
            if (!response.IsSuccessStatusCode) throw new AssistantException(await ApiErrors.DescribeAsync(response, "The assistant request failed."), (int)response.StatusCode);
            if (typeof(T) == typeof(object) || response.Content.Headers.ContentLength == 0) return default;
            try { return await response.Content.ReadFromJsonAsync<T>(Options, ct); }
            catch (JsonException) { throw new AssistantException("The server sent an unexpected response."); }
        }
    }
}
