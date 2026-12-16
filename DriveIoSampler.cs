using System.Diagnostics;

namespace RelogioDesktop;

internal sealed class DriveIoSampler : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, (PerformanceCounter Read, PerformanceCounter Write)> _counters =
        new(StringComparer.OrdinalIgnoreCase);
    private bool _loaded;
    private bool _available = true;

    /// <summary>
    /// Taxas de leitura/gravação por unidade em bytes por segundo.
    /// </summary>
    public IReadOnlyDictionary<string, DriveIoRate> Sample()
    {
        lock (_gate)
        {
            var rates = new Dictionary<string, DriveIoRate>(StringComparer.OrdinalIgnoreCase);

            if (!_available)
            {
                return rates;
            }

            try
            {
                if (!_loaded)
                {
                    LoadCounters();
                    _loaded = true;
                }

                foreach ((string key, var counters) in _counters)
                {
                    try
                    {
                        double read = counters.Read.NextValue();
                        double write = counters.Write.NextValue();
                        rates[key] = new DriveIoRate(read, write);
                    }
                    catch
                    {
                        // Unidade removida ou contador indisponível.
                    }
                }
            }
            catch
            {
                _available = false;
            }

            return rates;
        }
    }

    private void LoadCounters()
    {
        string[] instances = PerformanceCounterCategory.GetCategories()
            .Any(c => c.CategoryName == "LogicalDisk")
            ? new PerformanceCounterCategory("LogicalDisk").GetInstanceNames()
            : Array.Empty<string>();

        foreach (string instance in instances)
        {
            if (instance == "_Total" || !instance.EndsWith(':'))
            {
                continue;
            }

            try
            {
                var read = new PerformanceCounter("LogicalDisk", "Disk Read Bytes/sec", instance, true);
                var write = new PerformanceCounter("LogicalDisk", "Disk Write Bytes/sec", instance, true);
                read.NextValue();
                write.NextValue();
                _counters[instance.TrimEnd(':')] = (read, write);
            }
            catch
            {
                // Contador sem suporte nesta unidade.
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach ((_, var counters) in _counters)
            {
                try
                {
                    counters.Read.Dispose();
                    counters.Write.Dispose();
                }
                catch
                {
                    // Ignora falhas ao liberar contador.
                }
            }

            _counters.Clear();
            _available = false;
        }
    }
}

internal readonly record struct DriveIoRate(double ReadBytesPerSecond, double WriteBytesPerSecond);
