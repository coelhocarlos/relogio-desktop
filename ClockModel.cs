using Timer = System.Windows.Forms.Timer;

namespace RelogioDesktop;

/// <summary>
/// Estado compartilhado entre os relógios de todos os monitores: hora, uso de CPU,
/// memória, rede, clima e anúncio de voz. Roda uma única vez, no thread da interface.
/// </summary>
internal sealed class ClockModel : IDisposable
{
    public const int HistorySize = 90;
    public const int CpuHistorySize = HistorySize;

    private static readonly TimeSpan WeatherInterval = TimeSpan.FromMinutes(20);

    private readonly AppSettings _settings;
    private readonly Control _dispatcher;
    private readonly Timer _timer;
    private readonly Timer _weatherTimer;
    private readonly CpuSampler _cpu = new();
    private readonly MemorySampler _memory = new();
    private readonly GpuSampler _gpu = new();
    private readonly NetworkSampler _network = new();
    private readonly SystemInfoSampler _system = new();
    private readonly DriveIoSampler _driveIo = new();
    private readonly WeatherService _weatherService = new();
    private readonly HourlySpeaker _speaker = new();
    private readonly List<float> _cpuHistory = new(HistorySize);
    private readonly List<float> _ramHistory = new(HistorySize);
    private readonly List<float> _gpuHistory = new(HistorySize);
    private readonly List<double> _networkHistory = new(HistorySize);
    private readonly List<double> _downloadHistory = new(HistorySize);
    private readonly List<double> _uploadHistory = new(HistorySize);
    private readonly CancellationTokenSource _lifetime = new();

    private CancellationTokenSource? _weatherRequest;
    private WeatherLocation? _weatherLocation;
    private int _tickCount;
    private bool _disposed;

    public ClockModel(AppSettings settings, Control dispatcher)
    {
        _settings = settings;
        _dispatcher = dispatcher;
        _weatherLocation = ReadLocation(settings);

        Now = DateTime.Now;
        _cpuHistory.Add(0f);
        _ramHistory.Add(0f);
        _gpuHistory.Add(0f);
        _networkHistory.Add(0d);
        _downloadHistory.Add(0d);
        _uploadHistory.Add(0d);
        _system.Refresh();

        _timer = new Timer { Interval = 1000 };
        _timer.Tick += (_, _) => Update();

        _weatherTimer = new Timer { Interval = (int)WeatherInterval.TotalMilliseconds };
        _weatherTimer.Tick += (_, _) => _ = RefreshWeatherAsync();
    }

    public DateTime Now { get; private set; }

    public float CurrentCpu => _cpuHistory.Count > 0 ? _cpuHistory[^1] : 0f;

    public float CurrentRam => _ramHistory.Count > 0 ? _ramHistory[^1] : 0f;

    public float CurrentGpu => _gpuHistory.Count > 0 ? _gpuHistory[^1] : 0f;

    public double CurrentNetwork => _networkHistory.Count > 0 ? _networkHistory[^1] : 0d;

    public IReadOnlyList<float> CpuHistory => _cpuHistory;

    public IReadOnlyList<float> RamHistory => _ramHistory;

    public IReadOnlyList<float> GpuHistory => _gpuHistory;

    public IReadOnlyList<double> NetworkHistory => _networkHistory;

    public IReadOnlyList<double> DownloadHistory => _downloadHistory;

    public IReadOnlyList<double> UploadHistory => _uploadHistory;

    public MemorySample Memory { get; private set; }

    public NetworkSample Network { get; private set; }

    public string ComputerName => _system.ComputerName;

    public TimeSpan Uptime => _system.Uptime;

    public NetworkIdentity NetworkIdentity => _system.Network;

    public IReadOnlyList<DriveUsage> Drives => _system.Drives;

    public IReadOnlyDictionary<string, DriveIoRate> DriveIo { get; private set; } =
        new Dictionary<string, DriveIoRate>(StringComparer.OrdinalIgnoreCase);

    public WeatherInfo? Weather { get; private set; }

    public string WeatherStatus { get; private set; } = "";

    public event EventHandler? Updated;

    public void Start()
    {
        if (_disposed)
        {
            return;
        }

        _timer.Start();
        _weatherTimer.Start();
        Update();

        _ = RefreshWeatherAsync();
    }

    public void SetWeatherLocation(WeatherLocation location)
    {
        if (_disposed)
        {
            return;
        }

        _weatherLocation = location;
        PersistLocation(location);
        WeatherStatus = "Atualizando clima...";
        Updated?.Invoke(this, EventArgs.Empty);
        _ = RefreshWeatherAsync();
    }

    public void RefreshWeather()
    {
        if (_disposed)
        {
            return;
        }

        WeatherStatus = "Atualizando clima...";
        Updated?.Invoke(this, EventArgs.Empty);
        _ = RefreshWeatherAsync();
    }

    public void SpeakCurrentTime()
    {
        if (_disposed)
        {
            return;
        }

        _speaker.AnnounceNow();
    }

    public void SpeakText(string text)
    {
        if (_disposed)
        {
            return;
        }

        _speaker.Speak(text);
    }

    public HourlySpeaker Speaker => _speaker;

    public void UseAutomaticLocation()
    {
        if (_disposed)
        {
            return;
        }

        _weatherLocation = null;
        _settings.WeatherLatitude = null;
        _settings.WeatherLongitude = null;
        _settings.WeatherCity = null;
        _settings.Save();

        WeatherStatus = "Localizando...";
        Updated?.Invoke(this, EventArgs.Empty);
        _ = RefreshWeatherAsync();
    }

    private void Update()
    {
        if (_disposed)
        {
            return;
        }

        Now = DateTime.Now;

        float cpu = _cpu.Sample();
        AddHistory(_cpuHistory, cpu);

        Memory = _memory.Sample();
        AddHistory(_ramHistory, Memory.Percent);

        float gpu = _gpu.Sample();
        AddHistory(_gpuHistory, gpu);

        Network = _network.Sample();
        AddHistory(_networkHistory, Network.BytesPerSecond);
        AddHistory(_downloadHistory, Network.DownloadBytesPerSecond);
        AddHistory(_uploadHistory, Network.UploadBytesPerSecond);

        if (_tickCount++ % 5 == 0)
        {
            _system.Refresh();
        }

        DriveIo = _driveIo.Sample();

        _speaker.Check(Now);
        Updated?.Invoke(this, EventArgs.Empty);
    }

    private static void AddHistory<T>(List<T> history, T value)
    {
        history.Add(value);

        while (history.Count > HistorySize)
        {
            history.RemoveAt(0);
        }
    }

    private async Task RefreshWeatherAsync()
    {
        if (_disposed)
        {
            return;
        }

        var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        CancellationTokenSource? previous = Interlocked.Exchange(ref _weatherRequest, request);
        previous?.Cancel();
        previous?.Dispose();

        CancellationToken token = request.Token;

        try
        {
            WeatherLocation? location = _weatherLocation;

            if (location is null)
            {
                SetWeatherStatus("Localizando...");
                location = await _weatherService.AutoLocateAsync(token).ConfigureAwait(false);

                if (token.IsCancellationRequested || _disposed)
                {
                    return;
                }

                if (location is null)
                {
                    SetWeatherStatus("Localização indisponível");
                    return;
                }

                _weatherLocation = location;
                PersistLocation(location);
            }

            WeatherInfo? info = await _weatherService.FetchAsync(location, token).ConfigureAwait(false);

            if (token.IsCancellationRequested || _disposed)
            {
                return;
            }

            if (info is null)
            {
                SetWeatherStatus("Clima indisponível");
                return;
            }

            PostToUi(() =>
            {
                if (_disposed)
                {
                    return;
                }

                Weather = info;
                WeatherStatus = "";
                Updated?.Invoke(this, EventArgs.Empty);
            });
        }
        catch (OperationCanceledException)
        {
            // Uma atualização mais nova substituiu esta.
        }
        catch (Exception ex)
        {
            AppLog.Error("Atualizar clima", ex);
            SetWeatherStatus("Falha ao obter clima");
        }
    }

    private void SetWeatherStatus(string status)
    {
        PostToUi(() =>
        {
            if (_disposed)
            {
                return;
            }

            WeatherStatus = status;
            Updated?.Invoke(this, EventArgs.Empty);
        });
    }

    private void PostToUi(Action action)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            if (_dispatcher.IsDisposed)
            {
                return;
            }

            _dispatcher.BeginInvoke(action);
        }
        catch (ObjectDisposedException)
        {
            // O aplicativo está sendo encerrado.
        }
        catch (InvalidOperationException)
        {
            // A janela de despacho ainda não está disponível.
        }
    }

    private void PersistLocation(WeatherLocation location)
    {
        _settings.WeatherLatitude = location.Latitude;
        _settings.WeatherLongitude = location.Longitude;
        _settings.WeatherCity = location.DisplayName;
        _settings.Save();
    }

    private static WeatherLocation? ReadLocation(AppSettings settings)
    {
        if (!settings.HasWeatherLocation)
        {
            return null;
        }

        return new WeatherLocation
        {
            Latitude = settings.WeatherLatitude!.Value,
            Longitude = settings.WeatherLongitude!.Value,
            City = settings.WeatherCity ?? ""
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _timer.Stop();
        _timer.Dispose();
        _weatherTimer.Stop();
        _weatherTimer.Dispose();

        try
        {
            _lifetime.Cancel();
        }
        catch
        {
            // Ignora falhas ao cancelar operações pendentes.
        }

        _weatherRequest?.Cancel();
        _weatherRequest?.Dispose();
        _weatherRequest = null;
        _lifetime.Dispose();
        _gpu.Dispose();
        _driveIo.Dispose();
        _speaker.Dispose();
    }
}
