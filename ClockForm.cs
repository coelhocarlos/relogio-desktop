using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using Timer = System.Windows.Forms.Timer;

namespace RelogioDesktop;

internal sealed class ClockForm : Form
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private static readonly Color AccentColor = Color.FromArgb(56, 189, 248);
    private static readonly Color TextColor = Color.FromArgb(248, 250, 252);
    private static readonly Color MutedColor = Color.FromArgb(148, 163, 184);

    private static readonly StringFormat Typographic = new(StringFormat.GenericTypographic)
    {
        FormatFlags = StringFormatFlags.NoClip | StringFormatFlags.NoWrap
    };

    private static readonly StringFormat Ellipsis = new()
    {
        Trimming = StringTrimming.EllipsisCharacter,
        FormatFlags = StringFormatFlags.NoWrap
    };

    private readonly ClockModel _model;
    private readonly AppSettings _settings;
    private readonly string _screenName;
    private Screen _screen;

    private Bitmap? _background;
    private Bitmap? _videoFrame;
    private VideoBackground? _video;
    private Timer? _videoTimer;
    private Timer? _videoTimeout;
    private Timer? _attachRetryTimer;
    private int _attachRetryCount;
    private bool _videoFailed;
    private int _videoGeneration;
    private string? _wallpaperPath;
    private int _wallpaperStyle = 10;
    private bool _wallpaperTile;
    private bool _wallpaperLoaded;
    private float _fontScale = -1f;
    private bool _resourcesDisposed;

    private Font? _timeFont;
    private Font? _secondsFont;
    private Font? _greetingFont;
    private Font? _dateFont;
    private Font? _cardLabelFont;
    private Font? _valueFont;
    private Font? _valueUnitFont;
    private Font? _smallFont;
    private Font? _weatherTempFont;
    private Font? _weatherCityFont;
    private Font? _weatherSmallFont;
    private Font? _systemTitleFont;
    private Font? _systemLabelFont;
    private Font? _systemDriveFont;

    public ClockForm(Screen screen, ClockModel model, AppSettings settings)
    {
        _screen = screen;
        _screenName = screen.DeviceName;
        _model = model;
        _settings = settings;

        Text = $"Relógio da Área de Trabalho ({screen.DeviceName})";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        MinimizeBox = false;
        MaximizeBox = false;
        ControlBox = false;
        TopMost = false;
        BackColor = Color.FromArgb(5, 10, 20);
        DoubleBuffered = true;
        ResizeRedraw = true;

        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint,
            true);

        _model.Updated += OnModelUpdated;
    }

    public string ScreenName => _screenName;

    public event EventHandler<string>? BackgroundFailed;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= (int)(NativeMethods.WS_EX_TRANSPARENT
                               | NativeMethods.WS_EX_TOOLWINDOW
                               | NativeMethods.WS_EX_NOACTIVATE);
            return cp;
        }
    }

    public void ShowOnDesktop()
    {
        if (IsDisposed)
        {
            return;
        }

        Screen? current = Screen.AllScreens.FirstOrDefault(
            s => string.Equals(s.DeviceName, _screenName, StringComparison.OrdinalIgnoreCase));

        if (current is null)
        {
            return;
        }

        _screen = current;

        if (!IsHandleCreated)
        {
            _ = Handle;
        }

        AttachToDesktop();

        if (!Visible)
        {
            Show();
        }

        // O Show() do WinForms pode reajustar a janela; garante a posição final.
        AttachToDesktop();

        if (_settings.BackgroundMode == BackgroundMode.WindowsWallpaper)
        {
            LoadWallpaperInfo();
        }

        Invalidate();
    }

    /// <summary>
    /// Lê o papel de parede fora do WM_PAINT: chamadas COM não podem ser feitas
    /// durante o processamento síncrono de entrada do Windows.
    /// </summary>
    private void LoadWallpaperInfo()
    {
        _wallpaperPath = DesktopWallpaper.TryGetWallpaperPath(_screen);
        (_wallpaperStyle, _wallpaperTile) = DesktopWallpaper.GetWallpaperStyle();
        _wallpaperLoaded = true;
    }

    /// <summary>
    /// Aplica mudanças de fundo feitas pela bandeja e reinicia o vídeo, se for o caso.
    /// </summary>
    public void ApplySettings()
    {
        if (IsDisposed)
        {
            return;
        }

        StopVideo();
        _videoFailed = false;
        _wallpaperLoaded = false;
        _wallpaperPath = null;
        _background?.Dispose();
        _background = null;

        if (_settings.BackgroundMode == BackgroundMode.WindowsWallpaper)
        {
            LoadWallpaperInfo();
        }

        Invalidate();
    }

    /// <summary>
    /// Recarrega o papel de parede quando o Windows troca a imagem.
    /// </summary>
    public void ReloadBackground()
    {
        if (IsDisposed)
        {
            return;
        }

        _wallpaperLoaded = false;
        _wallpaperPath = null;

        if (_settings.BackgroundMode == BackgroundMode.WindowsWallpaper)
        {
            LoadWallpaperInfo();
        }

        _background?.Dispose();
        _background = null;
        Invalidate();
    }

    public void CloseForExit()
    {
        if (!IsDisposed)
        {
            Close();
        }
    }

    private void AttachToDesktop()
    {
        if (DesktopHost.Attach(Handle, _screen.Bounds, out _))
        {
            StopAttachRetry();
            return;
        }

        // Fallback raro (caso o Explorer bloqueie o acoplamento): mantém a janela
        // inteira no monitor, sem foco e transparente ao mouse.
        Rectangle bounds = _screen.Bounds;
        NativeMethods.SetWindowPos(
            Handle,
            IntPtr.Zero,
            bounds.Left,
            bounds.Top,
            bounds.Width,
            bounds.Height,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);

        // Ao iniciar junto com o Windows, o Explorer pode ainda não ter criado a
        // camada da área de trabalho. Tenta novamente por alguns segundos.
        StartAttachRetry();
    }

    private void StartAttachRetry()
    {
        if (_attachRetryTimer is not null || IsDisposed)
        {
            return;
        }

        _attachRetryCount = 0;
        _attachRetryTimer = new Timer { Interval = 2000 };
        _attachRetryTimer.Tick += (_, _) =>
        {
            if (IsDisposed)
            {
                StopAttachRetry();
                return;
            }

            _attachRetryCount++;

            Screen? current = Screen.AllScreens.FirstOrDefault(
                s => string.Equals(s.DeviceName, _screenName, StringComparison.OrdinalIgnoreCase));

            if (current is not null)
            {
                _screen = current;
            }

            if (DesktopHost.Attach(Handle, _screen.Bounds, out _))
            {
                StopAttachRetry();

                if (!Visible)
                {
                    Show();
                }

                DesktopHost.Attach(Handle, _screen.Bounds, out _);
                Invalidate();
            }
            else if (_attachRetryCount >= 15)
            {
                // Desiste após ~30 segundos e mantém o fallback em tela cheia.
                StopAttachRetry();
            }
        };
        _attachRetryTimer.Start();
    }

    private void StopAttachRetry()
    {
        _attachRetryTimer?.Stop();
        _attachRetryTimer?.Dispose();
        _attachRetryTimer = null;
        _attachRetryCount = 0;
    }

    private void OnModelUpdated(object? sender, EventArgs e)
    {
        if (!IsDisposed && Visible)
        {
            Invalidate();
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // O fundo completo é desenhado no OnPaint, dentro do buffer duplo.
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            return;
        }

        EnsureBackground();
        EnsureFonts();
        EnsureVideo();

        if (_videoFrame is not null &&
            _settings.BackgroundMode == BackgroundMode.Video &&
            !_videoFailed)
        {
            InterpolationMode previousMode = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.DrawImage(
                _videoFrame,
                new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
            g.InterpolationMode = previousMode;
        }
        else if (_background is not null)
        {
            g.DrawImageUnscaled(_background, 0, 0);
        }

        if (_settings.BackgroundMode != BackgroundMode.Gradient)
        {
            DrawBackdropScrim(g);
        }

        try
        {
            DrawClock(g);
            DrawWeather(g);
            DrawSystemPanel(g);
            DrawMetricsCard(g);
        }
        catch (Exception ex)
        {
            AppLog.Error("OnPaint", ex);
        }
    }

    private void EnsureFonts()
    {
        float width = ClientSize.Width;
        float height = ClientSize.Height;

        // Escala pelo menor eixo para o conteúdo caber também em telas retrato.
        float scale = Math.Clamp(
            Math.Min(width / 1920f, height / 1080f),
            0.60f,
            3.2f);

        if (Math.Abs(scale - _fontScale) < 0.0001f)
        {
            return;
        }

        DisposeFonts();
        _fontScale = scale;

        _timeFont = CreateFont("Segoe UI Light", 190f * scale, FontStyle.Regular);
        _secondsFont = CreateFont("Segoe UI", 46f * scale, FontStyle.Regular);
        _greetingFont = CreateFont("Segoe UI Semibold", 18f * scale, FontStyle.Regular);
        _dateFont = CreateFont("Segoe UI", 26f * scale, FontStyle.Regular);
        _cardLabelFont = CreateFont("Segoe UI Semibold", 13f * scale, FontStyle.Regular);
        _valueFont = CreateFont("Segoe UI Light", 48f * scale, FontStyle.Regular);
        _valueUnitFont = CreateFont("Segoe UI", 20f * scale, FontStyle.Regular);
        _smallFont = CreateFont("Segoe UI", 12f * scale, FontStyle.Regular);
        _weatherTempFont = CreateFont("Segoe UI Light", 36f * scale, FontStyle.Regular);
        _weatherCityFont = CreateFont("Segoe UI Semibold", 13f * scale, FontStyle.Regular);
        _weatherSmallFont = CreateFont("Segoe UI", 11f * scale, FontStyle.Regular);
        _systemTitleFont = CreateFont("Segoe UI Semibold", 15f * scale, FontStyle.Regular);
        _systemLabelFont = CreateFont("Segoe UI", 13f * scale, FontStyle.Regular);
        _systemDriveFont = CreateFont("Segoe UI Semibold", 12f * scale, FontStyle.Regular);
    }

    private static Font CreateFont(string family, float pixelSize, FontStyle style)
    {
        return new Font(family, Math.Max(6f, pixelSize), style, GraphicsUnit.Pixel);
    }

    private void EnsureBackground()
    {
        int width = ClientSize.Width;
        int height = ClientSize.Height;

        if (_background is not null && _background.Width == width && _background.Height == height)
        {
            return;
        }

        _background?.Dispose();
        _background = null;

        var bitmap = new Bitmap(width, height);

        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            var bounds = new Rectangle(0, 0, width, height);
            bool drawn = _settings.BackgroundMode switch
            {
                BackgroundMode.WindowsWallpaper => DrawWindowsWallpaper(g, bounds),
                BackgroundMode.Image => DrawCustomImage(g, bounds),
                _ => false
            };

            if (!drawn)
            {
                DrawGradientBackground(g, bounds);
            }
        }

        _background = bitmap;
    }

    private void DrawGradientBackground(Graphics g, Rectangle bounds)
    {
        using (var baseBrush = new LinearGradientBrush(
                   bounds,
                   Color.FromArgb(4, 8, 18),
                   Color.FromArgb(10, 19, 37),
                   90f))
        {
            g.FillRectangle(baseBrush, bounds);
        }

        // Halo suave atrás do relógio.
        float width = bounds.Width;
        float height = bounds.Height;
        float haloX = width * 0.5f - height * 0.52f;
        float haloY = height * 0.02f;
        float haloSize = height * 1.04f;

        using (var glowPath = new GraphicsPath())
        {
            glowPath.AddEllipse(haloX, haloY, haloSize, haloSize);

            using var glowBrush = new PathGradientBrush(glowPath)
            {
                CenterColor = Color.FromArgb(30, 14, 116, 214),
                SurroundColors = Enumerable.Repeat(Color.Transparent, glowPath.PointCount).ToArray()
            };

            g.FillPath(glowBrush, glowPath);
        }

        // Vinheta nas bordas, para dar profundidade.
        using (var vignettePath = new GraphicsPath())
        {
            vignettePath.AddRectangle(new RectangleF(-width * 0.1f, -height * 0.1f, width * 1.2f, height * 1.2f));

            using var vignette = new PathGradientBrush(vignettePath)
            {
                CenterPoint = new PointF(width * 0.5f, height * 0.42f),
                CenterColor = Color.Transparent,
                SurroundColors = Enumerable.Repeat(Color.FromArgb(120, 0, 2, 8), vignettePath.PointCount).ToArray()
            };

            g.FillRectangle(vignette, bounds);
        }
    }

    private bool DrawWindowsWallpaper(Graphics g, Rectangle bounds)
    {
        if (!_wallpaperLoaded)
        {
            // Não faz chamadas COM dentro do WM_PAINT; agenda a leitura e usa o gradiente.
            _wallpaperLoaded = true;

            try
            {
                BeginInvoke(new Action(() =>
                {
                    LoadWallpaperInfo();
                    _background?.Dispose();
                    _background = null;
                    Invalidate();
                }));
            }
            catch (Exception)
            {
                // A janela está sendo encerrada.
            }

            return false;
        }

        string? path = _wallpaperPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            using FileStream stream = File.OpenRead(path);
            using Image image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: false);

            g.Clear(Color.Black);

            if (_wallpaperTile)
            {
                DrawTiledWallpaper(g, image, bounds);
            }
            else
            {
                switch (_wallpaperStyle)
                {
                    case 2:
                        g.DrawImage(image, bounds);
                        break;
                    case 6:
                        DrawContained(g, image, bounds);
                        break;
                    case 22:
                        DrawSpannedWallpaper(g, image, bounds);
                        break;
                    case 10:
                        DrawCover(g, image, bounds);
                        break;
                    default:
                        DrawCentered(g, image, bounds);
                        break;
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("Desenhar papel de parede", ex);
            return false;
        }
    }

    private bool DrawCustomImage(Graphics g, Rectangle bounds)
    {
        string? path = _settings.BackgroundPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        try
        {
            using FileStream stream = File.OpenRead(path);
            using Image image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: false);

            g.Clear(Color.Black);
            DrawCover(g, image, bounds);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("Desenhar imagem de fundo", ex);
            return false;
        }
    }

    private static void DrawCover(Graphics g, Image image, Rectangle bounds)
    {
        float scale = Math.Max(
            bounds.Width / (float)Math.Max(1, image.Width),
            bounds.Height / (float)Math.Max(1, image.Height));
        float width = image.Width * scale;
        float height = image.Height * scale;

        g.DrawImage(
            image,
            new RectangleF(
                bounds.X + (bounds.Width - width) * 0.5f,
                bounds.Y + (bounds.Height - height) * 0.5f,
                width,
                height));
    }

    private static void DrawContained(Graphics g, Image image, Rectangle bounds)
    {
        float scale = Math.Min(
            bounds.Width / (float)Math.Max(1, image.Width),
            bounds.Height / (float)Math.Max(1, image.Height));
        float width = image.Width * scale;
        float height = image.Height * scale;

        g.DrawImage(
            image,
            new RectangleF(
                bounds.X + (bounds.Width - width) * 0.5f,
                bounds.Y + (bounds.Height - height) * 0.5f,
                width,
                height));
    }

    private static void DrawCentered(Graphics g, Image image, Rectangle bounds)
    {
        g.DrawImage(
            image,
            new RectangleF(
                bounds.X + (bounds.Width - image.Width) * 0.5f,
                bounds.Y + (bounds.Height - image.Height) * 0.5f,
                image.Width,
                image.Height));
    }

    private static void DrawTiledWallpaper(Graphics g, Image image, Rectangle bounds)
    {
        for (int y = bounds.Top; y < bounds.Bottom; y += Math.Max(1, image.Height))
        {
            for (int x = bounds.Left; x < bounds.Right; x += Math.Max(1, image.Width))
            {
                g.DrawImageUnscaled(image, x, y);
            }
        }
    }

    private static void DrawSpannedWallpaper(Graphics g, Image image, Rectangle bounds)
    {
        Rectangle virtualScreen = SystemInformation.VirtualScreen;
        float scale = Math.Max(
            virtualScreen.Width / (float)Math.Max(1, image.Width),
            virtualScreen.Height / (float)Math.Max(1, image.Height));
        float width = image.Width * scale;
        float height = image.Height * scale;
        float virtualX = virtualScreen.Left + (virtualScreen.Width - width) * 0.5f;
        float virtualY = virtualScreen.Top + (virtualScreen.Height - height) * 0.5f;

        g.DrawImage(
            image,
            new RectangleF(
                virtualX - bounds.Left,
                virtualY - bounds.Top,
                width,
                height));
    }

    private void DrawBackdropScrim(Graphics g)
    {
        int width = ClientSize.Width;
        int height = ClientSize.Height;
        var bounds = new Rectangle(0, 0, width, height);

        using (var tint = new LinearGradientBrush(
                   bounds,
                   Color.FromArgb(132, 3, 7, 18),
                   Color.FromArgb(88, 3, 7, 18),
                   90f))
        {
            g.FillRectangle(tint, bounds);
        }

        int bottomTop = (int)(height * 0.55f);
        using var bottom = new LinearGradientBrush(
            new Rectangle(0, bottomTop, Math.Max(1, width), Math.Max(1, height - bottomTop)),
            Color.Transparent,
            Color.FromArgb(120, 0, 0, 0),
            90f);
        g.FillRectangle(bottom, 0, bottomTop, width, height - bottomTop);
    }

    private void EnsureVideo()
    {
        if (_settings.BackgroundMode != BackgroundMode.Video || _videoFailed || _video is not null)
        {
            return;
        }

        StartVideo();
    }

    private void StartVideo()
    {
        string? path = _settings.BackgroundPath;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            _videoFailed = true;
            AppLog.Error("Vídeo de fundo", new FileNotFoundException("Arquivo de vídeo não encontrado.", path));
            return;
        }

        string videoPath = path;

        int width = ClientSize.Width;
        int height = ClientSize.Height;

        if (width <= 0 || height <= 0)
        {
            return;
        }

        int generation = ++_videoGeneration;
        var video = new VideoBackground(
            videoPath,
            width,
            height,
            frame => OnVideoFrame(generation, frame),
            message => HandleVideoFailure(generation, message));

        _video = video;
        video.Start();

        _videoTimer = new Timer { Interval = 66 };
        _videoTimer.Tick += (_, _) =>
        {
            if (!IsDisposed && _videoFrame is not null && Visible)
            {
                Invalidate();
            }
        };
        _videoTimer.Start();

        _videoTimeout = new Timer { Interval = 12000 };
        _videoTimeout.Tick += (_, _) =>
        {
            _videoTimeout?.Stop();

            if (_videoFrame is null)
            {
                HandleVideoFailure(generation, "O vídeo não começou a ser reproduzido. Usando o fundo gradiente.");
            }
        };
        _videoTimeout.Start();
    }

    private void OnVideoFrame(int generation, Bitmap frame)
    {
        if (IsDisposed || generation != _videoGeneration)
        {
            frame.Dispose();
            return;
        }

        try
        {
            BeginInvoke(new Action(() => SetVideoFrame(generation, frame)));
        }
        catch (Exception)
        {
            frame.Dispose();
            _video?.FrameConsumed();
        }
    }

    private void SetVideoFrame(int generation, Bitmap frame)
    {
        if (IsDisposed ||
            generation != _videoGeneration ||
            _settings.BackgroundMode != BackgroundMode.Video ||
            _video is null)
        {
            frame.Dispose();
            return;
        }

        Bitmap? previous = _videoFrame;
        _videoFrame = frame;
        previous?.Dispose();

        _video.FrameConsumed();
        _videoTimeout?.Stop();

        if (Visible)
        {
            Invalidate();
        }
    }

    private void HandleVideoFailure(int generation, string message)
    {
        if (IsDisposed || generation != _videoGeneration)
        {
            return;
        }

        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(new Action<int, string>(HandleVideoFailure), generation, message);
            }
            catch
            {
                // A janela está sendo encerrada.
            }

            return;
        }

        if (_videoFailed || generation != _videoGeneration)
        {
            return;
        }

        _videoFailed = true;
        AppLog.Error("Vídeo de fundo", new InvalidOperationException(message));
        StopVideo();
        BackgroundFailed?.Invoke(this, message);
        Invalidate();
    }

    private void StopVideo()
    {
        _videoGeneration++;

        _videoTimer?.Stop();
        _videoTimer?.Dispose();
        _videoTimer = null;

        _videoTimeout?.Stop();
        _videoTimeout?.Dispose();
        _videoTimeout = null;

        _video?.Dispose();
        _video = null;

        _videoFrame?.Dispose();
        _videoFrame = null;
    }

    private void DrawClock(Graphics g)
    {
        if (_timeFont is null || _secondsFont is null || _greetingFont is null || _dateFont is null)
        {
            return;
        }

        float width = ClientSize.Width;
        float height = ClientSize.Height;
        float scale = _fontScale;
        float centerX = width * 0.5f;
        DateTime now = _model.Now;

        string timeText = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        string secondsText = now.Second.ToString("00", CultureInfo.InvariantCulture);

        SizeF timeSize = g.MeasureString(timeText, _timeFont, PointF.Empty, Typographic);
        SizeF secondsSize = g.MeasureString(secondsText, _secondsFont, PointF.Empty, Typographic);

        float gap = 10f * scale;
        float totalWidth = timeSize.Width + gap + secondsSize.Width;
        float startX = centerX - totalWidth * 0.5f;
        float timeTop = height * 0.255f;

        // Anéis decorativos discretos.
        float ringRadius = height * 0.30f;
        float ringCenterY = timeTop + timeSize.Height * 0.5f;

        using (var ringPen = new Pen(Color.FromArgb(16, 125, 211, 252), Math.Max(1f, 1.2f * scale)))
        {
            g.DrawEllipse(
                ringPen,
                centerX - ringRadius,
                ringCenterY - ringRadius,
                ringRadius * 2f,
                ringRadius * 2f);
        }

        using (var outerRingPen = new Pen(Color.FromArgb(9, 125, 211, 252), Math.Max(1f, scale)))
        {
            float outerRadius = ringRadius + 24f * scale;
            g.DrawEllipse(
                outerRingPen,
                centerX - outerRadius,
                ringCenterY - outerRadius,
                outerRadius * 2f,
                outerRadius * 2f);
        }

        string greeting = GetGreeting(now.Hour);
        SizeF greetingSize = g.MeasureString(greeting, _greetingFont, PointF.Empty, Typographic);
        float greetingY = timeTop - greetingSize.Height - 16f * scale;

        using (var greetingBrush = new SolidBrush(Color.FromArgb(235, AccentColor)))
        {
            g.DrawString(
                greeting,
                _greetingFont,
                greetingBrush,
                centerX - greetingSize.Width * 0.5f,
                greetingY,
                Typographic);
        }

        // Sombra sutil para dar relevo.
        using (var shadowBrush = new SolidBrush(Color.FromArgb(105, 0, 0, 0)))
        {
            g.DrawString(
                timeText,
                _timeFont,
                shadowBrush,
                startX,
                timeTop + 5f * scale,
                Typographic);
        }

        using (var timeBrush = new LinearGradientBrush(
                   new RectangleF(startX, timeTop, Math.Max(1f, timeSize.Width), Math.Max(1f, timeSize.Height)),
                   TextColor,
                   Color.FromArgb(170, 205, 235),
                   90f))
        {
            g.DrawString(timeText, _timeFont, timeBrush, startX, timeTop, Typographic);
        }

        using (var secondsBrush = new SolidBrush(Color.FromArgb(240, AccentColor)))
        {
            g.DrawString(
                secondsText,
                _secondsFont,
                secondsBrush,
                startX + timeSize.Width + gap,
                timeTop + timeSize.Height * 0.14f,
                Typographic);
        }

        string dateText = now.ToString("dddd, d 'de' MMMM 'de' yyyy", PtBr);
        if (dateText.Length > 0)
        {
            dateText = char.ToUpper(dateText[0], PtBr) + dateText[1..];
        }

        SizeF dateSize = g.MeasureString(dateText, _dateFont, PointF.Empty, Typographic);
        float dateY = timeTop + timeSize.Height + 8f * scale;

        using (var dateBrush = new SolidBrush(Color.FromArgb(225, MutedColor)))
        {
            g.DrawString(
                dateText,
                _dateFont,
                dateBrush,
                centerX - dateSize.Width * 0.5f,
                dateY,
                Typographic);
        }
    }

    private void DrawWeather(Graphics g)
    {
        WeatherInfo? weather = _model.Weather;

        if (weather is null ||
            _weatherTempFont is null ||
            _weatherCityFont is null ||
            _weatherSmallFont is null)
        {
            return;
        }

        float scale = _fontScale;
        float width = ClientSize.Width;
        float padding = 14f * scale;

        float cardWidth = 280f * scale;
        float cardHeight = 112f * scale;
        float cardX = width - cardWidth - 28f * scale;
        float cardY = 28f * scale;

        if (cardX < 20f * scale)
        {
            return;
        }

        var cardBounds = new RectangleF(cardX, cardY, cardWidth, cardHeight);

        using (GraphicsPath cardPath = CreateRoundedRectangle(cardBounds, 18f * scale))
        {
            using (var shadowBrush = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
            {
                using GraphicsPath shadowPath = CreateRoundedRectangle(
                    new RectangleF(cardX, cardY + 7f * scale, cardWidth, cardHeight),
                    18f * scale);
                g.FillPath(shadowBrush, shadowPath);
            }

            using (var cardBrush = new LinearGradientBrush(
                       cardBounds,
                       Color.FromArgb(232, 17, 30, 53),
                       Color.FromArgb(232, 9, 18, 34),
                       90f))
            {
                g.FillPath(cardBrush, cardPath);
            }

            using var borderPen = new Pen(
                Color.FromArgb(48, 148, 163, 184),
                Math.Max(1f, 1.1f * scale));
            g.DrawPath(borderPen, cardPath);
        }

        float iconSize = 52f * scale;
        var iconBounds = new RectangleF(
            cardX + padding,
            cardY + (cardHeight - iconSize) * 0.5f,
            iconSize,
            iconSize);

        DrawWeatherIcon(g, iconBounds, weather.Code, weather.IsDay);

        float textX = iconBounds.Right + 10f * scale;
        float textWidth = cardX + cardWidth - padding - textX;
        string temperature = $"{Math.Round(weather.Temperature, MidpointRounding.AwayFromZero):0}°";

        using (var tempBrush = new SolidBrush(TextColor))
        {
            g.DrawString(
                temperature,
                _weatherTempFont,
                tempBrush,
                textX,
                cardY + 10f * scale,
                Typographic);
        }

        using (var cityBrush = new SolidBrush(Color.FromArgb(220, 226, 232, 240)))
        {
            g.DrawString(
                string.IsNullOrWhiteSpace(weather.City) ? "Clima" : weather.City,
                _weatherCityFont,
                cityBrush,
                new RectangleF(textX, cardY + 54f * scale, Math.Max(1f, textWidth), 18f * scale),
                Ellipsis);
        }

        string minMax = $"mín {Math.Round(weather.Min):0}° · máx {Math.Round(weather.Max):0}°";

        using (var minMaxBrush = new SolidBrush(Color.FromArgb(190, 148, 163, 184)))
        {
            g.DrawString(
                minMax,
                _weatherSmallFont,
                minMaxBrush,
                new RectangleF(textX, cardY + 76f * scale, Math.Max(1f, textWidth), 16f * scale),
                Ellipsis);
        }
    }

    private void DrawSystemPanel(Graphics g)
    {
        if (_systemTitleFont is null || _systemLabelFont is null || _systemDriveFont is null ||
            _smallFont is null)
        {
            return;
        }

        // Painel abaixo do widget do clima, alinhado à mesma margem direita.
        float scale = _fontScale;
        float width = ClientSize.Width;
        float height = ClientSize.Height;

        float cardWidth = 340f * scale;
        float cardX = width - cardWidth - 28f * scale;
        float cardY = 154f * scale;
        float cardHeight = 250f * scale;

        if (cardX < 20f * scale || cardY + cardHeight > height * 0.76f)
        {
            return;
        }

        var bounds = new RectangleF(cardX, cardY, cardWidth, cardHeight);
        int driveCount = Math.Min(3, _model.Drives.Count);
        float rowHeight = 18f * scale;
        float neededHeight = 132f * scale + driveCount * 40f * scale;

        using (GraphicsPath path = CreateRoundedRectangle(bounds, 16f * scale))
        {
            using var brush = new LinearGradientBrush(
                bounds,
                Color.FromArgb(220, 17, 30, 53),
                Color.FromArgb(220, 9, 18, 34),
                90f);
            g.FillPath(brush, path);

            using var border = new Pen(Color.FromArgb(44, 148, 163, 184), Math.Max(1f, 1f * scale));
            g.DrawPath(border, path);
        }

        float x = cardX + 16f * scale;
        float y = cardY + 12f * scale;
        float textWidth = cardWidth - 32f * scale;
        Color white = Color.FromArgb(248, 250, 252);
        Color muted = Color.FromArgb(178, 190, 204);

        using (var titleBrush = new SolidBrush(white))
        {
            g.DrawString("SISTEMA", _systemTitleFont, titleBrush, x, y, Typographic);
        }

        y += 22f * scale;

        using (var labelBrush = new SolidBrush(muted))
        {
            g.DrawString("Computador", _smallFont, labelBrush, x, y, Typographic);
        }

        using (var whiteBrush = new SolidBrush(white))
        {
            g.DrawString(
                _model.ComputerName,
                _systemLabelFont,
                whiteBrush,
                new RectangleF(x + 90f * scale, y - 2f * scale, textWidth - 90f * scale, rowHeight),
                Ellipsis);
        }

        y += rowHeight;

        using (var labelBrush = new SolidBrush(muted))
        {
            g.DrawString("Ligado há", _smallFont, labelBrush, x, y, Typographic);
        }

        TimeSpan uptime = _model.Uptime;
        string uptimeText = uptime.TotalDays >= 1
            ? $"{(int)uptime.TotalDays}d {uptime.Hours:00}h {uptime.Minutes:00}m"
            : $"{uptime.Hours:00}h {uptime.Minutes:00}m {uptime.Seconds:00}s";

        using (var whiteBrush = new SolidBrush(white))
        {
            g.DrawString(uptimeText, _systemLabelFont, whiteBrush, x + 90f * scale, y - 2f * scale, Typographic);
        }

        y += rowHeight;

        NetworkIdentity network = _model.NetworkIdentity;

        using (var labelBrush = new SolidBrush(muted))
        {
            g.DrawString("Rede", _smallFont, labelBrush, x, y, Typographic);
            g.DrawString("IP interno", _smallFont, labelBrush, x, y + rowHeight, Typographic);
        }

        using (var whiteBrush = new SolidBrush(white))
        {
            g.DrawString(
                string.IsNullOrWhiteSpace(network.Name) ? "—" : network.Name,
                _systemLabelFont,
                whiteBrush,
                new RectangleF(x + 90f * scale, y - 2f * scale, textWidth - 90f * scale, rowHeight),
                Ellipsis);

            g.DrawString(
                string.IsNullOrWhiteSpace(network.Address) ? "—" : network.Address,
                _systemLabelFont,
                whiteBrush,
                x + 90f * scale,
                y + rowHeight - 2f * scale,
                Typographic);
        }

        y += rowHeight * 2f + 6f * scale;

        using (var linePen = new Pen(Color.FromArgb(40, 148, 163, 184), 1f))
        {
            g.DrawLine(linePen, x, y, cardX + cardWidth - 16f * scale, y);
        }

        y += 8f * scale;

        foreach (DriveUsage drive in _model.Drives.Take(3))
        {
            double usedGb = drive.UsedBytes / 1024d / 1024d / 1024d;
            double totalGb = drive.TotalBytes / 1024d / 1024d / 1024d;
            _model.DriveIo.TryGetValue(drive.Root.TrimEnd(':'), out DriveIoRate rate);

            string io = $"L {FormatRate(rate.ReadBytesPerSecond)}  ·  E {FormatRate(rate.WriteBytesPerSecond)}";

            using (var whiteBrush = new SolidBrush(white))
            {
                g.DrawString(
                    $"{drive.Label} ({drive.Root})  {Math.Round(drive.PercentUsed):0}%",
                    _systemDriveFont,
                    whiteBrush,
                    x,
                    y,
                    Typographic);

                g.DrawString(
                    $"{usedGb:0.0} / {totalGb:0.0} GB   {io}",
                    _smallFont,
                    new SolidBrush(muted),
                    x,
                    y + 15f * scale,
                    Typographic);
            }

            float barY = y + 31f * scale;
            var barBounds = new RectangleF(x, barY, textWidth, 5f * scale);

            using (var backBrush = new SolidBrush(Color.FromArgb(40, 148, 163, 184)))
            {
                g.FillRectangle(backBrush, barBounds);
            }

            Color driveColor = GetLoadColor((float)Math.Clamp(drive.PercentUsed, 0d, 100d));

            using (var fillBrush = new SolidBrush(Color.FromArgb(230, driveColor)))
            {
                g.FillRectangle(fillBrush, new RectangleF(x, barY, textWidth * (float)(drive.PercentUsed / 100d), 5f * scale));
            }

            y += 40f * scale;
        }
    }

    private static void DrawWeatherIcon(Graphics g, RectangleF bounds, int code, bool isDay)
    {
        float size = Math.Min(bounds.Width, bounds.Height);
        float cx = bounds.X + bounds.Width * 0.5f;
        float cy = bounds.Y + bounds.Height * 0.5f;
        float radius = size * 0.5f;
        float stroke = Math.Max(1.2f, size * 0.045f);

        Color sunColor = Color.FromArgb(251, 191, 36);
        Color cloudColor = Color.FromArgb(226, 232, 240);
        Color rainColor = Color.FromArgb(96, 165, 250);
        Color snowColor = Color.FromArgb(191, 219, 254);

        bool thunder = code is 95 or 96 or 99;
        bool snow = code is 71 or 73 or 75 or 77 or 85 or 86;
        bool rain = code is 51 or 53 or 55 or 56 or 57 or 61 or 63 or 65 or 66 or 67 or 80 or 81 or 82;
        bool fog = code is 45 or 48;

        if (code <= 1)
        {
            if (isDay)
            {
                DrawSun(g, cx, cy, radius, stroke, sunColor);
            }
            else
            {
                DrawMoon(g, cx, cy, radius, sunColor);
            }

            return;
        }

        if (code == 2)
        {
            DrawSun(g, cx - radius * 0.30f, cy - radius * 0.32f, radius * 0.62f, stroke, sunColor);
            DrawCloud(g, cx + radius * 0.18f, cy + radius * 0.16f, radius * 0.94f, cloudColor);
            return;
        }

        DrawCloud(g, cx, cy - radius * 0.10f, radius * 0.95f, cloudColor);

        if (thunder)
        {
            DrawLightning(g, cx, cy + radius * 0.60f, radius * 0.55f, sunColor);
        }
        else if (snow)
        {
            DrawSnow(g, cx, cy + radius * 0.62f, radius * 0.52f, snowColor, stroke);
        }
        else if (rain)
        {
            DrawRain(g, cx, cy + radius * 0.60f, radius * 0.55f, rainColor, stroke);
        }
        else if (fog)
        {
            DrawFog(g, cx, cy + radius * 0.52f, radius * 0.72f, cloudColor, stroke);
        }
    }

    private static void DrawSun(Graphics g, float cx, float cy, float radius, float stroke, Color color)
    {
        using (var pen = new Pen(color, stroke))
        {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;

            for (int i = 0; i < 8; i++)
            {
                double angle = i * Math.PI / 4d;
                float inner = radius * 0.58f;
                float outer = radius * 0.88f;
                g.DrawLine(
                    pen,
                    cx + (float)Math.Cos(angle) * inner,
                    cy + (float)Math.Sin(angle) * inner,
                    cx + (float)Math.Cos(angle) * outer,
                    cy + (float)Math.Sin(angle) * outer);
            }
        }

        using var brush = new SolidBrush(color);
        float dot = radius * 0.30f;
        g.FillEllipse(brush, cx - dot, cy - dot, dot * 2f, dot * 2f);
    }

    private static void DrawMoon(Graphics g, float cx, float cy, float radius, Color color)
    {
        float dot = radius * 0.62f;

        using var region = new Region(new RectangleF(cx - dot, cy - dot, dot * 2f, dot * 2f));
        region.Exclude(new RectangleF(cx - dot + dot * 0.82f, cy - dot - dot * 0.30f, dot * 2f, dot * 2f));

        using var brush = new SolidBrush(color);
        g.FillRegion(brush, region);
    }

    private static void DrawCloud(Graphics g, float cx, float cy, float radius, Color color)
    {
        using var path = new GraphicsPath();
        path.AddEllipse(cx - radius * 0.92f, cy - radius * 0.34f, radius * 1.02f, radius * 1.02f);
        path.AddEllipse(cx - radius * 0.40f, cy - radius * 0.82f, radius * 1.32f, radius * 1.32f);
        path.AddEllipse(cx + radius * 0.18f, cy - radius * 0.30f, radius * 1.00f, radius * 1.00f);
        path.AddRectangle(new RectangleF(cx - radius * 0.92f, cy + radius * 0.05f, radius * 2.10f, radius * 0.63f));

        using var brush = new SolidBrush(Color.FromArgb(238, color));
        g.FillPath(brush, path);
    }

    private static void DrawRain(Graphics g, float cx, float cy, float spread, Color color, float stroke)
    {
        using var pen = new Pen(color, stroke)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        for (int i = -1; i <= 1; i++)
        {
            float x = cx + i * spread;
            g.DrawLine(pen, x, cy, x - spread * 0.22f, cy + spread * 0.52f);
        }
    }

    private static void DrawSnow(Graphics g, float cx, float cy, float spread, Color color, float stroke)
    {
        using var pen = new Pen(color, stroke)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        for (int i = -1; i <= 1; i++)
        {
            float x = cx + i * spread;
            float y = cy + (i == 0 ? 0f : spread * 0.20f);
            float r = spread * 0.16f;

            g.DrawLine(pen, x - r, y, x + r, y);
            g.DrawLine(pen, x, y - r, x, y + r);
        }
    }

    private static void DrawFog(Graphics g, float cx, float cy, float spread, Color color, float stroke)
    {
        using var pen = new Pen(Color.FromArgb(190, color), stroke)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        for (int i = 0; i < 3; i++)
        {
            float y = cy + i * spread * 0.26f;
            float inset = i == 1 ? spread * 0.18f : 0f;
            g.DrawLine(pen, cx - spread + inset, y, cx + spread - inset, y);
        }
    }

    private static void DrawLightning(Graphics g, float cx, float cy, float size, Color color)
    {
        PointF[] points =
        {
            new(cx + size * 0.10f, cy - size * 0.70f),
            new(cx - size * 0.42f, cy + size * 0.12f),
            new(cx - size * 0.02f, cy + size * 0.12f),
            new(cx - size * 0.22f, cy + size * 0.85f),
            new(cx + size * 0.48f, cy - size * 0.08f),
            new(cx + size * 0.08f, cy - size * 0.08f)
        };

        using var brush = new SolidBrush(color);
        g.FillPolygon(brush, points);
    }

    private void DrawMetricsCard(Graphics g)
    {
        if (_cardLabelFont is null || _valueFont is null || _valueUnitFont is null ||
            _smallFont is null || _fontScale <= 0f)
        {
            return;
        }

        float width = ClientSize.Width;
        float height = ClientSize.Height;
        float scale = _fontScale;

        float cardWidth = Math.Min(width * 0.88f, 1560f * scale);
        cardWidth = Math.Max(cardWidth, 640f * scale);
        cardWidth = Math.Min(cardWidth, width - 32f * scale);

        float cardHeight = Math.Max(146f * scale, 208f * scale);
        float cardX = (width - cardWidth) * 0.5f;
        float cardY = height * 0.93f - cardHeight;

        float radius = 20f * scale;
        var cardBounds = new RectangleF(cardX, cardY, cardWidth, cardHeight);

        using (GraphicsPath cardPath = CreateRoundedRectangle(cardBounds, radius))
        {
            using (GraphicsPath shadowPath = CreateRoundedRectangle(
                       new RectangleF(cardX, cardY + 9f * scale, cardWidth, cardHeight),
                       radius))
            {
                using var shadowBrush = new SolidBrush(Color.FromArgb(80, 0, 0, 0));
                g.FillPath(shadowBrush, shadowPath);
            }

            using (var cardBrush = new LinearGradientBrush(
                       cardBounds,
                       Color.FromArgb(242, 17, 30, 53),
                       Color.FromArgb(242, 9, 18, 34),
                       90f))
            {
                g.FillPath(cardBrush, cardPath);
            }

            using var borderPen = new Pen(
                Color.FromArgb(52, 148, 163, 184),
                Math.Max(1f, 1.2f * scale));
            g.DrawPath(borderPen, cardPath);
        }

        float padding = cardHeight * 0.14f;
        float sectionGap = 18f * scale;
        float sectionWidth = (cardWidth - padding * 2f - sectionGap * 3f) / 4f;
        float contentTop = cardY + padding * 0.72f;
        float contentHeight = cardHeight - padding * 1.44f;

        Color cpuColor = GetLoadColor(Math.Clamp(_model.CurrentCpu, 0f, 100f));
        Color ramColor = GetLoadColor(Math.Clamp(_model.CurrentRam, 0f, 100f));
        Color gpuColor = GetLoadColor(Math.Clamp(_model.CurrentGpu, 0f, 100f));
        Color networkColor = AccentColor;

        string ramDetail = string.Format(
            PtBr,
            "{0:0.0} de {1:0.0} GB",
            _model.Memory.UsedBytes / 1024d / 1024d / 1024d,
            _model.Memory.TotalBytes / 1024d / 1024d / 1024d);

        double networkMax = GetNetworkGraphMax();

        for (int i = 0; i < 4; i++)
        {
            float sectionX = cardX + padding + sectionWidth * i + sectionGap * i;
            var bounds = new RectangleF(sectionX, contentTop, sectionWidth, contentHeight);

            if (i > 0)
            {
                float separatorX = sectionX - sectionGap * 0.5f;

                using var separatorPen = new Pen(Color.FromArgb(28, 148, 163, 184), Math.Max(1f, scale));
                g.DrawLine(
                    separatorPen,
                    separatorX,
                    cardY + padding,
                    separatorX,
                    cardY + cardHeight - padding);
            }

            switch (i)
            {
                case 0:
                    DrawMetricSection(
                        g,
                        bounds,
                        "PROCESSADOR",
                        Math.Round(_model.CurrentCpu, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture),
                        "%",
                        $"{Environment.ProcessorCount} núcleos",
                        cpuColor,
                        _model.CpuHistory.Count,
                        index => _model.CpuHistory[index],
                        100d);
                    break;

                case 1:
                    DrawMetricSection(
                        g,
                        bounds,
                        "MEMÓRIA RAM",
                        Math.Round(_model.CurrentRam, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture),
                        "%",
                        ramDetail,
                        ramColor,
                        _model.RamHistory.Count,
                        index => _model.RamHistory[index],
                        100d);
                    break;

                case 2:
                    DrawMetricSection(
                        g,
                        bounds,
                        "GPU",
                        Math.Round(_model.CurrentGpu, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture),
                        "%",
                        "Uso total",
                        gpuColor,
                        _model.GpuHistory.Count,
                        index => _model.GpuHistory[index],
                        100d);
                    break;

                default:
                    DrawNetworkSection(g, bounds, networkMax);
                    break;
            }
        }
    }

    private void DrawNetworkSection(Graphics g, RectangleF bounds, double graphMax)
    {
        if (_cardLabelFont is null || _valueFont is null || _valueUnitFont is null || _smallFont is null)
        {
            return;
        }

        float scale = _fontScale;
        Color downloadColor = AccentColor;
        Color uploadColor = Color.FromArgb(244, 114, 182);

        using (var labelBrush = new SolidBrush(Color.FromArgb(190, 142, 163, 196)))
        {
            g.DrawString("REDE", _cardLabelFont, labelBrush, bounds.X, bounds.Top, Typographic);
        }

        (string download, string downloadUnit) = FormatRate(_model.Network.DownloadBytesPerSecond);
        (string upload, string uploadUnit) = FormatRate(_model.Network.UploadBytesPerSecond);

        float half = bounds.Width * 0.5f;

        using (var downBrush = new SolidBrush(downloadColor))
        {
            g.DrawString($"↓ {download}", _valueFont, downBrush, bounds.X, bounds.Top + bounds.Height * 0.18f, Typographic);
            g.DrawString(downloadUnit, _valueUnitFont, downBrush, bounds.X + half * 0.62f, bounds.Top + bounds.Height * 0.36f, Typographic);
        }

        using (var upBrush = new SolidBrush(uploadColor))
        {
            g.DrawString($"↑ {upload}", _valueFont, upBrush, bounds.X + half, bounds.Top + bounds.Height * 0.18f, Typographic);
            g.DrawString(uploadUnit, _valueUnitFont, upBrush, bounds.X + half + half * 0.62f, bounds.Top + bounds.Height * 0.36f, Typographic);
        }

        string detail = $"Total {FormatRate(_model.CurrentNetwork).Value} {FormatRate(_model.CurrentNetwork).Unit}";

        using (var detailBrush = new SolidBrush(Color.FromArgb(190, 100, 116, 139)))
        {
            g.DrawString(detail, _smallFont, detailBrush, bounds.X, bounds.Top + bounds.Height * 0.55f, Typographic);
        }

        var graphBounds = new RectangleF(
            bounds.X,
            bounds.Top + bounds.Height * 0.68f,
            Math.Max(1f, bounds.Width),
            Math.Max(6f, bounds.Height * 0.27f));

        DrawSparkline(g, graphBounds, _model.DownloadHistory.Count, index => _model.DownloadHistory[index], graphMax, downloadColor);
        DrawSparkline(g, graphBounds, _model.UploadHistory.Count, index => _model.UploadHistory[index], graphMax, uploadColor);
    }

    private void DrawMetricSection(
        Graphics g,
        RectangleF bounds,
        string label,
        string value,
        string unit,
        string detail,
        Color color,
        int historyCount,
        Func<int, double> historyValue,
        double historyMax)
    {
        if (_cardLabelFont is null || _valueFont is null || _valueUnitFont is null || _smallFont is null)
        {
            return;
        }

        float scale = _fontScale;

        using (var labelBrush = new SolidBrush(Color.FromArgb(190, 142, 163, 196)))
        {
            g.DrawString(label, _cardLabelFont, labelBrush, bounds.X, bounds.Top, Typographic);
        }

        float valueY = bounds.Top + bounds.Height * 0.18f;

        using (var valueBrush = new SolidBrush(color))
        {
            SizeF valueSize = g.MeasureString(value, _valueFont, PointF.Empty, Typographic);
            g.DrawString(value, _valueFont, valueBrush, bounds.X, valueY, Typographic);
            g.DrawString(
                unit,
                _valueUnitFont,
                valueBrush,
                bounds.X + valueSize.Width - 2f * scale,
                valueY + valueSize.Height * 0.44f,
                Typographic);
        }

        using (var detailBrush = new SolidBrush(Color.FromArgb(190, 100, 116, 139)))
        {
            g.DrawString(
                detail,
                _smallFont,
                detailBrush,
                bounds.X,
                bounds.Top + bounds.Height * 0.61f,
                Typographic);
        }

        var graphBounds = new RectangleF(
            bounds.X,
            bounds.Top + bounds.Height * 0.73f,
            Math.Max(1f, bounds.Width),
            Math.Max(6f, bounds.Height * 0.22f));

        DrawSparkline(g, graphBounds, historyCount, historyValue, historyMax, color);
    }

    private void DrawSparkline(
        Graphics g,
        RectangleF bounds,
        int count,
        Func<int, double> valueAt,
        double maxValue,
        Color color)
    {
        float scale = _fontScale;

        using (var gridPen = new Pen(Color.FromArgb(16, 148, 163, 184), 1f))
        {
            float middle = bounds.Top + bounds.Height * 0.5f;
            g.DrawLine(gridPen, bounds.Left, middle, bounds.Right, middle);
        }

        using (var baselinePen = new Pen(Color.FromArgb(38, 148, 163, 184), 1f))
        {
            g.DrawLine(baselinePen, bounds.Left, bounds.Bottom, bounds.Right, bounds.Bottom);
        }

        if (count <= 0)
        {
            return;
        }

        double safeMax = Math.Max(1e-6d, maxValue);
        var points = new List<PointF>(count);

        for (int i = 0; i < count; i++)
        {
            float x = bounds.Left + bounds.Width * i / (ClockModel.HistorySize - 1);
            double normalized = Math.Clamp(valueAt(i) / safeMax, 0d, 1d);
            float y = bounds.Bottom - (float)(bounds.Height * normalized);
            points.Add(new PointF(x, y));
        }

        GraphicsState state = g.Save();
        g.SetClip(bounds, CombineMode.Intersect);

        try
        {
            if (points.Count >= 2)
            {
                using var linePath = new GraphicsPath();
                if (points.Count >= 3)
                {
                    linePath.AddCurve(points.ToArray(), 0.25f);
                }
                else
                {
                    linePath.AddLines(points.ToArray());
                }

                using (var fillPath = (GraphicsPath)linePath.Clone())
                {
                    fillPath.AddLine(points[^1].X, bounds.Bottom, points[0].X, bounds.Bottom);
                    fillPath.CloseFigure();

                    using var fillBrush = new LinearGradientBrush(
                        bounds,
                        Color.FromArgb(80, color),
                        Color.FromArgb(0, color),
                        90f);
                    g.FillPath(fillBrush, fillPath);
                }

                using var linePen = new Pen(color, Math.Max(1.4f, 1.9f * scale))
                {
                    LineJoin = LineJoin.Round,
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };
                g.DrawPath(linePen, linePath);
            }

            PointF last = points[^1];

            using (var dotBrush = new SolidBrush(color))
            {
                float dotRadius = Math.Max(1.8f, 2.6f * scale);
                g.FillEllipse(
                    dotBrush,
                    last.X - dotRadius,
                    last.Y - dotRadius,
                    dotRadius * 2f,
                    dotRadius * 2f);
            }
        }
        finally
        {
            g.Restore(state);
        }
    }

    private double GetNetworkGraphMax()
    {
        double peak = 0d;

        foreach (double value in _model.NetworkHistory)
        {
            if (value > peak)
            {
                peak = value;
            }
        }

        return NiceCeiling(Math.Max(peak, 32d * 1024d));
    }

    private static double NiceCeiling(double value)
    {
        if (value <= 0d)
        {
            return 1d;
        }

        double exponent = Math.Pow(10d, Math.Floor(Math.Log10(value)));
        double fraction = value / exponent;

        double nice = fraction <= 1d ? 1d
            : fraction <= 2d ? 2d
            : fraction <= 5d ? 5d
            : 10d;

        return nice * exponent;
    }

    private static (string Value, string Unit) FormatRate(double bytesPerSecond)
    {
        double value = Math.Max(0d, bytesPerSecond);

        if (value >= 1024d * 1024d)
        {
            double megabytes = value / (1024d * 1024d);
            return (megabytes.ToString(megabytes >= 10d ? "0" : "0.0", PtBr), "MB/s");
        }

        if (value >= 1024d)
        {
            return (Math.Round(value / 1024d).ToString("0", PtBr), "KB/s");
        }

        return (Math.Round(value).ToString("0", PtBr), "B/s");
    }

    private static Color GetLoadColor(float usage)
    {
        if (usage >= 85f)
        {
            return Color.FromArgb(248, 113, 113);
        }

        if (usage >= 60f)
        {
            return Color.FromArgb(251, 191, 36);
        }

        return Color.FromArgb(52, 211, 153);
    }

    private static string GetGreeting(int hour)
    {
        return hour switch
        {
            < 6 => "BOA MADRUGADA",
            < 12 => "BOM DIA",
            < 18 => "BOA TARDE",
            _ => "BOA NOITE"
        };
    }

    private static GraphicsPath CreateRoundedRectangle(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();

        if (radius <= 0f)
        {
            path.AddRectangle(rect);
            return path;
        }

        float diameter = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));

        path.AddArc(rect.X, rect.Y, diameter, diameter, 180f, 90f);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270f, 90f);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0f, 90f);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90f, 90f);
        path.CloseFigure();

        return path;
    }

    private void DisposeFonts()
    {
        _timeFont?.Dispose();
        _secondsFont?.Dispose();
        _greetingFont?.Dispose();
        _dateFont?.Dispose();
        _cardLabelFont?.Dispose();
        _valueFont?.Dispose();
        _valueUnitFont?.Dispose();
        _smallFont?.Dispose();
        _weatherTempFont?.Dispose();
        _weatherCityFont?.Dispose();
        _weatherSmallFont?.Dispose();
        _systemTitleFont?.Dispose();
        _systemLabelFont?.Dispose();
        _systemDriveFont?.Dispose();

        _timeFont = null;
        _secondsFont = null;
        _greetingFont = null;
        _dateFont = null;
        _cardLabelFont = null;
        _valueFont = null;
        _valueUnitFont = null;
        _smallFont = null;
        _weatherTempFont = null;
        _weatherCityFont = null;
        _weatherSmallFont = null;
        _systemTitleFont = null;
        _systemLabelFont = null;
        _systemDriveFont = null;

        _fontScale = -1f;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_resourcesDisposed)
        {
            _resourcesDisposed = true;

            _model.Updated -= OnModelUpdated;
            StopVideo();
            StopAttachRetry();

            _background?.Dispose();
            _background = null;

            DisposeFonts();
        }

        base.Dispose(disposing);
    }
}
