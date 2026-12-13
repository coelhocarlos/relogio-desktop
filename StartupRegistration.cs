using System.IO;
using System.Security;
using Microsoft.Win32;

namespace RelogioDesktop;

/// <summary>
/// Ativa/desativa a inicialização automática com o Windows usando a chave
/// Run do usuário atual (não exige privilégios de administrador).
/// </summary>
internal static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "RelogioDesktop";

    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);

            if (key?.GetValue(ValueName) is not string value || string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            return string.Equals(
                Unquote(value),
                Application.ExecutablePath,
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static bool TrySetEnabled(bool enabled, out string? error)
    {
        error = null;

        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
                ?? throw new InvalidOperationException("Não foi possível abrir a chave de inicialização do Windows.");

            if (enabled)
            {
                key.SetValue(ValueName, BuildCommand(), RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or InvalidOperationException)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Corrige o caminho salvo quando o executável foi movido de pasta.
    /// Só age se a inicialização automática já estava ativada.
    /// </summary>
    public static void RefreshIfEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);

            if (key?.GetValue(ValueName) is not string existing || string.IsNullOrWhiteSpace(existing))
            {
                return;
            }

            string expected = BuildCommand();

            if (!string.Equals(existing, expected, StringComparison.OrdinalIgnoreCase))
            {
                key.SetValue(ValueName, expected, RegistryValueKind.String);
            }
        }
        catch
        {
            // Sem permissão ou chave indisponível: a opção da bandeja continua funcionando.
        }
    }

    private static string BuildCommand()
    {
        return $"\"{Application.ExecutablePath}\"";
    }

    private static string Unquote(string value)
    {
        string trimmed = value.Trim();

        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            return trimmed[1..^1];
        }

        return trimmed;
    }
}
