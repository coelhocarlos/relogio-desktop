using System.Diagnostics;

namespace RelogioDesktop;

internal sealed class GpuSampler : IDisposable
{
    private readonly object _gate = new();
    private PerformanceCounter[] _counters = Array.Empty<PerformanceCounter>();
    private DateTime _lastRefresh = DateTime.MinValue;
    private bool _available = true;

    public GpuSampler()
    {
        RefreshCounters();
    }

    /// <summary>
    /// Retorna o uso total estimado da GPU (0 a 100) desde a última amostra.
    /// </summary>
    public float Sample()
    {
        lock (_gate)
        {
            if (!_available)
            {
                return 0f;
            }

            if ((DateTime.UtcNow - _lastRefresh) > TimeSpan.FromSeconds(30) || _counters.Length == 0)
            {
                RefreshCounters();
            }

            if (_counters.Length == 0)
            {
                return 0f;
            }

            double total = 0d;

            foreach (PerformanceCounter counter in _counters)
            {
                try
                {
                    total += counter.NextValue();
                }
                catch
                {
                    // O processo/instância pode ter desaparecido entre a enumeração e a leitura.
                }
            }

            // Os contadores "GPU Engine" reportam uso por mecanismo; a soma é uma estimativa
            // simples do uso total. Limitamos a 100% para manter o cartão legível.
            return (float)Math.Clamp(total, 0d, 100d);
        }
    }

    private void RefreshCounters()
    {
        DisposeCounters();

        try
        {
            var category = new PerformanceCounterCategory("GPU Engine");
            string[] instances = category.GetInstanceNames();
            var counters = new List<PerformanceCounter>(instances.Length);

            foreach (string instance in instances)
            {
                try
                {
                    var counter = new PerformanceCounter("GPU Engine", "Utilization Percentage", instance, readOnly: true);
                    counter.NextValue(); // Primeira leitura inicializa o contador.
                    counters.Add(counter);
                }
                catch
                {
                    // Ignora instâncias inválidas.
                }
            }

            _counters = counters.ToArray();
            _lastRefresh = DateTime.UtcNow;
            _available = true;
        }
        catch
        {
            // Contadores de GPU indisponíveis neste sistema.
            _counters = Array.Empty<PerformanceCounter>();
            _lastRefresh = DateTime.UtcNow;
            _available = false;
        }
    }

    private void DisposeCounters()
    {
        foreach (PerformanceCounter counter in _counters)
        {
            try
            {
                counter.Dispose();
            }
            catch
            {
                // Ignora falhas ao liberar contador.
            }
        }

        _counters = Array.Empty<PerformanceCounter>();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            DisposeCounters();
            _available = false;
        }
    }
}
