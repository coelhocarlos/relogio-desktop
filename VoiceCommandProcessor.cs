using System.Globalization;
using System.Text;

namespace RelogioDesktop;

/// <summary>
/// Auxiliar de interpretação de fala: somente extração de perguntas para a IA.
/// Não abre Bloco de Notas, Chrome, Edge nem qualquer outro aplicativo.
/// </summary>
internal static class VoiceCommandProcessor
{
    public static VoiceCommandResult TryExecute(string rawText)
    {
        string text = Normalize(rawText);
        if (string.IsNullOrWhiteSpace(text))
        {
            return new VoiceCommandResult();
        }

        return TryExtractQuestion(text, rawText, out string question)
            ? new VoiceCommandResult { QuestionForAi = question }
            : new VoiceCommandResult();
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
