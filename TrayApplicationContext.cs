using System.IO;
using Microsoft.Win32;
using OpenFileDialog = System.Windows.Forms.OpenFileDialog;

namespace RelogioDesktop;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly AppSettings _settings;
    private readonly ClockModel _model;
    private readonly Dictionary<string, ClockForm> _clocks =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Control _dispatcher = new();
    private readonly VoiceCommandMonitor _voiceMonitor;

    private readonly NotifyIcon _notifyIcon;
    private readonly Icon? _ownedIcon;
    private readonly ToolStripMenuItem _gradientItem;
    private readonly ToolStripMenuItem _wallpaperItem;
    private readonly ToolStripMenuItem _imageItem;
    private readonly ToolStripMenuItem _videoItem;
    private readonly ToolStripMenuItem _removeBackgroundItem;
    private readonly ToolStripMenuItem _autoLocationItem;
    private readonly ToolStripMenuItem _cityInfoItem;
    private readonly ToolStripMenuItem _showClockItem;
    private readonly ToolStripMenuItem _showWeatherItem;
    private readonly ToolStripMenuItem _showSystemItem;
    private readonly ToolStripMenuItem _showMetricsItem;
    private readonly ToolStripMenuItem _monitorMenu;
    private readonly ToolStripMenuItem _startWithWindowsItem;
    private readonly ToolStripMenuItem _voiceMonitorItem;

    private bool _exiting;
    private bool _cleanedUp;
    private bool _videoErrorShown;

    public TrayApplicationContext()
    {
        _settings = AppSettings.Load();

        // Se o executável foi movido, mantém o caminho da inicialização automática correto.
        StartupRegistration.RefreshIfEnabled();

        // Handle usado apenas para levar mudanças de clima/vídeo para o thread da interface.
        _ = _dispatcher.Handle;
        _model = new ClockModel(_settings, _dispatcher);

        SyncClockForms();
        _model.Start();

        var menu = new ContextMenuStrip
        {
            ShowImageMargin = true,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point)
        };

        var openItem = new ToolStripMenuItem("Abrir")
        {
            Font = new Font(menu.Font, FontStyle.Bold)
        };
        openItem.Click += (_, _) => OpenClock();

        var backgroundMenu = new ToolStripMenuItem("Fundo");

        _gradientItem = CreateBackgroundModeItem("Gradiente (padrão)", BackgroundMode.Gradient);
        _wallpaperItem = CreateBackgroundModeItem("Papel de parede do Windows", BackgroundMode.WindowsWallpaper);

        _imageItem = new ToolStripMenuItem("Imagem personalizada...");
        _imageItem.Click += (_, _) => ChooseImage();

        _videoItem = new ToolStripMenuItem("Vídeo personalizado...");
        _videoItem.Click += (_, _) => ChooseVideo();

        _removeBackgroundItem = new ToolStripMenuItem("Remover fundo personalizado");
        _removeBackgroundItem.Click += (_, _) => RemoveCustomBackground();

        backgroundMenu.DropDownItems.Add(_gradientItem);
        backgroundMenu.DropDownItems.Add(_wallpaperItem);
        backgroundMenu.DropDownItems.Add(new ToolStripSeparator());
        backgroundMenu.DropDownItems.Add(_imageItem);
        backgroundMenu.DropDownItems.Add(_videoItem);
        backgroundMenu.DropDownItems.Add(new ToolStripSeparator());
        backgroundMenu.DropDownItems.Add(_removeBackgroundItem);
        backgroundMenu.DropDownOpening += (_, _) => UpdateMenuState();

        var weatherMenu = new ToolStripMenuItem("Clima");

        _cityInfoItem = new ToolStripMenuItem("Cidade: automática")
        {
            Enabled = false
        };

        var forecastItem = new ToolStripMenuItem("Previsão de 7 dias...");
        forecastItem.Click += (_, _) => ShowForecast();

        var refreshWeatherItem = new ToolStripMenuItem("Atualizar agora");
        refreshWeatherItem.Click += (_, _) => RefreshWeather();

        var chooseCityItem = new ToolStripMenuItem("Definir cidade...");
        chooseCityItem.Click += (_, _) => ChooseCity();

        _autoLocationItem = new ToolStripMenuItem("Usar localização automática");
        _autoLocationItem.Click += (_, _) => UseAutomaticLocation();

        weatherMenu.DropDownItems.Add(_cityInfoItem);
        weatherMenu.DropDownItems.Add(new ToolStripSeparator());
        weatherMenu.DropDownItems.Add(forecastItem);
        weatherMenu.DropDownItems.Add(refreshWeatherItem);
        weatherMenu.DropDownItems.Add(chooseCityItem);
        weatherMenu.DropDownItems.Add(_autoLocationItem);
        weatherMenu.DropDownOpening += (_, _) => UpdateMenuState();

        var widgetsMenu = new ToolStripMenuItem("Widgets");
        _showClockItem = CreateWidgetItem("Relógio", () => _settings.ShowClock, value => _settings.ShowClock = value);
        _showWeatherItem = CreateWidgetItem("Clima", () => _settings.ShowWeather, value => _settings.ShowWeather = value);
        _showSystemItem = CreateWidgetItem("Sistema", () => _settings.ShowSystem, value => _settings.ShowSystem = value);
        _showMetricsItem = CreateWidgetItem("Monitoramento (CPU/RAM/GPU/Rede)", () => _settings.ShowMetrics, value => _settings.ShowMetrics = value);
        widgetsMenu.DropDownItems.Add(_showClockItem);
        widgetsMenu.DropDownItems.Add(_showWeatherItem);
        widgetsMenu.DropDownItems.Add(_showSystemItem);
        widgetsMenu.DropDownItems.Add(_showMetricsItem);
        widgetsMenu.DropDownOpening += (_, _) => UpdateMenuState();

        _monitorMenu = new ToolStripMenuItem("Monitor");
        _monitorMenu.DropDownOpening += (_, _) => BuildMonitorMenu();

        _startWithWindowsItem = new ToolStripMenuItem("Iniciar com o Windows");
        _startWithWindowsItem.Click += (_, _) => ToggleStartWithWindows();

        _voiceMonitorItem = new ToolStripMenuItem("Monitor de voz (comandos)");
        _voiceMonitorItem.Click += (_, _) => ToggleVoiceMonitor();

        var voiceSettingsItem = new ToolStripMenuItem("Configurar voz e IA...");
        voiceSettingsItem.Click += (_, _) => OpenVoiceAiSettings();

        var askAiItem = new ToolStripMenuItem("Perguntar para a IA...");
        askAiItem.Click += (_, _) => AskAi();

        var voiceMenu = new ToolStripMenuItem("Voz e IA");
        voiceMenu.DropDownItems.Add(_voiceMonitorItem);
        voiceMenu.DropDownItems.Add(voiceSettingsItem);
        voiceMenu.DropDownItems.Add(new ToolStripSeparator());
        voiceMenu.DropDownItems.Add(askAiItem);
        voiceMenu.DropDownOpening += (_, _) => UpdateMenuState();

        var speakNowItem = new ToolStripMenuItem("Falar a hora agora");
        speakNowItem.Click += (_, _) => SpeakCurrentTime();

        var closeItem = new ToolStripMenuItem("Fechar");
        closeItem.Click += (_, _) => ExitApplication();

        menu.Items.Add(openItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(backgroundMenu);
        menu.Items.Add(weatherMenu);
        menu.Items.Add(widgetsMenu);
        menu.Items.Add(_monitorMenu);
        menu.Items.Add(voiceMenu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(speakNowItem);
        menu.Items.Add(_startWithWindowsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(closeItem);
        menu.Opening += (_, _) => UpdateMenuState();

        _ownedIcon = LoadTrayIcon(out Icon icon);

        _notifyIcon = new NotifyIcon
        {
            Icon = icon,
            Text = "Relógio da área de trabalho - abrir/fechar",
            Visible = true,
            ContextMenuStrip = menu
        };
        _notifyIcon.DoubleClick += (_, _) => OpenClock();

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _voiceMonitor = new VoiceCommandMonitor(_settings, _dispatcher, _model.Speaker);
        _voiceMonitor.StatusChanged += message => ShowBalloon("Voz e IA", message);
        _voiceMonitor.QuestionInputRequested += () =>
        {
            try
            {
                if (!_dispatcher.IsDisposed)
                {
                    _dispatcher.BeginInvoke(AskAi);
                }
            }
            catch
            {
                // app encerrando
            }
        };
        _voiceMonitor.ApplySettings();

        UpdateMenuState();

        string monitorText = _clocks.Count == 1
            ? "1 monitor"
            : $"{_clocks.Count} monitores";

        _notifyIcon.ShowBalloonTip(
            5000,
            "Relógio da área de trabalho",
            $"Ativo em {monitorText}. Use o ícone na bandeja para abrir, fechar, trocar o fundo, escolher a cidade do clima ou iniciar com o Windows.",
            ToolTipIcon.Info);
    }

    private ToolStripMenuItem CreateBackgroundModeItem(string text, BackgroundMode mode)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => SetBackgroundMode(mode);
        return item;
    }

    private ToolStripMenuItem CreateWidgetItem(string text, Func<bool> get, Action<bool> set)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => ToggleWidget(get, set);
        return item;
    }

    private void SyncClockForms()
    {
        if (_exiting || _cleanedUp)
        {
            return;
        }

        Screen[] screens = Screen.AllScreens;
        var selected = _settings.SelectedMonitor;
        bool all = string.IsNullOrWhiteSpace(selected);

        var wanted = new HashSet<string>(
            screens
                .Where(s => all || string.Equals(s.DeviceName, selected, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.DeviceName),
            StringComparer.OrdinalIgnoreCase);

        // Se o monitor selecionado não existe mais, volta para "Todos".
        if (!all && wanted.Count == 0)
        {
            _settings.SelectedMonitor = null;
            _settings.Save();
            wanted = new HashSet<string>(screens.Select(s => s.DeviceName), StringComparer.OrdinalIgnoreCase);
        }

        foreach (var pair in _clocks.Where(p => !wanted.Contains(p.Key)).ToList())
        {
            pair.Value.CloseForExit();
            pair.Value.Dispose();
            _clocks.Remove(pair.Key);
        }

        foreach (Screen screen in screens.Where(s => wanted.Contains(s.DeviceName)))
        {
            if (!_clocks.TryGetValue(screen.DeviceName, out ClockForm? clock) ||
                clock.IsDisposed)
            {
                clock?.Dispose();
                clock = new ClockForm(screen, _model, _settings);
                clock.BackgroundFailed += OnClockBackgroundFailed;
                _clocks[screen.DeviceName] = clock;
            }

            clock.ShowOnDesktop();
        }
    }

    private void UpdateMenuState()
    {
        BackgroundMode mode = _settings.BackgroundMode;

        _gradientItem.Checked = mode == BackgroundMode.Gradient;
        _wallpaperItem.Checked = mode == BackgroundMode.WindowsWallpaper;
        _imageItem.Checked = mode == BackgroundMode.Image;
        _videoItem.Checked = mode == BackgroundMode.Video;
        _removeBackgroundItem.Enabled = mode is BackgroundMode.Image or BackgroundMode.Video;

        _imageItem.Text = mode == BackgroundMode.Image
            ? $"Imagem: {GetFileName(_settings.BackgroundPath)}"
            : "Imagem personalizada...";

        _videoItem.Text = mode == BackgroundMode.Video
            ? $"Vídeo: {GetFileName(_settings.BackgroundPath)}"
            : "Vídeo personalizado...";

        _autoLocationItem.Checked = !_settings.HasWeatherLocation;
        _cityInfoItem.Text = _settings.HasWeatherLocation
            ? $"Cidade: {_settings.WeatherCity}"
            : "Cidade: automática (pelo IP)";

        _showClockItem.Checked = _settings.ShowClock;
        _showWeatherItem.Checked = _settings.ShowWeather;
        _showSystemItem.Checked = _settings.ShowSystem;
        _showMetricsItem.Checked = _settings.ShowMetrics;
        _voiceMonitorItem.Checked = _settings.VoiceCommandsEnabled;

        _startWithWindowsItem.Checked = StartupRegistration.IsEnabled();
    }

    private static string GetFileName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "(arquivo removido)";
        }

        try
        {
            return Path.GetFileName(path);
        }
        catch
        {
            return path;
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        PostToUi(SyncClockForms);
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_settings.BackgroundMode != BackgroundMode.WindowsWallpaper)
        {
            return;
        }

        if (e.Category is not (UserPreferenceCategory.Desktop or UserPreferenceCategory.General))
        {
            return;
        }

        PostToUi(() =>
        {
            foreach (ClockForm clock in _clocks.Values)
            {
                clock.ReloadBackground();
            }
        });
    }

    private void PostToUi(Action action)
    {
        if (_exiting || _cleanedUp || _dispatcher.IsDisposed)
        {
            return;
        }

        try
        {
            if (_dispatcher.InvokeRequired)
            {
                _dispatcher.BeginInvoke(action);
            }
            else
            {
                action();
            }
        }
        catch (ObjectDisposedException)
        {
            // O aplicativo está sendo encerrado.
        }
    }

    private void SetBackgroundMode(BackgroundMode mode)
    {
        if (_exiting)
        {
            return;
        }

        _settings.BackgroundMode = mode;
        _settings.Save();
        ApplyBackground();

        string message = mode switch
        {
            BackgroundMode.WindowsWallpaper => "Exibindo o papel de parede do Windows.",
            BackgroundMode.Gradient => "Fundo gradiente restaurado.",
            _ => "Fundo atualizado."
        };

        ShowBalloon("Fundo", message);
    }

    private void ChooseImage()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Escolher imagem de fundo",
            Filter = "Imagens|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp|Todos os arquivos|*.*",
            CheckFileExists = true,
            RestoreDirectory = true
        };

        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        _settings.BackgroundMode = BackgroundMode.Image;
        _settings.BackgroundPath = dialog.FileName;
        _settings.Save();
        ApplyBackground();

        ShowBalloon("Fundo", $"Imagem aplicada: {Path.GetFileName(dialog.FileName)}");
    }

    private void ChooseVideo()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Escolher vídeo de fundo",
            Filter = "Vídeos|*.mp4;*.m4v;*.wmv;*.avi;*.mkv;*.mov|Todos os arquivos|*.*",
            CheckFileExists = true,
            RestoreDirectory = true
        };

        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        _settings.BackgroundMode = BackgroundMode.Video;
        _settings.BackgroundPath = dialog.FileName;
        _settings.Save();
        _videoErrorShown = false;
        ApplyBackground();

        ShowBalloon(
            "Fundo em vídeo",
            $"Vídeo aplicado: {Path.GetFileName(dialog.FileName)}. Se o formato não for suportado, o gradiente continua sendo usado.",
            ToolTipIcon.Info);
    }

    private void RemoveCustomBackground()
    {
        if (_exiting)
        {
            return;
        }

        _settings.BackgroundMode = BackgroundMode.WindowsWallpaper;
        _settings.BackgroundPath = null;
        _settings.Save();
        ApplyBackground();

        ShowBalloon("Fundo", "Fundo personalizado removido. O papel de parede do Windows está sendo exibido.");
    }

    private void ApplyBackground()
    {
        foreach (ClockForm clock in _clocks.Values)
        {
            clock.ApplySettings();
        }
    }

    private void ToggleWidget(Func<bool> get, Action<bool> set)
    {
        if (_exiting)
        {
            return;
        }

        set(!get());
        _settings.Save();
        UpdateMenuState();

        foreach (ClockForm clock in _clocks.Values)
        {
            clock.RefreshDisplay();
        }
    }

    private void BuildMonitorMenu()
    {
        _monitorMenu.DropDownItems.Clear();

        string? selected = _settings.SelectedMonitor;

        var allItem = new ToolStripMenuItem("Todos os monitores")
        {
            Checked = string.IsNullOrWhiteSpace(selected)
        };
        allItem.Click += (_, _) => SelectMonitor(null);
        _monitorMenu.DropDownItems.Add(allItem);

        if (Screen.AllScreens.Length > 1)
        {
            _monitorMenu.DropDownItems.Add(new ToolStripSeparator());
        }

        for (int i = 0; i < Screen.AllScreens.Length; i++)
        {
            Screen screen = Screen.AllScreens[i];
            string name = $"Monitor {i + 1}{(screen.Primary ? " (principal)" : "")}";

            var item = new ToolStripMenuItem(name)
            {
                Checked = string.Equals(selected, screen.DeviceName, StringComparison.OrdinalIgnoreCase)
            };
            string deviceName = screen.DeviceName;
            item.Click += (_, _) => SelectMonitor(deviceName);
            _monitorMenu.DropDownItems.Add(item);
        }
    }

    private void SelectMonitor(string? deviceName)
    {
        if (_exiting)
        {
            return;
        }

        _settings.SelectedMonitor = string.IsNullOrWhiteSpace(deviceName) ? null : deviceName;
        _settings.Save();
        SyncClockForms();
        UpdateMenuState();

        string message = string.IsNullOrWhiteSpace(_settings.SelectedMonitor)
            ? "Relógio ativo em todos os monitores."
            : "Relógio ativo apenas no monitor selecionado.";

        ShowBalloon("Monitor", message);
    }

    private void ShowForecast()
    {
        if (_exiting)
        {
            return;
        }

        using var dialog = new ForecastDialog(_model);
        dialog.ShowDialog();
    }

    private void RefreshWeather()
    {
        if (_exiting)
        {
            return;
        }

        _model.RefreshWeather();
        ShowBalloon("Clima", "Atualizando as informações do clima...");
    }

    private void ChooseCity()
    {
        if (_exiting)
        {
            return;
        }

        using var dialog = new CityDialog();

        if (dialog.ShowDialog() == DialogResult.OK && dialog.SelectedLocation is { } location)
        {
            _model.SetWeatherLocation(location);
            UpdateMenuState();

            ShowBalloon("Clima", $"Cidade definida: {location.DisplayName}");
        }
    }

    private void UseAutomaticLocation()
    {
        if (_exiting)
        {
            return;
        }

        _model.UseAutomaticLocation();
        UpdateMenuState();
        ShowBalloon("Clima", "Localização automática ativada. A cidade será estimada pelo seu IP.");
    }

    private void SpeakCurrentTime()
    {
        if (_exiting)
        {
            return;
        }

        _model.SpeakCurrentTime();

        ShowBalloon(
            "Voz",
            "Falando a hora atual. Se não ouvir nada, confira o volume do Windows e o dispositivo de saída.");
    }

    private void ToggleVoiceMonitor()
    {
        if (_exiting)
        {
            return;
        }

        _settings.VoiceCommandsEnabled = !_settings.VoiceCommandsEnabled;
        _settings.Save();
        _voiceMonitor.ApplySettings();
        UpdateMenuState();

        ShowBalloon(
            "Voz e IA",
            _settings.VoiceCommandsEnabled
                ? $"Monitor de voz ativado. Diga \"{_settings.VoiceWakeWord ?? "computador"}\", aguarde \"Aguardando o pedido\" e peça para abrir o Bloco de Notas, Chrome ou Edge."
                : "Monitor de voz desativado.");
    }

    private void OpenVoiceAiSettings()
    {
        if (_exiting)
        {
            return;
        }

        using var dialog = new VoiceAiDialog(_settings);
        if (dialog.ShowDialog() == DialogResult.OK)
        {
            _voiceMonitor.ApplySettings();
            UpdateMenuState();
            ShowBalloon("Voz e IA", "Configurações de voz/IA salvas.");
        }
    }

    private void AskAi()
    {
        if (_exiting)
        {
            return;
        }

        if (!_settings.AiEnabled || _settings.AiProvider == AiProviderKind.None || string.IsNullOrWhiteSpace(_settings.AiApiKey))
        {
            ShowBalloon("Voz e IA", "Configure a IA (provedor + chave) em 'Configurar voz e IA...'.", ToolTipIcon.Warning);
            OpenVoiceAiSettings();
            if (!_settings.AiEnabled || string.IsNullOrWhiteSpace(_settings.AiApiKey))
            {
                return;
            }
        }

        using var dialog = new AskAiDialog();
        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        string question = dialog.Question;
        if (string.IsNullOrWhiteSpace(question))
        {
            return;
        }

        ShowBalloon("Voz e IA", "Consultando a IA...");
        _ = Task.Run(async () =>
        {
            try
            {
                var ai = new AiResponder(_settings);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                string answer = await ai.AskAsync(question, cts.Token).ConfigureAwait(false);
                _model.SpeakText(answer);
                ShowBalloon("Voz e IA", "Resposta recebida e falada.");
            }
            catch (Exception ex)
            {
                AppLog.Error("Perguntar para IA (menu)", ex);
                ShowBalloon("Voz e IA", "Falha ao consultar a IA. Veja o log.", ToolTipIcon.Warning);
            }
        });
    }

    private void ToggleStartWithWindows()
    {
        if (_exiting)
        {
            return;
        }

        bool currentlyEnabled = StartupRegistration.IsEnabled();

        if (StartupRegistration.TrySetEnabled(!currentlyEnabled, out string? error))
        {
            string message = currentlyEnabled
                ? "O relógio não será mais iniciado com o Windows."
                : "O relógio vai iniciar junto com o Windows, usando este executável.";

            ShowBalloon("Inicialização", message);
        }
        else
        {
            string message = currentlyEnabled
                ? $"Não foi possível desativar a inicialização automática: {error}"
                : $"Não foi possível ativar a inicialização automática: {error}";

            ShowBalloon("Inicialização", message, ToolTipIcon.Warning);
        }

        UpdateMenuState();
    }

    private void OnClockBackgroundFailed(object? sender, string message)
    {
        if (_videoErrorShown || _exiting)
        {
            return;
        }

        _videoErrorShown = true;
        ShowBalloon("Vídeo de fundo", message, ToolTipIcon.Warning);
    }

    private void OpenClock()
    {
        if (_exiting)
        {
            return;
        }

        SyncClockForms();

        _notifyIcon.ShowBalloonTip(
            2500,
            "Relógio da área de trabalho",
            "Relógio reposicionado em todos os monitores.",
            ToolTipIcon.Info);
    }

    private void ShowBalloon(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
    {
        if (_exiting || _cleanedUp)
        {
            return;
        }

        _notifyIcon.ShowBalloonTip(3500, title, message, icon);
    }

    private void ExitApplication()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        Cleanup();
        ExitThread();
    }

    private void Cleanup()
    {
        if (_cleanedUp)
        {
            return;
        }

        _cleanedUp = true;

        try
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }
        catch
        {
            // Ignora falhas durante o encerramento.
        }

        _voiceMonitor.Dispose();
        _model.Dispose();

        foreach (ClockForm clock in _clocks.Values.ToList())
        {
            clock.CloseForExit();
            clock.Dispose();
        }

        _clocks.Clear();

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _ownedIcon?.Dispose();

        if (!_dispatcher.IsDisposed)
        {
            _dispatcher.Dispose();
        }
    }

    private static Icon? LoadTrayIcon(out Icon icon)
    {
        Icon? owned = null;

        try
        {
            owned = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch
        {
            // Se o executável não tiver um ícone associado, usa o ícone padrão.
        }

        icon = owned ?? SystemIcons.Application;
        return owned;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Cleanup();
        }

        base.Dispose(disposing);
    }
}
