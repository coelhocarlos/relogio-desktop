using System.IO;

namespace RelogioDesktop;

internal static class AppLog
{
    private static readonly object Gate = new();
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RelogioDesktop");

    public static void Error(string context, Exception? exception)
    {
        if (exception is null)
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(
                    Path.Combine(Folder, "erros.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
            }
        }
        catch
        {
            // Registrar o erro nunca deve derrubar o aplicativo.
        }
    }

    public static void Voice(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(
                    Path.Combine(Folder, "voz.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Registrar o status nunca deve derrubar o aplicativo.
        }
    }
}
