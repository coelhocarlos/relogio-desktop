namespace RelogioDesktop;

internal static class Program
{
    private const string MutexName = @"Local\RelogioDesktop.Overlay.7D3B4A7C";

    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            MessageBox.Show(
                "O Relógio da Área de Trabalho já está em execução.\n\n" +
                "Use o ícone na bandeja do sistema para abrir ou fechar o aplicativo.",
                "Relógio da Área de Trabalho",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        Application.ThreadException += (_, e) => AppLog.Error("ThreadException", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            AppLog.Error("UnhandledException", e.ExceptionObject as Exception);

        using var context = new TrayApplicationContext();
        Application.Run(context);

        GC.KeepAlive(mutex);
    }
}
