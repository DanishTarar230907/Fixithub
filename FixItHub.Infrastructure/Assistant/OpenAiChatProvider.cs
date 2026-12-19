using System.ClientModel;
using FixItHub.Application;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;

namespace FixItHub.Infrastructure.Assistant;

/// <summary>Server-side provider settings. ApiKey comes from environment/user-secrets/Key Vault, never from the client or the repository.</summary>
public sealed class OpenAiOptions
{
    public const string Section = "Assistant:OpenAI";
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "gpt-4o-mini";
    /// <summary>Optional OpenAI-compatible endpoint (Azure OpenAI v1 endpoint, GitHub Models, a local server...). Empty = api.openai.com.</summary>
    public string Endpoint { get; set; } = "";
}

/// <summary>Adapter over the official OpenAI .NET client; the application layer only sees <see cref="IChatCompletionProvider"/>.</summary>
public sealed class OpenAiChatProvider(IOptions<OpenAiOptions> options) : IChatCompletionProvider
{
    public async Task<string> CompleteAsync(ChatPrompt prompt, CancellationToken ct)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.ApiKey)) throw new InvalidOperationException("Assistant:OpenAI:ApiKey is not configured on the server.");
        var clientOptions = new OpenAIClientOptions();
        if (!string.IsNullOrWhiteSpace(o.Endpoint)) clientOptions.Endpoint = new Uri(o.Endpoint);
        var client = new ChatClient(o.Model, new ApiKeyCredential(o.ApiKey), clientOptions);
        var messages = prompt.Messages.Select<ChatPromptMessage, ChatMessage>(m => m.Role switch
        {
            "system" => ChatMessage.CreateSystemMessage(m.Content),
            "assistant" => ChatMessage.CreateAssistantMessage(m.Content),
            _ => ChatMessage.CreateUserMessage(m.Content)
        }).ToList();
        var result = await client.CompleteChatAsync(messages, new ChatCompletionOptions { MaxOutputTokenCount = prompt.MaxOutputTokens, Temperature = 0.2f }, ct);
        return string.Concat(result.Value.Content.Select(c => c.Text));
    }
}
