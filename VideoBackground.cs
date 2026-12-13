using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Media = System.Windows.Media;
using MediaImaging = System.Windows.Media.Imaging;
using WpfThreading = System.Windows.Threading;

namespace RelogioDesktop;

/// <summary>
/// Reproduz um arquivo de vídeo em um thread STA com WPF e entrega quadros
/// prontos (já convertidos para GDI+) para o relógio desenhar como fundo.
/// </summary>
internal sealed class VideoBackground : IDisposable
{
    private const int TargetFps = 15;
    private const int MaxFrameWidth = 960;
    private const int MaxFrameHeight = 540;

    private readonly string _path;
    private readonly int _frameWidth;
    private readonly int _frameHeight;
    private readonly Action<System.Drawing.Bitmap> _onFrame;
    private readonly Action<string> _onError;

    private Thread? _thread;
    private WpfThreading.Dispatcher? _dispatcher;
    private Media.MediaPlayer? _player;
    private WpfThreading.DispatcherTimer? _renderTimer;
    private Media.DrawingVisual? _visual;
    private MediaImaging.RenderTargetBitmap? _target;
    private byte[]? _pixels;
    private int _pendingFrame;
    private int _errorReported;
    private volatile bool _disposed;

    public VideoBackground(
        string path,
        int targetWidth,
        int targetHeight,
        Action<System.Drawing.Bitmap> onFrame,
        Action<string> onError)
    {
        _path = path;
        _onFrame = onFrame;
        _onError = onError;

        // Limita a resolução do vídeo para manter o custo baixo em telas grandes.
        float scale = Math.Min(
            1f,
            Math.Min(
                MaxFrameWidth / (float)Math.Max(1, targetWidth),
                MaxFrameHeight / (float)Math.Max(1, targetHeight)));

        _frameWidth = Math.Max(2, (int)Math.Round(targetWidth * scale));
        _frameHeight = Math.Max(2, (int)Math.Round(targetHeight * scale));
    }

    public void Start()
    {
        if (_disposed || _thread is not null)
        {
            return;
        }

        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "Relógio - vídeo de fundo"
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    /// <summary>
    /// Avisa o renderizador que o quadro entregue já foi consumido pela interface.
    /// Enquanto isso não acontece, novos quadros são pulados para evitar acúmulo.
    /// </summary>
    public void FrameConsumed()
    {
        Interlocked.Exchange(ref _pendingFrame, 0);
    }

    private void Run()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _dispatcher = WpfThreading.Dispatcher.CurrentDispatcher;

            if (_disposed)
            {
                _dispatcher.BeginInvokeShutdown(WpfThreading.DispatcherPriority.Background);
            }

            _player = new Media.MediaPlayer
            {
                Volume = 0,
                ScrubbingEnabled = false
            };

            _player.MediaOpened += OnMediaOpened;
            _player.MediaEnded += OnMediaEnded;
            _player.MediaFailed += OnMediaFailed;
            _player.Open(new Uri(_path, UriKind.Absolute));

            WpfThreading.Dispatcher.Run();
        }
        catch (Exception ex)
        {
            ReportError($"Não foi possível abrir o vídeo: {ex.Message}");
        }
    }

    private void OnMediaOpened(object? sender, EventArgs e)
    {
        if (_disposed || _player is null)
        {
            return;
        }

        try
        {
            _player.Play();

            _visual = new Media.DrawingVisual();
            _target = new MediaImaging.RenderTargetBitmap(
                _frameWidth,
                _frameHeight,
                96d,
                96d,
                Media.PixelFormats.Pbgra32);
            _pixels = new byte[_frameWidth * _frameHeight * 4];

            _renderTimer = new WpfThreading.DispatcherTimer(WpfThreading.DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(1000d / TargetFps)
            };
            _renderTimer.Tick += (_, _) => RenderFrame();
            _renderTimer.Start();

            RenderFrame();
        }
        catch (Exception ex)
        {
            ReportError($"Não foi possível preparar o vídeo: {ex.Message}");
        }
    }

    private void OnMediaEnded(object? sender, EventArgs e)
    {
        if (_disposed || _player is null)
        {
            return;
        }

        try
        {
            _player.Position = TimeSpan.Zero;
            _player.Play();
        }
        catch (Exception ex)
        {
            ReportError($"Não foi possível repetir o vídeo: {ex.Message}");
        }
    }

    private void OnMediaFailed(object? sender, Media.ExceptionEventArgs e)
    {
        ReportError($"Falha ao reproduzir o vídeo: {e.ErrorException?.Message ?? "formato não suportado"}");
    }

    private void RenderFrame()
    {
        if (_disposed || _player is null || _visual is null || _target is null || _pixels is null)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _pendingFrame, 1, 0) != 0)
        {
            return;
        }

        try
        {
            int videoWidth = _player.NaturalVideoWidth;
            int videoHeight = _player.NaturalVideoHeight;

            if (videoWidth <= 0 || videoHeight <= 0)
            {
                Interlocked.Exchange(ref _pendingFrame, 0);
                return;
            }

            double scale = Math.Max(
                _frameWidth / (double)videoWidth,
                _frameHeight / (double)videoHeight);
            double drawWidth = videoWidth * scale;
            double drawHeight = videoHeight * scale;
            double drawX = (_frameWidth - drawWidth) * 0.5d;
            double drawY = (_frameHeight - drawHeight) * 0.5d;

            using (Media.DrawingContext context = _visual.RenderOpen())
            {
                context.DrawVideo(_player, new System.Windows.Rect(drawX, drawY, drawWidth, drawHeight));
            }

            _target.Render(_visual);
            _target.CopyPixels(_pixels, _frameWidth * 4, 0);

            System.Drawing.Bitmap bitmap = CreateBitmap();
            _onFrame(bitmap);
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _pendingFrame, 0);
            ReportError($"Falha ao renderizar o vídeo: {ex.Message}");
        }
    }

    private System.Drawing.Bitmap CreateBitmap()
    {
        var bitmap = new System.Drawing.Bitmap(
            _frameWidth,
            _frameHeight,
            System.Drawing.Imaging.PixelFormat.Format32bppPArgb);

        System.Drawing.Imaging.BitmapData data = bitmap.LockBits(
            new System.Drawing.Rectangle(0, 0, _frameWidth, _frameHeight),
            ImageLockMode.WriteOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppPArgb);

        try
        {
            int sourceStride = _frameWidth * 4;

            for (int y = 0; y < _frameHeight; y++)
            {
                Marshal.Copy(
                    _pixels!,
                    y * sourceStride,
                    IntPtr.Add(data.Scan0, y * data.Stride),
                    sourceStride);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return bitmap;
    }

    private void ReportError(string message)
    {
        if (Interlocked.Exchange(ref _errorReported, 1) != 0)
        {
            return;
        }

        try
        {
            _onError(message);
        }
        catch
        {
            // O erro nunca deve derrubar o aplicativo.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            WpfThreading.Dispatcher? dispatcher = _dispatcher;
            if (dispatcher is not null && !dispatcher.HasShutdownStarted)
            {
                dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        _renderTimer?.Stop();
                        _renderTimer = null;
                        _player?.Stop();
                        _player?.Close();
                    }
                    catch
                    {
                        // Ignora falhas ao encerrar o player.
                    }

                    try
                    {
                        dispatcher.BeginInvokeShutdown(WpfThreading.DispatcherPriority.Background);
                    }
                    catch
                    {
                        // O dispatcher já pode estar encerrando.
                    }
                }));
            }
        }
        catch
        {
            // O dispatcher pode já ter sido encerrado.
        }

        try
        {
            if (_thread is { IsAlive: true } && Thread.CurrentThread != _thread)
            {
                _thread.Join(2000);
            }
        }
        catch
        {
            // Ignora falhas ao aguardar o thread de vídeo.
        }
    }
}
