using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace RelogioDesktop;

internal static class VoiceCommandProcessor
{
    public static VoiceCommandResult TryExecute(string rawText)
    {
        string text = Normalize(rawText);
        if (string.IsNullOrWhiteSpace(text))
        {
            return new VoiceCommandResult();
        }

        if (IsGreeting(text))
        {
            return new VoiceCommandResult { Feedback = "Olá. Pode pedir para abrir bloco de notas, Google Chrome, Microsoft Edge, ou fazer uma pergunta." };
        }

        if (ContainsAny(text, "que horas", "que hora", "horas sao", "hora atual"))
        {
            return new VoiceCommandResult { Feedback = $"Agora são {DateTime.Now:HH:mm}." };
        }

        if (ContainsAny(text, "abrir bloco de notas", "abrir notepad", "abra bloco de notas", "abra notepad", "bloco de notas"))
        {
            return Start("notepad.exe", null, "Abrindo o Bloco de Notas.");
        }

        if (ContainsAny(text, "abrir google chrome", "abra google chrome", "abrir chrome", "abra chrome", "google chrome", "chrome"))
        {
            return StartBrowser("chrome", "https://www.google.com", "Abrindo o Google Chrome.");
        }

        if (ContainsAny(text, "abrir microsoft edge", "abra microsoft edge", "abrir edge", "abra edge", "microsoft edge", "edge"))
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
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = url,
                UseShellExecute = true
            });
            return new VoiceCommandResult { Feedback = ok };
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
                return new VoiceCommandResult { Feedback = ok };
            }
            catch (Exception ex)
            {
                AppLog.Error($"Abrir navegador {exe}", ex);
                return new VoiceCommandResult { Feedback = "Não consegui abrir o navegador." };
            }
        }
    }

    private static bool TryExtractQuestion(string normalized, string raw, out string question)
    {
        question = string.Empty;
        string[] prefixes =
        {
            "pesquisar", "pesquise", "perguntar", "pergunte",
            "responder", "responda", "me diga", "me fale",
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

    private static bool IsGreeting(string text)
    {
        return ContainsAny(text, "oi", "ola", "bom dia", "boa tarde", "boa noite", "ei assistente");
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
