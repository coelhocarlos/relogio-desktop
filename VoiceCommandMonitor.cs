using System.Speech.Recognition;
using Windows.Globalization;
using WinSpeech = Windows.Media.SpeechRecognition;
using Timer = System.Windows.Forms.Timer;

namespace RelogioDesktop;

/// <summary>
/// Monitor de comandos de voz. Tenta primeiro o motor moderno do Windows (WinRT,
/// mesmo usado pelo VoiceNotepad da pasta Call) e cai para SAPI se indisponível.
/// </summary>
internal sealed class VoiceCommandMonitor : IDisposable
{
    private static readonly string[] CommandPhrases =
    [
        "abrir bloco de notas", "abre bloco de notas", "abra bloco de notas",
        "abrir o bloco de notas", "abre o bloco de notas", "abra o bloco de notas",
        "abrir notepad", "abre notepad", "abra notepad", "open notepad",
        "abrir microsoft edge", "abre microsoft edge", "abra microsoft edge",
        "abrir o microsoft edge", "abre o microsoft edge", "abra o microsoft edge",
        "abrir edge", "abre edge", "abra edge", "abrir o edge", "open edge", "open microsoft edge",
        "abrir google chrome", "abre google chrome", "abra google chrome",
        "abrir o google chrome", "abre o google chrome", "abra o google chrome",
        "abrir chrome", "abre chrome", "abra chrome", "abrir o chrome", "open chrome", "open google chrome",
        "que horas são", "que horas sao", "hora atual"
    ];

    private readonly AppSettings _settings;
    private readonly Control _dispatcher;
    private readonly AiResponder _ai;
    private readonly HourlySpeaker _speaker;
    private readonly Timer _restartTimer;
    private WinSpeech.SpeechRecognizer? _winRecognizer;
    private SpeechRecognitionEngine? _sapiRecognizer;
    private bool _enabled;
    private bool _disposed;
    private bool _starting;
    private bool _listening;
    private string _activeEngine = "";
    private DateTime _lastTriggerAt = DateTime.MinValue;

    public VoiceCommandMonitor(AppSettings settings, Control dispatcher, HourlySpeaker speaker)
    {
        _settings = settings;
        _dispatcher = dispatcher;
        _speaker = speaker;
        _ai = new AiResponder(settings);

        _restartTimer = new Timer { Interval = 1500 };
        _restartTimer.Tick += (_, _) =>
        {
            _restartTimer.Stop();
            EnsureStarted();
        };
    }

    public event Action<string>? StatusChanged;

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
    }

    private void EnsureStarted()
    {
        if (_disposed || !_enabled || _starting || _listening)
        {
            return;
        }

        _starting = true;
        try
        {
            StopEngineOnly();

            if (TryStartWinRt())
            {
                return;
            }

            if (TryStartSapi())
            {
                return;
            }

            Report("Reconhecimento de voz indisponível. Instale o pacote de Fala do Windows (Configurações > Hora e idioma > Idioma > Opções > Fala > Baixar).");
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

    private bool TryStartWinRt()
    {
        try
        {
            var supported = WinSpeech.SpeechRecognizer.SupportedGrammarLanguages;
            AppLog.Voice($"[WinRT] Idiomas disponíveis: {string.Join(", ", supported.Select(l => l.LanguageTag))}");
            var candidates = BuildWinRtCandidates(supported);
            if (candidates.Count == 0)
            {
                return false;
            }

            Exception? lastError = null;

            foreach (Language language in candidates)
            {
                WinSpeech.SpeechRecognizer? recognizer = null;
                try
                {
                    recognizer = new WinSpeech.SpeechRecognizer(language);
                    recognizer.Constraints.Add(new WinSpeech.SpeechRecognitionListConstraint(CommandPhrases, "appCommands"));

                    // Tenta também reconhecimento livre para perguntas à IA. Se não compilar
                    // (ex.: sem recurso de ditado), segue apenas com os comandos.
                    try
                    {
                        recognizer.Constraints.Add(
                            new WinSpeech.SpeechRecognitionTopicConstraint(
                                WinSpeech.SpeechRecognitionScenario.Dictation, "aiQuestions"));
                    }
                    catch
                    {
                        // opcional
                    }

                    WinSpeech.SpeechRecognitionCompilationResult compilation =
                        recognizer.CompileConstraintsAsync().AsTask().GetAwaiter().GetResult();

                    string constraintMode = "lista de comandos + ditado para IA";
                    if (compilation.Status != WinSpeech.SpeechRecognitionResultStatus.Success)
                    {
                        // Sem o tópico de ditado, tenta só a lista de comandos.
                        while (recognizer.Constraints.Count > 1)
                        {
                            recognizer.Constraints.RemoveAt(recognizer.Constraints.Count - 1);
                        }

                        compilation = recognizer.CompileConstraintsAsync().AsTask().GetAwaiter().GetResult();
                        constraintMode = "somente lista de comandos";
                        if (compilation.Status != WinSpeech.SpeechRecognitionResultStatus.Success)
                        {
                            TryDisposeWin(recognizer);
                            continue;
                        }
                    }

                    AppLog.Voice($"[WinRT] {language.LanguageTag}: compilação {compilation.Status} ({constraintMode})");

                    recognizer.Timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(10);
                    recognizer.Timeouts.EndSilenceTimeout = TimeSpan.FromMilliseconds(400);
                    recognizer.Timeouts.BabbleTimeout = TimeSpan.Zero;

                    recognizer.ContinuousRecognitionSession.ResultGenerated += OnWinResultGenerated;
                    recognizer.ContinuousRecognitionSession.Completed += OnWinSessionCompleted;
                    recognizer.ContinuousRecognitionSession.StartAsync().AsTask().GetAwaiter().GetResult();

                    _winRecognizer = recognizer;
                    _listening = true;
                    _activeEngine = "WinRT";

                    string tag = recognizer.CurrentLanguage?.LanguageTag ?? language.LanguageTag;
                    Report($"Monitor de voz ativo ({tag}). Diga: abrir bloco de notas, abrir Google Chrome ou abrir Microsoft Edge.");
                    return true;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    TryDisposeWin(recognizer);
                }
            }

            if (lastError is not null)
            {
                AppLog.Error("Iniciar reconhecimento WinRT", lastError);
            }

            return false;
        }
        catch (Exception ex)
        {
            AppLog.Error("Verificar reconhecimento WinRT", ex);
            return false;
        }
    }

    private bool TryStartSapi()
    {
        try
        {
            var installed = SpeechRecognitionEngine.InstalledRecognizers();
            if (installed.Count == 0)
            {
                return false;
            }

            RecognizerInfo? chosen =
                installed.FirstOrDefault(r => r.Culture.Name.Equals("pt-BR", StringComparison.OrdinalIgnoreCase)) ??
                installed.FirstOrDefault(r => r.Culture.Name.StartsWith("pt", StringComparison.OrdinalIgnoreCase)) ??
                installed.FirstOrDefault(r => r.Culture.Name.Equals("en-US", StringComparison.OrdinalIgnoreCase)) ??
                installed[0];

            var engine = new SpeechRecognitionEngine(chosen);
            var gb = new GrammarBuilder(new Choices(CommandPhrases)) { Culture = chosen.Culture };
            engine.LoadGrammar(new Grammar(gb));
            engine.SpeechRecognized += OnSapiRecognized;
            engine.RecognizeCompleted += OnSapiCompleted;
            engine.SetInputToDefaultAudioDevice();
            engine.RecognizeAsync(RecognizeMode.Multiple);

            _sapiRecognizer = engine;
            _listening = true;
            _activeEngine = "SAPI";
            Report($"Monitor de voz ativo ({chosen.Culture.Name}). Diga: abrir bloco de notas, abrir Google Chrome ou abrir Microsoft Edge.");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("Iniciar reconhecimento SAPI", ex);
            return false;
        }
    }

    private static List<Language> BuildWinRtCandidates(IReadOnlyList<Language> supported)
    {
        var result = new List<Language>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(Language? lang)
        {
            if (lang is null || !seen.Add(lang.LanguageTag))
            {
                return;
            }

            result.Add(lang);
        }

        Add(supported.FirstOrDefault(l => l.LanguageTag.Equals("pt-BR", StringComparison.OrdinalIgnoreCase)));
        foreach (Language l in supported.Where(l => l.LanguageTag.StartsWith("pt", StringComparison.OrdinalIgnoreCase)))
        {
            Add(l);
        }

        try
        {
            Add(WinSpeech.SpeechRecognizer.SystemSpeechLanguage);
        }
        catch
        {
            // ignorar
        }

        Add(supported.FirstOrDefault(l => l.LanguageTag.Equals("en-US", StringComparison.OrdinalIgnoreCase)));
        foreach (Language l in supported)
        {
            Add(l);
        }

        return result;
    }

    private void OnWinResultGenerated(
        WinSpeech.SpeechContinuousRecognitionSession sender,
        WinSpeech.SpeechContinuousRecognitionResultGeneratedEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        WinSpeech.SpeechRecognitionResult result = args.Result;
        string text = result.Text?.Trim() ?? string.Empty;

        try
        {
            if (_dispatcher.IsDisposed)
            {
                HandleRecognized(text, result.Confidence == WinSpeech.SpeechRecognitionConfidence.Rejected);
                return;
            }

            _dispatcher.BeginInvoke(() =>
                HandleRecognized(text, result.Confidence == WinSpeech.SpeechRecognitionConfidence.Rejected));
        }
        catch
        {
            // app encerrando
        }
    }

    private void OnWinSessionCompleted(
        WinSpeech.SpeechContinuousRecognitionSession sender,
        WinSpeech.SpeechContinuousRecognitionCompletedEventArgs args)
    {
        if (_disposed || !_enabled || _activeEngine != "WinRT")
        {
            return;
        }

        ScheduleRestart($"Sessão de voz encerrada ({args.Status}). Reiniciando...");
    }

    private void OnSapiRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        string text = e.Result?.Text?.Trim() ?? string.Empty;
        float confidence = e.Result?.Confidence ?? 0f;

        try
        {
            if (_dispatcher.IsDisposed)
            {
                HandleRecognized(text, confidence < 0.55f);
                return;
            }

            _dispatcher.BeginInvoke(() => HandleRecognized(text, confidence < 0.55f));
        }
        catch
        {
            // app encerrando
        }
    }

    private void OnSapiCompleted(object? sender, RecognizeCompletedEventArgs e)
    {
        if (_disposed || !_enabled || _activeEngine != "SAPI")
        {
            return;
        }

        ScheduleRestart("Sessão de voz finalizada. Reiniciando...");
    }

    private void ScheduleRestart(string message)
    {
        if (_disposed || !_enabled)
        {
            return;
        }

        _listening = false;
        _activeEngine = "";
        Report(message);

        try
        {
            if (!_dispatcher.IsDisposed)
            {
                _dispatcher.BeginInvoke(() =>
                {
                    if (!_disposed && _enabled)
                    {
                        _restartTimer.Start();
                    }
                });
            }
        }
        catch
        {
            // app encerrando
        }
    }

    private void HandleRecognized(string text, bool rejected)
    {
        if (_disposed || !_enabled || string.IsNullOrWhiteSpace(text) || rejected)
        {
            return;
        }

        if (DateTime.Now - _lastTriggerAt < TimeSpan.FromSeconds(2))
        {
            return;
        }

        AppLog.Voice($"Reconhecido: {text}");

        VoiceCommandResult result = VoiceCommandProcessor.TryExecute(text);
        if (!string.IsNullOrWhiteSpace(result.Feedback))
        {
            _lastTriggerAt = DateTime.Now;
            _speaker.Speak(result.Feedback);
            Report(result.Feedback);
            return;
        }

        if (!string.IsNullOrWhiteSpace(result.QuestionForAi))
        {
            _lastTriggerAt = DateTime.Now;
            HandleAiQuestion(result.QuestionForAi);
            return;
        }

        string lower = text.ToLowerInvariant();
        if (lower.Contains("pergunta") || lower.Contains("pesquisa") || text.Contains('?'))
        {
            _lastTriggerAt = DateTime.Now;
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
        AppLog.Voice(message);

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
            // ignorar
        }
    }

    private void StopInternal(string message)
    {
        _restartTimer.Stop();
        StopEngineOnly();
        _listening = false;
        _activeEngine = "";
        Report(message);
    }

    private void StopEngineOnly()
    {
        WinSpeech.SpeechRecognizer? win = Interlocked.Exchange(ref _winRecognizer, null);
        if (win is not null)
        {
            try
            {
                win.ContinuousRecognitionSession.ResultGenerated -= OnWinResultGenerated;
                win.ContinuousRecognitionSession.Completed -= OnWinSessionCompleted;
                win.ContinuousRecognitionSession.CancelAsync().AsTask().GetAwaiter().GetResult();
            }
            catch
            {
                // ignorar
            }

            TryDisposeWin(win);
        }

        SpeechRecognitionEngine? sapi = Interlocked.Exchange(ref _sapiRecognizer, null);
        if (sapi is not null)
        {
            try
            {
                sapi.SpeechRecognized -= OnSapiRecognized;
                sapi.RecognizeCompleted -= OnSapiCompleted;
                sapi.RecognizeAsyncCancel();
            }
            catch
            {
                // ignorar
            }

            try
            {
                sapi.Dispose();
            }
            catch
            {
                // ignorar
            }
        }
    }

    private static void TryDisposeWin(WinSpeech.SpeechRecognizer? rec)
    {
        if (rec is null)
        {
            return;
        }

        try
        {
            rec.Dispose();
        }
        catch
        {
            // ignorar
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
