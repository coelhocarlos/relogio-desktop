using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace RelogioDesktop;

internal sealed class AiResponder
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(45)
    };

    private readonly AppSettings _settings;

    public AiResponder(AppSettings settings)
    {
        _settings = settings;
    }

    public bool IsConfigured =>
        _settings.AiProvider != AiProviderKind.None &&
        !string.IsNullOrWhiteSpace(_settings.AiApiKey);

    public async Task<string> AskAsync(string question, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            return "Nenhuma pergunta foi entendida.";
        }

        if (_settings.AiProvider == AiProviderKind.None)
        {
            return "O modo IA está desativado. Configure uma chave de API no menu Voz e IA.";
        }

        if (string.IsNullOrWhiteSpace(_settings.AiApiKey))
        {
            return "A chave de API da IA não está configurada.";
        }

        string endpoint = ResolveEndpoint();
        string model = string.IsNullOrWhiteSpace(_settings.AiModel)
            ? "nvidia/nemotron-3.5-lightning-30b-a3b"
            : _settings.AiModel.Trim();

        var payload = new
        {
            model,
            messages = new object[]
            {
                new { role = "system", content = "Você é um assistente local do Windows. Responda em português do Brasil, de forma curta e objetiva, em até 2 frases." },
                new { role = "user", content = question }
            },
            temperature = 0.2,
            max_tokens = 800
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.AiApiKey.Trim());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await Http.SendAsync(request, ct).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            AppLog.Error($"IA HTTP {(int)response.StatusCode}", new InvalidOperationException(TrimForLog(body)));
            int status = (int)response.StatusCode;
            string detail = status is 404 or 410
                ? $"O modelo '{model}' não está disponível (HTTP {status}). Escolha um modelo de chat ativo em build.nvidia.com."
                : status == 401
                    ? "A chave de API foi recusada (HTTP 401). Gere uma nova chave em build.nvidia.com/settings/api-keys."
                    : $"A IA retornou erro {status}. Verifique a chave, modelo e endpoint.";

            return detail;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("choices", out JsonElement choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                JsonElement first = choices[0];
                if (first.TryGetProperty("message", out JsonElement message) &&
                    message.TryGetProperty("content", out JsonElement content))
                {
                    string? text = content.GetString();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        return text.Trim();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Ler resposta da IA", ex);
        }

        return "Não foi possível ler a resposta da IA.";
    }

    private string ResolveEndpoint()
    {
        string endpoint = (_settings.AiEndpoint ?? string.Empty).Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return _settings.AiProvider switch
            {
                AiProviderKind.Nvidia => "https://integrate.api.nvidia.com/v1/chat/completions",
                AiProviderKind.OpenAiCompatible => "https://api.openai.com/v1/chat/completions",
                _ => "https://integrate.api.nvidia.com/v1/chat/completions"
            };
        }

        // Se o usuário informou só a base (/v1), completa com /chat/completions.
        if (endpoint.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            endpoint += "/chat/completions";
        }

        return endpoint;
    }

    private static string TrimForLog(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "(vazio)";
        }

        text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length <= 500 ? text : text[..500];
    }
}
