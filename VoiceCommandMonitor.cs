using System.Speech.Recognition;
using Windows.Globalization;
using WinSpeech = Windows.Media.SpeechRecognition;
using Timer = System.Windows.Forms.Timer;

namespace RelogioDesktop;

/// <summary>
/// Monitor de comandos de voz. Usa o mesmo motor WinRT do VoiceNotepad (lista de comandos
/// em reconhecimento contínuo, estável no Windows 10) e abre uma captura única de ditado
/// quando o usuário pede para perguntar algo à IA. SAPI é usado apenas como fallback.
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
        "abrir edge", "abre edge", "abra edge", "abrir o edge", "abre o edge", "abra o edge",
        "open edge", "open microsoft edge",
        "abrir google chrome", "abre google chrome", "abra google chrome",
        "abrir o google chrome", "abre o google chrome", "abra o google chrome",
        "abrir chrome", "abre chrome", "abra chrome", "abrir o chrome", "abre o chrome", "abra o chrome",
        "open chrome", "open google chrome",
        "que horas são", "que horas sao", "hora atual",
        "perguntar para a ia", "perguntar pra ia", "pergunta para a ia", "pergunta pra ia",
        "perguntar a ia", "fazer uma pergunta", "fazer pergunta", "ouvir pergunta",
        "falar com a ia", "assistente pergunta"
    ];

    private static readonly string[] QuestionTriggerTerms =
    [
        "perguntar para a ia", "perguntar pra ia", "pergunta para a ia", "pergunta pra ia",
        "perguntar a ia", "fazer uma pergunta", "fazer pergunta", "ouvir pergunta",
        "falar com a ia", "assistente pergunta"
    ];

    private static readonly string[] WakePrefixes = ["ok", "ei", "ola", "alo", "opa", "psiu"];

    private readonly AppSettings _settings;
    private readonly Control _dispatcher;
    private readonly AiResponder _ai;
    private readonly HourlySpeaker _speaker;
    private readonly Timer _restartTimer;
    private readonly Timer _watchdogTimer;
    private WinSpeech.SpeechRecognizer? _winRecognizer;
    private SpeechRecognitionEngine? _sapiRecognizer;
    private bool _enabled;
    private bool _disposed;
    private bool _starting;
    private bool _listening;
    private bool _capturing;
    private string _activeEngine = "";
    private DateTime _lastTriggerAt = DateTime.MinValue;
    private DateTime _lastRestartAt = DateTime.MinValue;
    private DateTime _lastResultAt = DateTime.MinValue;
    private DateTime _lastSessionStart = DateTime.MinValue;

    public VoiceCommandMonitor(AppSettings settings, Control dispatcher, HourlySpeaker speaker)
    {
        _settings = settings;
        _dispatcher = dispatcher;
        _speaker = speaker;
        _ai = new AiResponder(settings);

        _restartTimer = new Timer { Interval = 600 };
        _restartTimer.Tick += (_, _) =>
        {
            _restartTimer.Stop();
            EnsureStarted();
        };

        // O WinRT pode encerrar/ travar a sessão contínua sem disparar Completed.
        // Este watchdog mantém o microfone sempre reaparelhado quando ocioso.
        _watchdogTimer = new Timer { Interval = 15_000 };
        _watchdogTimer.Tick += (_, _) => CheckWatchdog();
        _watchdogTimer.Start();
    }

    private string WakeWord =>
        string.IsNullOrWhiteSpace(_settings.VoiceWakeWord)
            ? "computador"
            : _settings.VoiceWakeWord.Trim().ToLowerInvariant();

    private IEnumerable<string> WakePhrases()
    {
        yield return WakeWord;
        foreach (string prefix in WakePrefixes)
        {
            yield return $"{prefix} {WakeWord}";
        }
    }

    private string[] BuildRecognitionPhrases()
    {
        var phrases = new List<string>();
        foreach (string wake in WakePhrases())
        {
            phrases.Add(wake);
        }

        phrases.AddRange(CommandPhrases);
        foreach (string command in CommandPhrases)
        {
            phrases.Add($"{WakeWord} {command}");
        }

        return phrases.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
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
        if (_disposed || !_enabled || _starting || _listening || _capturing)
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

    private void CheckWatchdog()
    {
        if (_disposed || !_enabled || _capturing || _starting)
        {
            return;
        }

        DateTime now = DateTime.Now;
        bool notListening = !_listening;
        bool idleStale = _listening &&
                         _lastResultAt != DateTime.MinValue &&
                         now - _lastResultAt > TimeSpan.FromSeconds(60);

        if (!notListening && !idleStale)
        {
            return;
        }

        AppLog.Voice($"[Watchdog] Reaparelhando microfone (ouvindo={_listening}, último resultado={_lastResultAt:HH:mm:ss}).");
        _listening = false;
        _activeEngine = "";
        _restartTimer.Start();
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

                    // Apenas lista de comandos na escuta contínua: idem ao VoiceNotepad.
                    // Constraints de ditado contínuo (TopicConstraint) fazem o Windows 10
                    // cancelar a sessão a cada poucos segundos nesta máquina.
                    recognizer.Constraints.Add(new WinSpeech.SpeechRecognitionListConstraint(BuildRecognitionPhrases(), "appCommands"));

                    WinSpeech.SpeechRecognitionCompilationResult compilation =
                        recognizer.CompileConstraintsAsync().AsTask().GetAwaiter().GetResult();

                    AppLog.Voice($"[WinRT] {language.LanguageTag}: compilação {compilation.Status} (lista de comandos)");

                    if (compilation.Status != WinSpeech.SpeechRecognitionResultStatus.Success)
                    {
                        TryDisposeWin(recognizer);
                        continue;
                    }

                    recognizer.Timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(10);
                    recognizer.Timeouts.EndSilenceTimeout = TimeSpan.FromMilliseconds(400);
                    recognizer.Timeouts.BabbleTimeout = TimeSpan.Zero;

                    recognizer.ContinuousRecognitionSession.ResultGenerated += OnWinResultGenerated;
                    recognizer.ContinuousRecognitionSession.Completed += OnWinSessionCompleted;
                    recognizer.ContinuousRecognitionSession.StartAsync().AsTask().GetAwaiter().GetResult();

                    _winRecognizer = recognizer;
                    _listening = true;
                    _activeEngine = "WinRT";
                    _lastResultAt = DateTime.Now;
                    _lastSessionStart = DateTime.Now;

                    string tag = recognizer.CurrentLanguage?.LanguageTag ?? language.LanguageTag;
                    Report($"Monitor de voz ativo ({tag}). Diga \"{WakeWord}\", aguarde \"Aguardando o pedido\" e peça para abrir algo.");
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
            var gb = new GrammarBuilder(new Choices(BuildRecognitionPhrases())) { Culture = chosen.Culture };
            engine.LoadGrammar(new Grammar(gb));
            engine.SpeechRecognized += OnSapiRecognized;
            engine.RecognizeCompleted += OnSapiCompleted;
            engine.SetInputToDefaultAudioDevice();
            engine.RecognizeAsync(RecognizeMode.Multiple);

            _sapiRecognizer = engine;
            _listening = true;
            _activeEngine = "SAPI";
            _lastResultAt = DateTime.Now;
            _lastSessionStart = DateTime.Now;
            Report($"Monitor de voz ativo ({chosen.Culture.Name}). Diga \"{WakeWord}\", aguarde \"Aguardando o pedido\" e peça para abrir algo.");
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
        _lastResultAt = DateTime.Now;
        AppLog.Voice($"Reconhecido: \"{text}\" (confiança {result.Confidence}, status {result.Status})");

        try
        {
            if (_dispatcher.IsDisposed)
            {
                HandleRecognized(text, result.Confidence == WinSpeech.SpeechRecognitionConfidence.Rejected || result.Status != WinSpeech.SpeechRecognitionResultStatus.Success);
                return;
            }

            _dispatcher.BeginInvoke(() =>
                HandleRecognized(text, result.Confidence == WinSpeech.SpeechRecognitionConfidence.Rejected || result.Status != WinSpeech.SpeechRecognitionResultStatus.Success));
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
        if (_disposed || !_enabled || !_listening || _activeEngine != "WinRT")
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
        _lastResultAt = DateTime.Now;
        AppLog.Voice($"Reconhecido: \"{text}\" (confiança {confidence:P0})");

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
        if (_disposed || !_enabled || !_listening || _activeEngine != "SAPI")
        {
            return;
        }

        ScheduleRestart("Sessão de voz finalizada. Reiniciando...");
    }

    private void ScheduleRestart(string message)
    {
        if (_disposed || !_enabled || _capturing)
        {
            return;
        }

        if (DateTime.Now - _lastRestartAt < TimeSpan.FromSeconds(3))
        {
            return;
        }

        _lastRestartAt = DateTime.Now;
        _listening = false;
        _activeEngine = "";
        AppLog.Voice(message);

        try
        {
            if (!_dispatcher.IsDisposed)
            {
                _dispatcher.BeginInvoke(() =>
                {
                    if (!_disposed && _enabled && !_capturing)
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

    private void HandleRecognized(string text, bool rejected, bool ignoreCooldown = false)
    {
        if (_disposed || !_enabled || string.IsNullOrWhiteSpace(text) || rejected)
        {
            return;
        }

        if (!ignoreCooldown && DateTime.Now - _lastTriggerAt < TimeSpan.FromSeconds(2))
        {
            return;
        }

        // Se o nome de chamada veio junto com o pedido ("computador abrir bloco de notas"),
        // remove o nome e executa o pedido; se veio sozinho, responde e abre a captura do pedido.
        if (TryStripWakeWord(text, out string remainder))
        {
            _lastTriggerAt = DateTime.Now;
            if (string.IsNullOrWhiteSpace(remainder))
            {
                _ = StartCommandCaptureAsync();
            }
            else
            {
                ProcessPhrase(remainder);
            }

            return;
        }

        // Compatibilidade: pedidos ditos diretamente, sem o nome de chamada, também funcionam.
        ProcessPhrase(text);
    }

    private void ProcessPhrase(string text)
    {
        if (IsQuestionTrigger(text))
        {
            _lastTriggerAt = DateTime.Now;
            _ = StartVoiceQuestionAsync();
            return;
        }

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

    private bool TryStripWakeWord(string text, out string remainder)
    {
        remainder = text;
        string clean = NormalizeText(text);
        string wake = NormalizeText(WakeWord);
        if (string.IsNullOrWhiteSpace(wake))
        {
            return false;
        }

        string[] candidates = WakePrefixes
            .Select(prefix => $"{prefix} {wake}")
            .Append(wake)
            .ToArray();

        foreach (string candidate in candidates)
        {
            if (clean == candidate || clean.StartsWith(candidate + " ", StringComparison.Ordinal))
            {
                int dropWords = candidate.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
                string[] words = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                remainder = string.Join(' ', words.Skip(dropWords)).TrimStart(',', ':');
                return true;
            }
        }

        return false;
    }

    private static string NormalizeText(string text)
    {
        string normalized = text.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(normalized.Length);
        foreach (char c in normalized)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }

        string cleaned = sb.ToString().Normalize(System.Text.NormalizationForm.FormC);
        var result = new System.Text.StringBuilder(cleaned.Length);
        bool lastSpace = false;
        foreach (char c in cleaned)
        {
            bool keep = char.IsLetterOrDigit(c) || c == ' ';
            char r = keep ? c : ' ';
            if (r == ' ')
            {
                if (!lastSpace)
                {
                    result.Append(' ');
                    lastSpace = true;
                }
            }
            else
            {
                result.Append(r);
                lastSpace = false;
            }
        }

        return result.ToString().Trim();
    }

    private static bool IsQuestionTrigger(string text)
    {
        string clean = NormalizeText(text);
        foreach (string term in QuestionTriggerTerms)
        {
            if (clean.Contains(term, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Captura uma única frase em ditado livre para enviar como pergunta à IA.
    /// A escuta contínua de comandos é pausada durante a captura para não competir pelo microfone.
    /// </summary>
    private async Task StartVoiceQuestionAsync()
    {
        if (_disposed || !_enabled || _capturing)
        {
            return;
        }

        _capturing = true;
        _listening = false;
        _activeEngine = "";
        _restartTimer.Stop();
        StopEngineOnly();

        WinSpeech.SpeechRecognizer? recognizer = null;
        try
        {
            if (!_settings.AiEnabled || !_ai.IsConfigured)
            {
                const string msg = "Modo IA sem chave configurada. Defina a chave em Voz e IA.";
                _speaker.Speak(msg);
                Report(msg);
                return;
            }

            Language language = BuildWinRtCandidates(WinSpeech.SpeechRecognizer.SupportedGrammarLanguages).FirstOrDefault()
                ?? WinSpeech.SpeechRecognizer.SystemSpeechLanguage
                ?? new Language("pt-BR");

            Report("Pode falar sua pergunta agora...");
            recognizer = new WinSpeech.SpeechRecognizer(language);
            recognizer.Constraints.Add(
                new WinSpeech.SpeechRecognitionTopicConstraint(
                    WinSpeech.SpeechRecognitionScenario.Dictation, "aiQuestion"));

            WinSpeech.SpeechRecognitionCompilationResult compilation = await recognizer.CompileConstraintsAsync();
            AppLog.Voice($"[Ditado] {language.LanguageTag}: compilação {compilation.Status}");
            if (compilation.Status != WinSpeech.SpeechRecognitionResultStatus.Success)
            {
                const string msg = "Ditado de pergunta indisponível neste Windows. Use o menu Perguntar para a IA.";
                Report(msg);
                return;
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            WinSpeech.SpeechRecognitionResult result =
                await recognizer.RecognizeAsync().AsTask(cts.Token);

            string question = result.Text?.Trim() ?? string.Empty;
            AppLog.Voice($"[Ditado] Reconhecido: \"{question}\" (status {result.Status})");

            if (result.Status == WinSpeech.SpeechRecognitionResultStatus.Success &&
                !string.IsNullOrWhiteSpace(question))
            {
                HandleAiQuestion(question);
            }
            else
            {
                Report("Não entendi a pergunta. Tente novamente dizendo 'perguntar para a IA'.");
            }
        }
        catch (OperationCanceledException)
        {
            AppLog.Voice("[Ditado] Tempo esgotado aguardando a pergunta.");
        }
        catch (Exception ex)
        {
            AppLog.Error("Capturar pergunta por voz", ex);
            Report("Falha ao ouvir a pergunta (veja o log).");
        }
        finally
        {
            TryDisposeWin(recognizer);
            _capturing = false;
            if (!_disposed && _enabled)
            {
                _restartTimer.Start();
            }
        }
    }

    /// <summary>
    /// Após ouvir o nome de chamada, responde em voz alta e captura um único pedido.
    /// </summary>
    private async Task StartCommandCaptureAsync()
    {
        if (_disposed || !_enabled || _capturing)
        {
            return;
        }

        _capturing = true;
        _listening = false;
        _activeEngine = "";
        _restartTimer.Stop();
        StopEngineOnly();

        WinSpeech.SpeechRecognizer? recognizer = null;
        try
        {
            const string prompt = "Aguardando o pedido.";
            Report(prompt);
            _speaker.Speak(prompt);
            await Task.Delay(2200);

            Language language = BuildWinRtCandidates(WinSpeech.SpeechRecognizer.SupportedGrammarLanguages).FirstOrDefault()
                ?? WinSpeech.SpeechRecognizer.SystemSpeechLanguage
                ?? new Language("pt-BR");

            recognizer = new WinSpeech.SpeechRecognizer(language);
            recognizer.Timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(12);
            recognizer.Timeouts.EndSilenceTimeout = TimeSpan.FromMilliseconds(500);
            recognizer.Timeouts.BabbleTimeout = TimeSpan.Zero;

            // Mesma lista do reconocimento contínuo: mais estável que ditado neste Windows.
            string[] phrases = CommandPhrases
                .Concat(QuestionTriggerTerms)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            recognizer.Constraints.Add(new WinSpeech.SpeechRecognitionListConstraint(phrases, "commandedPhrases"));

            WinSpeech.SpeechRecognitionCompilationResult compilation =
                await recognizer.CompileConstraintsAsync();

            AppLog.Voice($"[Pedido] {language.LanguageTag}: compilação {compilation.Status} (lista de comandos)");
            if (compilation.Status != WinSpeech.SpeechRecognitionResultStatus.Success)
            {
                Report("Não foi possível ouvir o pedido. Tente novamente.");
                return;
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            WinSpeech.SpeechRecognitionResult result =
                await recognizer.RecognizeAsync().AsTask(cts.Token);

            string phrase = result.Text?.Trim() ?? string.Empty;
            AppLog.Voice($"[Pedido] Reconhecido: \"{phrase}\" (confiança {result.Confidence}, status {result.Status})");
            TryDisposeWin(recognizer);
            recognizer = null;

            if (!string.IsNullOrWhiteSpace(phrase) &&
                result.Status == WinSpeech.SpeechRecognitionResultStatus.Success &&
                result.Confidence != WinSpeech.SpeechRecognitionConfidence.Rejected)
            {
                HandleRecognized(phrase, false, ignoreCooldown: true);
                return;
            }

            // Não era um comando da lista: tenta ditado único para frases livres/perguntas.
            // Como é uma captura curta e separada, não afeta a estabilidade da escuta contínua.
            string? freeText = await TryCaptureDictationOnceAsync(language, 10);
            if (!string.IsNullOrWhiteSpace(freeText))
            {
                HandleRecognized(freeText, false, ignoreCooldown: true);
                return;
            }

            _speaker.Speak("Não entendi o pedido. Pode chamar de novo.");
            Report("Não entendi o pedido. Fico aguardando você dizer o nome de chamada.");
        }
        catch (OperationCanceledException)
        {
            AppLog.Voice("[Pedido] Tempo esgotado aguardando o pedido.");
        }
        catch (Exception ex)
        {
            AppLog.Error("Capturar pedido por voz", ex);
            Report("Falha ao ouvir o pedido (veja o log).");
        }
        finally
        {
            TryDisposeWin(recognizer);
            _capturing = false;
            if (!_disposed && _enabled)
            {
                _restartTimer.Start();
            }
        }
    }

    /// <summary>
    /// Captura uma única frase em ditado livre (usada só como fallback de pedidos fora da lista).
    /// </summary>
    private async Task<string?> TryCaptureDictationOnceAsync(Language language, int seconds)
    {
        WinSpeech.SpeechRecognizer? recognizer = null;
        try
        {
            recognizer = new WinSpeech.SpeechRecognizer(language);
            recognizer.Timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(Math.Min(seconds, 8));
            recognizer.Timeouts.EndSilenceTimeout = TimeSpan.FromMilliseconds(500);
            recognizer.Timeouts.BabbleTimeout = TimeSpan.Zero;
            recognizer.Constraints.Add(
                new WinSpeech.SpeechRecognitionTopicConstraint(
                    WinSpeech.SpeechRecognitionScenario.Dictation, "freeFallback"));

            WinSpeech.SpeechRecognitionCompilationResult compilation =
                await recognizer.CompileConstraintsAsync();
            AppLog.Voice($"[Ditado livre] {language.LanguageTag}: compilação {compilation.Status}");
            if (compilation.Status != WinSpeech.SpeechRecognitionResultStatus.Success)
            {
                return null;
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            WinSpeech.SpeechRecognitionResult result =
                await recognizer.RecognizeAsync().AsTask(cts.Token);

            string text = result.Text?.Trim() ?? string.Empty;
            AppLog.Voice($"[Ditado livre] Reconhecido: \"{text}\" (status {result.Status})");
            return result.Status == WinSpeech.SpeechRecognitionResultStatus.Success &&
                   !string.IsNullOrWhiteSpace(text)
                ? text
                : null;
        }
        catch (OperationCanceledException)
        {
            AppLog.Voice("[Ditado livre] Tempo esgotado aguardando fala.");
            return null;
        }
        catch (Exception ex)
        {
            AppLog.Error("Capturar fala livre", ex);
            return null;
        }
        finally
        {
            TryDisposeWin(recognizer);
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
        _capturing = false;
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
        _watchdogTimer.Stop();
        _watchdogTimer.Dispose();
        StopEngineOnly();
    }
}
