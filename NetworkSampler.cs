using System.Diagnostics;
using System.Net.NetworkInformation;

namespace RelogioDesktop;

internal readonly record struct NetworkSample(
    double BytesPerSecond,
    double DownloadBytesPerSecond,
    double UploadBytesPerSecond,
    double DownloadTotalBytes,
    double UploadTotalBytes);

internal sealed class NetworkSampler
{
    private bool _hasPrevious;
    private double _previousReceived;
    private double _previousSent;
    private long _previousTimestamp;

    public NetworkSample Sample()
    {
        (double received, double sent) = ReadTotals();
        long timestamp = Stopwatch.GetTimestamp();

        if (!_hasPrevious)
        {
            _hasPrevious = true;
            _previousReceived = received;
            _previousSent = sent;
            _previousTimestamp = timestamp;
            return new NetworkSample(0d, 0d, 0d, received, sent);
        }

        double seconds = (timestamp - _previousTimestamp) / (double)Stopwatch.Frequency;
        double receivedDelta = Math.Max(0d, received - _previousReceived);
        double sentDelta = Math.Max(0d, sent - _previousSent);

        _previousReceived = received;
        _previousSent = sent;
        _previousTimestamp = timestamp;

        if (seconds <= 0d)
        {
            return new NetworkSample(0d, 0d, 0d, received, sent);
        }

        double download = receivedDelta / seconds;
        double upload = sentDelta / seconds;

        return new NetworkSample(
            download + upload,
            download,
            upload,
            received,
            sent);
    }

    private static (double Received, double Sent) ReadTotals()
    {
        double received = 0d;
        double sent = 0d;

        foreach (NetworkInterface networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                if (networkInterface.OperationalStatus != OperationalStatus.Up ||
                    networkInterface.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                IPInterfaceStatistics statistics = networkInterface.GetIPStatistics();
                received += statistics.BytesReceived;
                sent += statistics.BytesSent;
            }
            catch (NetworkInformationException)
            {
                // Adaptadores virtuais podem não expor estatísticas.
            }
            catch (NotSupportedException)
            {
                // Adaptador sem suporte a contadores.
            }
        }

        return (received, sent);
    }
}
