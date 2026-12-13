using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RelogioDesktop;

/// <summary>
/// Lê qual imagem o Windows está usando como papel de parede em cada monitor.
/// </summary>
internal static class DesktopWallpaper
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [ComImport]
    [Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
    private class DesktopWallpaperClass
    {
    }

    [ComImport]
    [Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);

        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId);

        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetMonitorDevicePathAt(uint monitorIndex);

        uint GetMonitorDevicePathCount();

        RECT GetMonitorBounds([MarshalAs(UnmanagedType.LPWStr)] string monitorId);
    }

    /// <summary>
    /// Devolve o caminho da imagem configurada para o monitor. Se o Windows não
    /// informar por monitor, usa a imagem global do registro.
    /// </summary>
    public static string? TryGetWallpaperPath(Screen screen)
    {
        string? perMonitor = TryGetPerMonitorWallpaper(screen);
        if (!string.IsNullOrWhiteSpace(perMonitor) && File.Exists(perMonitor))
        {
            return perMonitor;
        }

        return TryGetRegistryWallpaper();
    }

    /// <summary>
    /// Estilo configurado no Windows: 0 centro, 2 esticar, 6 ajustar, 10 preencher,
    /// 22 abranger, 1 lado a lado (TileWallpaper=1).
    /// </summary>
    public static (int Style, bool Tile) GetWallpaperStyle()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            string styleText = key?.GetValue("WallpaperStyle") as string ?? "10";
            string tileText = key?.GetValue("TileWallpaper") as string ?? "0";

            _ = int.TryParse(styleText, out int style);
            bool tile = tileText == "1";

            return (style, tile);
        }
        catch
        {
            return (10, false);
        }
    }

    private static string? TryGetPerMonitorWallpaper(Screen screen)
    {
        object? com = null;

        try
        {
            com = new DesktopWallpaperClass();
            var wallpaper = (IDesktopWallpaper)com;
            uint count = wallpaper.GetMonitorDevicePathCount();
            Rectangle target = screen.Bounds;
            string? fallback = null;

            for (uint i = 0; i < count; i++)
            {
                string monitorId = wallpaper.GetMonitorDevicePathAt(i);
                if (string.IsNullOrWhiteSpace(monitorId))
                {
                    continue;
                }

                string path = wallpaper.GetWallpaper(monitorId);
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    continue;
                }

                fallback ??= path;

                RECT bounds = wallpaper.GetMonitorBounds(monitorId);
                if (bounds.Left == target.Left &&
                    bounds.Top == target.Top &&
                    bounds.Right == target.Right &&
                    bounds.Bottom == target.Bottom)
                {
                    return path;
                }
            }

            return fallback;
        }
        catch (Exception ex)
        {
            AppLog.Error("Ler papel de parede por monitor", ex);
            return null;
        }
        finally
        {
            if (com is not null)
            {
                try
                {
                    Marshal.FinalReleaseComObject(com);
                }
                catch
                {
                    // Ignora falhas ao liberar o objeto COM.
                }
            }
        }
    }

    private static string? TryGetRegistryWallpaper()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            if (key?.GetValue("WallPaper") is string path &&
                !string.IsNullOrWhiteSpace(path) &&
                File.Exists(path))
            {
                return path;
            }

            string transcoded = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft",
                "Windows",
                "Themes",
                "TranscodedWallpaper");

            return File.Exists(transcoded) ? transcoded : null;
        }
        catch (Exception ex)
        {
            AppLog.Error("Ler papel de parede do registro", ex);
            return null;
        }
    }
}
