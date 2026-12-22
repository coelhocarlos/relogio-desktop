using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace RelogioDesktop;

internal static class VoiceCommandProcessor
{
    private static readonly string[] OpenVerbs =
    [
        "abrir", "abre", "abra", "abram", "open",
        "iniciar", "inicie", "inicia", "start",
        "executar", "execute", "rode", "rodar"
    ];

    public static VoiceCommandResult TryExecute(string rawText)
    {
        string text = Normalize(rawText);
        if (string.IsNullOrWhiteSpace(text))
        {
            return new VoiceCommandResult();
        }

        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool openIntent = words.Any(word => OpenVerbs.Contains(word, StringComparer.Ordinal));

        if (IsGreeting(words))
        {
            return new VoiceCommandResult { Feedback = "Olá. Pode pedir para abrir bloco de notas, Google Chrome, Microsoft Edge, ou fazer uma pergunta." };
        }

        if (ContainsAny(text, "que horas", "que hora", "horas sao", "hora atual", "diga as horas"))
        {
            return new VoiceCommandResult { Feedback = $"Agora são {DateTime.Now:HH:mm}." };
        }

        // Só abre um app quando há intenção explícita de abrir + o nome do app.
        // Nomes soltos ("chrome", "edge", "google chrome") não disparam nada,
        // evitando que ruído force uma correspondência na gramática e abra abas.
        if (openIntent && ContainsAny(text, "bloco de notas", "notepad"))
        {
            return Start("notepad.exe", null, "Abrindo o Bloco de Notas.");
        }

        if (openIntent && ContainsAny(text, "google chrome", "chrome"))
        {
            return StartBrowser("chrome", "https://www.google.com", "Abrindo o Google Chrome.");
        }

        if (openIntent && ContainsAny(text, "microsoft edge", "edge"))
        {
            return StartBrowser("msedge", "https://www.google.com", "Abrindo o Microsoft Edge.");
        }

        if (TryExtractQuestion(text, rawText, out string question))
        {
            return new VoiceCommandResult { QuestionForAi = question };
        }

        return new VoiceCommandResult();
    }

    private static VoiceCommandResult Start(string fileName, string? args, string ok)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args ?? string.Empty,
                UseShellExecute = true
            };
            Process.Start(psi);
            return new VoiceCommandResult { Feedback = ok };
        }
        catch (Exception ex)
        {
            AppLog.Error($"Abrir {fileName}", ex);
            return new VoiceCommandResult { Feedback = $"Não consegui abrir {fileName}." };
        }
    }

    private static VoiceCommandResult StartBrowser(string exe, string url, string ok)
    {
        string[] candidates = exe == "chrome"
            ? ["chrome.exe", "chrome",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe")]
            : ["msedge.exe", "microsoft-edge:"];

        foreach (string candidate in candidates)
        {
            if (candidate.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase)
                || candidate.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), StringComparison.OrdinalIgnoreCase)
                || candidate.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), StringComparison.OrdinalIgnoreCase))
            {
                if (!File.Exists(candidate))
                {
                    continue;
                }
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = candidate,
                    Arguments = candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? url : string.Empty,
                    UseShellExecute = true
                });
                return new VoiceCommandResult { Feedback = ok };
            }
            catch
            {
                // tenta o próximo caminho
            }
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c start \"\" {exe} {url}",
                CreateNoWindow = true,
                UseShellExecute = false
            });
            return new VoiceCommandResult { Feedback = ok };
        }
        catch (Exception ex)
        {
            AppLog.Error($"Abrir navegador {exe}", ex);
            return new VoiceCommandResult { Feedback = "Não consegui abrir o navegador." };
        }
    }

    private static bool TryExtractQuestion(string normalized, string raw, out string question)
    {
        question = string.Empty;
        string[] prefixes =
        {
            "pesquisar", "pesquise", "perguntar", "pergunte",
            "responder", "responda", "me diga", "me fale",
            "me informe", "me informar", "informe", "explique", "fale sobre", "quero saber",
            "o que e", "o que", "quem e", "quem", "como",
            "quando", "onde", "por que", "porque", "qual"
        };

        foreach (string prefix in prefixes)
        {
            if (normalized.StartsWith(prefix, StringComparison.Ordinal) || normalized.Contains(" " + prefix + " ", StringComparison.Ordinal))
            {
                question = raw.Trim();
                return question.Length > 2;
            }
        }

        // Se contém interrogação ou começa com palavra interrogativa, trata como pergunta.
        if (raw.Contains('?'))
        {
            question = raw.Trim();
            return question.Length > 2;
        }

        return false;
    }

    private static bool IsGreeting(string[] words)
    {
        if (words.Length > 3)
        {
            return false;
        }

        return ContainsAny(string.Join(' ', words), "oi", "ola", "bom dia", "boa tarde", "boa noite", "ei assistente")
               && words.Any(w => w is "oi" or "ola" or "bom" or "boa" or "ei");
    }

    private static bool ContainsAny(string text, params string[] terms)
    {
        foreach (string term in terms)
        {
            if (text.Contains(term, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string lower = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(lower.Length);
        foreach (char c in lower)
        {
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }

        string cleaned = sb.ToString().Normalize(NormalizationForm.FormC);
        // Mantém letras, números e espaços.
        var result = new StringBuilder(cleaned.Length);
        bool lastSpace = false;
        foreach (char c in cleaned)
        {
            bool ok = char.IsLetterOrDigit(c) || c == ' ' || c == '?';
            char r = ok ? c : ' ';
            if (r == ' ')
            {
                if (lastSpace)
                {
                    continue;
                }

                lastSpace = true;
                result.Append(' ');
            }
            else
            {
                lastSpace = false;
                result.Append(r);
            }
        }

        return result.ToString().Trim();
    }
}
