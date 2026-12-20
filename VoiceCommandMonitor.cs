using System.Speech.Recognition;
using Timer = System.Windows.Forms.Timer;

namespace RelogioDesktop;

internal sealed class VoiceCommandMonitor : IDisposable
{
    private readonly AppSettings _settings;
    private readonly Control _dispatcher;
    private readonly AiResponder _ai;
    private readonly HourlySpeaker _speaker;
    private readonly Timer _restartTimer;
    private SpeechRecognitionEngine? _engine;
    private bool _enabled;
    private bool _disposed;
    private bool _starting;
    private bool _listening;

    public VoiceCommandMonitor(AppSettings settings, Control dispatcher, HourlySpeaker speaker)
    {
        _settings = settings;
        _dispatcher = dispatcher;
        _speaker = speaker;
        _ai = new AiResponder(settings);

        _restartTimer = new Timer { Interval = 5000 };
        _restartTimer.Tick += (_, _) => EnsureStarted();
    }

    public event Action<string>? StatusChanged;

    public bool IsSupported
    {
        get
        {
            try
            {
                return SpeechRecognitionEngine.InstalledRecognizers().Count > 0;
            }
            catch
            {
                return false;
            }
        }
    }

    public void ApplySettings()
    {
        if (_disposed)
        {
            return;
        }

        _enabled = _settings.VoiceCommandsEnabled;
        if (!_enabled)
        {
            StopInternal("Monitor de voz desativado.");
            return;
        }

        EnsureStarted();
        _restartTimer.Start();
    }

    private void EnsureStarted()
    {
        if (_disposed || !_enabled || _starting || _listening)
        {
            return;
        }

        if (!IsSupported)
        {
            Report("Reconhecimento de voz indisponível (nenhum recognizer instalado no Windows).");
            _restartTimer.Stop();
            return;
        }

        _starting = true;
        try
        {
            StopEngineOnly();

            RecognizerInfo? recognizer = SelectRecognizer();
            if (recognizer is null)
            {
                Report("Nenhum reconhecedor de voz compatível foi encontrado.");
                _restartTimer.Stop();
                return;
            }

            var engine = new SpeechRecognitionEngine(recognizer);
            engine.SpeechRecognized += OnSpeechRecognized;
            engine.SpeechRecognitionRejected += (_, _) => { /* ignora ruído */ };
            engine.RecognizeCompleted += OnRecognizeCompleted;

            Choices commands = new Choices(
                "abrir bloco de notas",
                "abrir notepad",
                "abrir google chrome",
                "abrir chrome",
                "abrir microsoft edge",
                "abrir edge",
                "que horas são",
                "que horas sao",
                "hora atual");

            var gb = new GrammarBuilder(commands) { Culture = recognizer.Culture };

            // Gramática livre (dictation) para perguntas. Se falhar, seguimos só com comandos.
            try
            {
                var dictation = new DictationGrammar();
                engine.LoadGrammar(dictation);
            }
            catch (Exception ex)
            {
                AppLog.Error("Carregar ditado para monitor de voz", ex);
            }

            engine.LoadGrammar(new Grammar(gb));

            try
            {
                engine.SetInputToDefaultAudioDevice();
                engine.RecognizeAsync(RecognizeMode.Multiple);
                _engine = engine;
                _listening = true;
                Report($"Monitor de voz ativo ({recognizer.Culture.Name}). Diga: abrir bloco de notas, abrir Google Chrome, abrir Microsoft Edge.");
            }
            catch (Exception ex)
            {
                AppLog.Error("Iniciar captura de microfone para voz", ex);
                engine.Dispose();
                _engine = null;
                _listening = false;
                Report("Não foi possível acessar o microfone para o monitor de voz.");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Iniciar monitor de voz", ex);
            Report("Falha ao iniciar o monitor de voz (veja o log).");
        }
        finally
        {
            _starting = false;
        }
    }

    private static RecognizerInfo? SelectRecognizer()
    {
        var installed = SpeechRecognitionEngine.InstalledRecognizers();
        if (installed.Count == 0)
        {
            return null;
        }

        RecognizerInfo? pt = installed.FirstOrDefault(r => r.Culture.Name.StartsWith("pt", StringComparison.OrdinalIgnoreCase));
        if (pt is not null)
        {
            return pt;
        }

        RecognizerInfo? en = installed.FirstOrDefault(r => r.Culture.Name.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        return en ?? installed[0];
    }

    private void OnRecognizeCompleted(object? sender, RecognizeCompletedEventArgs e)
    {
        _listening = false;
        if (_disposed || !_enabled)
        {
            return;
        }

        if (e.Error is not null)
        {
            AppLog.Error("Reconhecimento de voz (completed)", e.Error);
        }

        // Reinicia se parou inesperadamente.
        if (!_disposed && _enabled)
        {
            try
            {
                _restartTimer.Stop();
                _restartTimer.Start();
            }
            catch
            {
                // ignore
            }
        }
    }

    private void OnSpeechRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        if (_disposed || !_enabled)
        {
            return;
        }

        string text = e.Result?.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        // Evita falsos positivos muito fracos.
        float confidence = e.Result?.Confidence ?? 0f;
        if (confidence < 0.45f)
        {
            return;
        }

        AppLog.Error("Comando de voz", new InvalidOperationException($"Reconhecido ({confidence:0.00}): {text}"));

        VoiceCommandResult result = VoiceCommandProcessor.TryExecute(text);
        if (!string.IsNullOrWhiteSpace(result.Feedback))
        {
            _speaker.Speak(result.Feedback);
            Report(result.Feedback);
            return;
        }

        if (!string.IsNullOrWhiteSpace(result.QuestionForAi))
        {
            HandleAiQuestion(result.QuestionForAi);
            return;
        }

        // Se dictation capturou algo que parece pergunta, manda pra IA; senão ignora.
        string lower = text.ToLowerInvariant();
        if (lower.Contains("pergunta") || lower.Contains("pesquisa") || text.Contains('?'))
        {
            HandleAiQuestion(text);
        }
    }

    private void HandleAiQuestion(string question)
    {
        if (!_settings.AiEnabled)
        {
            const string msg = "Pergunta detectada, mas o modo IA está desativado. Ative em Voz e IA.";
            _speaker.Speak(msg);
            Report(msg);
            return;
        }

        if (!_ai.IsConfigured)
        {
            const string msg = "Modo IA sem chave configurada. Defina a chave em Voz e IA.";
            _speaker.Speak(msg);
            Report(msg);
            return;
        }

        Report("Pergunta enviada para a IA...");
        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                string answer = await _ai.AskAsync(question, cts.Token).ConfigureAwait(false);
                _speaker.Speak(answer);
                Report("Resposta da IA pronta (falada).");
            }
            catch (Exception ex)
            {
                AppLog.Error("Consultar IA por voz", ex);
                _speaker.Speak("Não consegui obter resposta da inteligência artificial.");
                Report("Falha ao consultar a IA.");
            }
        });
    }

    private void Report(string message)
    {
        try
        {
            if (_dispatcher.IsDisposed)
            {
                StatusChanged?.Invoke(message);
                return;
            }

            _dispatcher.BeginInvoke(() => StatusChanged?.Invoke(message));
        }
        catch
        {
            // ignore
        }
    }

    private void StopInternal(string message)
    {
        _restartTimer.Stop();
        StopEngineOnly();
        _listening = false;
        Report(message);
    }

    private void StopEngineOnly()
    {
        SpeechRecognitionEngine? engine = Interlocked.Exchange(ref _engine, null);
        if (engine is null)
        {
            return;
        }

        try
        {
            engine.RecognizeAsyncCancel();
        }
        catch
        {
            // ignore
        }

        try
        {
            engine.SpeechRecognized -= OnSpeechRecognized;
            engine.RecognizeCompleted -= OnRecognizeCompleted;
            engine.Dispose();
        }
        catch
        {
            // ignore
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _enabled = false;
        _restartTimer.Stop();
        _restartTimer.Dispose();
        StopEngineOnly();
    }
}
