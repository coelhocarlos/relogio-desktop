namespace RelogioDesktop;

internal static class DesktopHost
{
    /// <summary>
    /// Localiza a janela que desenha o papel de parede (atrás dos ícones da área de trabalho).
    /// </summary>
    public static IntPtr FindWallpaperHost()
    {
        IntPtr progman = NativeMethods.FindWindow("Progman", null);
        NativeMethods.AskExplorerToSpawnWallpaperWorker(progman);

        IntPtr host = IntPtr.Zero;

        NativeMethods.EnumWindows((topWindow, _) =>
        {
            if (NativeMethods.FindWindowEx(topWindow, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                // A janela WorkerW imediatamente seguinte é a camada do papel de parede,
                // desenhada atrás dos ícones.
                IntPtr worker = NativeMethods.FindWindowEx(IntPtr.Zero, topWindow, "WorkerW", null);
                if (worker != IntPtr.Zero)
                {
                    host = worker;
                    return false;
                }
            }

            return true;
        }, IntPtr.Zero);

        if (host == IntPtr.Zero && progman != IntPtr.Zero)
        {
            // Em algumas versões do Windows, a DefView fica dentro do próprio Progman.
            IntPtr defView = NativeMethods.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                host = progman;
            }
        }

        return host != IntPtr.Zero ? host : progman;
    }

    /// <summary>
    /// Transforma o formulário em uma janela filha da área de trabalho, sem foco e
    /// transparente ao mouse, e a posiciona sobre o monitor informado.
    /// </summary>
    public static bool Attach(IntPtr windowHandle, Rectangle screenBounds, out IntPtr host)
    {
        host = IntPtr.Zero;

        for (int attempt = 0; attempt < 3 && host == IntPtr.Zero; attempt++)
        {
            host = FindWallpaperHost();
            if (host == IntPtr.Zero)
            {
                Thread.Sleep(80);
            }
        }

        if (host == IntPtr.Zero)
        {
            return false;
        }

        long exStyle = NativeMethods.GetWindowLongPtr(windowHandle, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TRANSPARENT
                   | NativeMethods.WS_EX_TOOLWINDOW
                   | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(windowHandle, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));

        long style = NativeMethods.GetWindowLongPtr(windowHandle, NativeMethods.GWL_STYLE).ToInt64();
        style &= ~NativeMethods.WS_POPUP;
        style |= NativeMethods.WS_CHILD;
        NativeMethods.SetWindowLongPtr(windowHandle, NativeMethods.GWL_STYLE, new IntPtr(style));

        NativeMethods.SetParent(windowHandle, host);

        var topLeft = new NativeMethods.POINT
        {
            X = screenBounds.Left,
            Y = screenBounds.Top
        };

        if (!NativeMethods.ScreenToClient(host, ref topLeft))
        {
            topLeft.X = 0;
            topLeft.Y = 0;
        }

        NativeMethods.SetWindowPos(
            windowHandle,
            IntPtr.Zero,
            topLeft.X,
            topLeft.Y,
            screenBounds.Width,
            screenBounds.Height,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);

        return true;
    }
}
