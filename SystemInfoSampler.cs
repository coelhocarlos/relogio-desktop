using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;

namespace RelogioDesktop;

internal sealed class SystemInfoSampler
{
    private readonly string _computerName = Environment.MachineName;
    private readonly DateTime _startedAt = DateTime.Now;

    public string ComputerName => _computerName;

    public TimeSpan Uptime => DateTime.Now - _startedAt;

    public NetworkIdentity Network { get; private set; } = new("", "");

    public IReadOnlyList<DriveUsage> Drives { get; private set; } = Array.Empty<DriveUsage>();

    public void Refresh()
    {
        Network = ReadNetwork();
        Drives = ReadDrives();
    }

    private static NetworkIdentity ReadNetwork()
    {
        string name = "";
        string address = "";

        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                foreach (UnicastIPAddressInformation ip in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ip.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                    {
                        continue;
                    }

                    name = string.IsNullOrWhiteSpace(nic.Name) ? nic.Id : nic.Name;
                    address = ip.Address.ToString();
                    return new NetworkIdentity(name, address);
                }
            }
        }
        catch
        {
            // Identidade de rede indisponível no momento.
        }

        return new NetworkIdentity(name, address);
    }

    private static IReadOnlyList<DriveUsage> ReadDrives()
    {
        var drives = new List<DriveUsage>();

        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.TotalSize <= 0)
                {
                    continue;
                }

                string label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? drive.Name.TrimEnd('\\')
                    : drive.VolumeLabel;

                double used = drive.TotalSize - drive.AvailableFreeSpace;
                double percent = Math.Clamp(used * 100d / drive.TotalSize, 0d, 100d);

                drives.Add(new DriveUsage(label, drive.Name, used, drive.TotalSize, percent));
            }
            catch
            {
                // Unidade removida ou sem acesso.
            }
        }

        return drives;
    }
}

internal readonly record struct NetworkIdentity(string Name, string Address);

internal readonly record struct DriveUsage(
    string Label,
    string Root,
    double UsedBytes,
    double TotalBytes,
    double PercentUsed);
