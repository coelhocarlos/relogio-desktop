using System.Globalization;
using System.Runtime.InteropServices;

namespace RelogioDesktop;

/// <summary>
/// Anuncia a hora em voz alta no início de cada hora, usando a voz do Windows (SAPI).
/// </summary>
internal sealed class HourlySpeaker : IDisposable
{
    private readonly object _gate = new();
    private DateTime _lastAnnouncedHour = DateTime.MinValue;
    private bool _speaking;
    private string? _pendingText;
    private bool _disposed;

    public void Check(DateTime now)
    {
        // O temporizador pode atrasar alguns milissegundos; a janela de 10 segundos
        // garante que o anúncio não seja perdido.
        if (now.Minute != 0 || now.Second > 10)
        {
            return;
        }

        DateTime hourKey = new(now.Year, now.Month, now.Day, now.Hour, 0, 0);

        lock (_gate)
        {
            if (_disposed || _speaking || hourKey == _lastAnnouncedHour)
            {
                return;
            }

            _lastAnnouncedHour = hourKey;
            _speaking = true;
        }

        StartSpeechThread(BuildPhrase(now.Hour));
    }

    /// <summary>
    /// Fala a hora atual na hora, útil para testar a voz pelo menu da bandeja.
    /// </summary>
    public void AnnounceNow()
    {
        lock (_gate)
        {
            if (_disposed || _speaking)
            {
                return;
            }

            _speaking = true;
        }

        StartSpeechThread(BuildPhrase(DateTime.Now.Hour));
    }

    /// <summary>
    /// Fala um texto livre (usado pelo monitor de voz / IA).
    /// </summary>
    public void Speak(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_speaking)
            {
                // Não descarta a resposta da IA só porque "Aguardando o pedido."
                // ainda está sendo falada: guarda a frase mais recente para falar em seguida.
                _pendingText = text.Trim();
                return;
            }

            _speaking = true;
        }

        StartSpeechThread(text.Trim());
    }

    private void StartSpeechThread(string phrase)
    {
        var thread = new Thread(() =>
        {
            try
            {
                SpeakSapi(phrase);
            }
            catch (Exception ex)
            {
                // Voz indisponível: o relógio continua funcionando normalmente,
                // mas o motivo fica registrado no log.
                AppLog.Error("Anúncio da hora", ex);
            }
            finally
            {
                string? next;
                lock (_gate)
                {
                    next = _pendingText;
                    _pendingText = null;
                    _speaking = next is not null;
                }

                if (next is not null)
                {
                    StartSpeechThread(next);
                }
            }
        })
        {
            IsBackground = true,
            Name = "Anúncio da hora"
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private static string BuildPhrase(int hour)
    {
        return hour switch
        {
            0 => "Agora é meia-noite.",
            1 => "Agora é uma hora.",
            12 => "Agora é meio-dia.",
            _ => $"Agora são {HourInWords(hour)} horas."
        };
    }

    private static string HourInWords(int hour)
    {
        return hour switch
        {
            2 => "duas",
            3 => "três",
            4 => "quatro",
            5 => "cinco",
            6 => "seis",
            7 => "sete",
            8 => "oito",
            9 => "nove",
            10 => "dez",
            11 => "onze",
            13 => "treze",
            14 => "quatorze",
            15 => "quinze",
            16 => "dezesseis",
            17 => "dezessete",
            18 => "dezoito",
            19 => "dezenove",
            20 => "vinte",
            21 => "vinte e uma",
            22 => "vinte e duas",
            23 => "vinte e três",
            _ => hour.ToString(CultureInfo.InvariantCulture)
        };
    }

    private static void SpeakSapi(string text)
    {
        Type? sapiType = Type.GetTypeFromProgID("SAPI.SpVoice");
        if (sapiType is null)
        {
            return;
        }

        object? voiceCom = null;
        object? voicesCom = null;

        try
        {
            voiceCom = Activator.CreateInstance(sapiType);
            if (voiceCom is null)
            {
                return;
            }

            dynamic voice = voiceCom;
            voicesCom = voice.GetVoices();
            dynamic voices = voicesCom;

            int portugueseVoice = FindPortugueseVoice(voices);
            if (portugueseVoice >= 0)
            {
                voice.Voice = voices.Item(portugueseVoice);
            }

            voice.Rate = 0;
            voice.Volume = 100;
            voice.Speak(text, 0);
        }
        finally
        {
            ReleaseComObject(voicesCom);
            ReleaseComObject(voiceCom);
        }
    }

    private static int FindPortugueseVoice(dynamic voices)
    {
        int count;

        try
        {
            count = (int)voices.Count;
        }
        catch
        {
            return -1;
        }

        int fallback = -1;

        for (int i = 0; i < count; i++)
        {
            dynamic voice = voices.Item(i);
            string description = string.Empty;

            try
            {
                description = (string)voice.GetDescription();
            }
            catch
            {
                // Algumas vozes podem não expor a descrição.
            }

            int languageId = 0;
            try
            {
                languageId = Convert.ToInt32(voice.Language, CultureInfo.InvariantCulture);
            }
            catch
            {
                // Ignora vozes com idioma inválido.
            }

            if (languageId == 0x0416) // pt-BR
            {
                return i;
            }

            if (fallback < 0 &&
                (description.Contains("Português", StringComparison.OrdinalIgnoreCase) ||
                 description.Contains("Portuguese", StringComparison.OrdinalIgnoreCase) ||
                 description.Contains("Brazil", StringComparison.OrdinalIgnoreCase)))
            {
                fallback = i;
            }
        }

        return fallback;
    }

    private static void ReleaseComObject(object? value)
    {
        if (value is not null)
        {
            try
            {
                Marshal.FinalReleaseComObject(value);
            }
            catch
            {
                // Ignora falhas ao liberar o objeto COM.
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }
    }
}
