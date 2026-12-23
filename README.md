# Relógio da Área de Trabalho

[![Compilar](https://github.com/coelhocarlos/relogio-desktop/actions/workflows/build.yml/badge.svg)](https://github.com/coelhocarlos/relogio-desktop/actions/workflows/build.yml)

Overlay para Windows que desenha um relógio, métricas do computador e o clima **atrás dos ícones da área de trabalho**, em todos os monitores ou apenas no monitor escolhido. Fica visível apenas quando a área de trabalho está à mostra, não recebe cliques e não rouba o foco.

<img src="docs/screenshot.jpg" alt="Captura de tela do relógio da área de trabalho" width="100%">

## Recursos

- Relógio grande com horas, minutos, segundos e data em português.
- Cartão com quatro seções em tempo real, cada uma com valor, detalhe e gráfico dos últimos 90 segundos:
  - **Processador**: uso, número de núcleos e histórico.
  - **Memória RAM**: uso, quantidade usada/total e histórico.
  - **GPU**: uso total estimado e histórico.
  - **Rede**: download e upload separados, velocidade total e dois gráficos.
- Painel de sistema abaixo do clima, com letras brancas: nome do computador, tempo ligado, nome da rede, IP interno e até três unidades de disco com percentual usado, espaço e gráfico de ocupação.
- Widget de clima no canto superior direito, com ícone (sol, lua, nuvens, chuva, neve, neblina ou trovoada), temperatura atual e mínima/máxima do dia.
- Previsão de **7 dias** com dia, condição, mínima e máxima, disponível em **Clima → Previsão de 7 dias...**.
- Fundos selecionáveis pela bandeja:
  - **Gradiente** (visual original).
  - **Papel de parede do Windows** (inclusive por monitor).
  - **Imagem personalizada** (JPG, PNG, BMP, GIF, WebP).
  - **Vídeo personalizado** (MP4, M4V, WMV, AVI, MKV, MOV), em repetição e sem som.
- Um relógio independente em **cada monitor** conectado, ou somente no monitor escolhido no menu **Monitor** da bandeja.
- Widgets (Relógio, Clima, Sistema e Monitoramento) podem ser ocultados/mostrados individualmente pelo menu **Widgets** da bandeja.
- Anúncio falado da hora cheia em português (voz SAPI do Windows).
- Ícone na bandeja com **Abrir**, **Fundo**, **Clima**, **Widgets**, **Monitor**, **Iniciar com o Windows** e **Fechar**.
- Inicialização automática opcional junto com o Windows, sem privilégios de administrador.
- Janela transparente ao mouse e sem ativação: pastas, ícones, área de trabalho e demais programas continuam funcionando normalmente.
- Reorganização automática quando monitores são conectados/desconectados ou a resolução muda.
- Monitor de voz opcional com reconhecimento local do Windows (WinRT `Windows.Media.SpeechRecognition`, com fallback SAPI): ativado pelo nome de chamada **"computador"** (configurável), responde "Aguardando o pedido.", abre **Bloco de Notas**, **Google Chrome** ou **Microsoft Edge** por comando falado e envia perguntas faladas para a IA.
- Modo IA opcional para perguntas por voz ou pelo menu, com endpoint compatível OpenAI (inclui NVIDIA NIM). A resposta é falada com a voz do Windows.

> **Nota sobre API "free":** não existe uma chave universal gratuita e ilimitada para IA/STT. O reconhecimento de comandos usa o reconhecedor local do Windows, sem API e sem custo. Para perguntas com IA, você precisa de uma chave/endpoint de um provedor (por exemplo, NVIDIA NIM ou OpenAI-compatible). O app não inclui nem compartilha chaves.

## Requisitos

- Windows 10 ou 11.
- .NET 8 (Windows Desktop Runtime) instalado.
- Contadores de desempenho do Windows habilitados para leitura da GPU (padrão no Windows 10/11).
- Voz de português no Windows para o anúncio da hora (por exemplo, "Microsoft Maria Desktop - Portuguese (Brazil)").
- Conexão com a internet para o clima (opcional; o restante funciona offline).

## Como compilar e executar

```powershell
dotnet build -c Release
dotnet run -c Release
```

Ou execute diretamente o binário:

```text
bin\Release\net8.0-windows\RelogioDesktop.exe
```

Para gerar uma pasta pronta para distribuir:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -o publish
```

Para não depender do runtime instalado, use `--self-contained true`.

## Uso

O aplicativo inicia minimizado, apenas com o ícone na bandeja do sistema.

- **Abrir**: garante que o relógio esteja ativo e reposicionado nos monitores selecionados.
- **Fundo**:
  - **Gradiente (padrão)**: volta ao visual original, sem imagem de fundo.
  - **Papel de parede do Windows**: mostra uma cópia do papel de parede atual, respeitando o estilo configurado no Windows (preencher, ajustar, esticar, centralizar, lado a lado ou abranger).
  - **Imagem personalizada...**: escolhe uma imagem do computador. Ela é ajustada para preencher cada monitor.
  - **Vídeo personalizado...**: escolhe um vídeo que fica em repetição, sem áudio. Se o formato não for suportado pelo Windows, o aplicativo avisa e mantém o fundo gradiente.
  - **Remover fundo personalizado**: descarta a imagem/vídeo escolhido e volta a exibir o papel de parede do Windows.
- **Clima**:
  - **Previsão de 7 dias...**: abre uma janela com a previsão diária da cidade atual.
  - **Atualizar agora**: busca novamente as condições atuais e a previsão.
  - **Definir cidade...**: pesquisa pelo nome e define a cidade manualmente.
  - **Usar localização automática**: estima a cidade pelo IP público.
- **Widgets**: marca/desmarca cada widget exibido no overlay (Relógio, Clima, Sistema e Monitoramento). A escolha é salva e aplicada a todos os monitores ativos.
- **Monitor**: escolhe onde o relógio aparece:
  - **Todos os monitores**: volta a desenhar em todos os monitores conectados (padrão).
  - **Monitor 1**, **Monitor 2**, ...: mantém o overlay apenas naquele monitor; o principal aparece identificado. A escolha é salva e reaplicada ao reiniciar. Se o monitor escolhido for desconectado, o aplicativo volta automaticamente para **Todos os monitores**.
- **Voz e IA**:
  - **Monitor de voz (comandos)**: ativa/desativa a escuta pelo microfone. Por padrão, diga o nome de chamada **"computador"** (ou "ok computador", "ei computador"); o app responde **"Aguardando o pedido."** e fica atento por ~18 s ao comando: "abrir bloco de notas", "abrir Google Chrome", "abrir Microsoft Edge", "que horas são" ou "perguntar para a IA". Também funciona em uma frase só: "computador abrir bloco de notas". **Nenhum comando é executado sem o nome de chamada ou sem essa janela de espera**, e para abrir apps é exigida a intenção de abrir ("abrir", "abra", "abre") junto ao nome do app — assim ruído, TV ou conversas não abrem navegadores sozinhos. Se nada for entendido ou ficar ocioso, o app volta silenciosamente a aguardar o nome de chamada (watchdog reaparelha o microfone a cada 60 s sem resultados). Para perguntas livres à IA, dizer "computador" → "perguntar para a IA" abre a caixa de texto se a fala não for capturada. O nome de chamada pode ser alterado em **Configurar voz e IA...**.
  - **Configurar voz e IA...**: ajusta o nome de chamada, provedor de IA, chave de API, endpoint e modelo. A chave fica salva localmente em `config.json`.
  - **Perguntar para a IA...**: abre uma caixa para digitar a pergunta; a resposta é falada. Também é possível perguntar por voz dizendo "computador" → "perguntar para a IA" → sua pergunta.
- **Falar a hora agora**: reproduz o anúncio na hora, para testar a voz sem esperar a próxima hora cheia.
- **Iniciar com o Windows**: marca/desmarca a inicialização automática. Quando ativado, o relógio abre junto com o Windows, já minimizado na bandeja, sem janela e sem pedir senha de administrador.
- **Fechar**: encerra o aplicativo por completo.
- Duplo clique no ícone da bandeja também executa **Abrir**.

O relógio fica atrás dos ícones da área de trabalho. Para vê-lo, minimize as janelas ou use `Win + D`. Ele não aparece sobre janelas abertas.

## Clima e privacidade

O clima usa os serviços gratuitos [Open-Meteo](https://open-meteo.com/) (previsão e pesquisa de cidades) e, quando a localização é automática, [ipwho.is](https://ipwho.is/) ou [ipapi.co](https://ipapi.co/) para estimar a cidade a partir do IP público.

- Nenhuma conta ou chave de API é necessária.
- Apenas latitude/longitude e o nome da cidade são enviados ao Open-Meteo.
- A localização automática pode errar a cidade; use **Clima → Definir cidade...** para corrigir.
- O clima e a previsão de 7 dias são atualizados a cada 20 minutos e também ao abrir o aplicativo.
- Sem internet, o widget mantém a última informação obtida e o restante do aplicativo continua funcionando.

## Fundo em vídeo: desempenho

O vídeo é decodificado pelo WPF e redesenhado a cerca de 15 quadros por segundo, com resolução interna limitada a 960×540 e ampliação suave para o tamanho do monitor. Isso mantém o consumo razoável em computadores modestos, mas **o fundo em vídeo consome mais CPU do que os demais modos**, especialmente com dois ou mais monitores, porque cada monitor tem seu próprio player.

- Formatos realmente suportados dependem dos codecs instalados no Windows. MP4/H.264 e WMV costumam funcionar; codecs exóticos podem falhar.
- Em caso de falha, o fundo gradiente é usado automaticamente e o erro é registrado em `%LOCALAPPDATA%\RelogioDesktop\erros.log`.
- Para menor consumo, prefira **Gradiente**, **Papel de parede do Windows** ou **Imagem personalizada**.

## Anúncio da hora

No início de cada hora (nos primeiros 10 segundos), o aplicativo fala a hora com a voz portuguesa do Windows:

- "Agora é meia-noite."
- "Agora é uma hora."
- "Agora são duas horas." … "Agora são vinte e três horas."
- "Agora é meio-dia."

Se nenhuma voz em português estiver instalada, ele usa a voz padrão do sistema. Para instalar outra voz, acesse **Configurações → Hora e idioma → Fala** no Windows.

Para testar sem esperar a hora cheia, use **Falar a hora agora** no menu da bandeja. O anúncio usa o mesmo caminho de voz do anúncio automático. Se a voz falhar, o motivo é registrado em `%LOCALAPPDATA%\RelogioDesktop\erros.log`.

## Configuração

As preferências ficam em:

```text
%LOCALAPPDATA%\RelogioDesktop\config.json
```

Exemplo:

```json
{
  "Version": 2,
  "BackgroundMode": "Gradient",
  "BackgroundPath": null,
  "WeatherLatitude": -22.9055645,
  "WeatherLongitude": -47.0608256,
  "WeatherCity": "Campinas, Sao Paulo",
  "ShowClock": true,
  "ShowWeather": true,
  "ShowSystem": true,
  "ShowMetrics": true,
  "SelectedMonitor": null,
  "VoiceCommandsEnabled": false,
  "AiEnabled": false,
  "AiProvider": "None",
  "AiApiKey": null,
  "AiEndpoint": null,
  "AiModel": "nvidia/nemotron-3.5-lightning-30b-a3b"
}
```

Os modos de fundo são `Gradient`, `WindowsWallpaper`, `Image` e `Video`. `SelectedMonitor` é o nome do dispositivo do monitor (por exemplo, `\\.\DISPLAY1`); `null` significa todos os monitores. `AiProvider` pode ser `None`, `Nvidia` ou `OpenAiCompatible`. O arquivo é criado/atualizado automaticamente pelas opções da bandeja. Para voltar às configurações originais, feche o aplicativo e apague esse arquivo.

### Chave NVIDIA NIM
1. Crie/entre na conta e gere a chave em **https://build.nvidia.com/settings/api-keys** (ou clique em *Get API Key* em qualquer modelo em https://build.nvidia.com/). A chave começa com `nvapi-`.
2. No app: bandeja → **Voz e IA → Configurar voz e IA...**:
   - Marque **Ativar modo IA para perguntas**;
   - Provedor: **NVIDIA NIM (build.nvidia.com)**;
   - Chave API: cole a chave `nvapi-...`;
   - Endpoint: `https://integrate.api.nvidia.com/v1` (o app completa `/chat/completions`);
   - Modelo: um **modelo de chat/instruct ativo**, por exemplo `nvidia/nemotron-3.5-lightning-30b-a3b` (confira a lista em https://build.nvidia.com/models).
3. Não use modelos de tradução/embedding (como `nvidia/riva-translate-4b-instruct-v2`) nem modelos descontinuados (como `meta/llama-3.1-8b-instruct`, encerrado em 2026-08-26): isso retorna 404/410.
4. A chave fica salva em texto puro em `config.json`; não compartilhe esse arquivo.

A inicialização automática não fica nesse arquivo: ela usa a chave do usuário no registro do Windows.

```text
HKCU\Software\Microsoft\Windows\CurrentVersion\Run
Valor: RelogioDesktop = "caminho\completo\RelogioDesktop.exe"
```

Se o executável for movido de pasta, o aplicativo atualiza esse caminho sozinho na próxima abertura. Para remover, use **Iniciar com o Windows** na bandeja (desmarca) ou apague o valor `RelogioDesktop` no registro.

## Observações técnicas

- O formulário é acoplado como janela filha do `WorkerW` do Explorer (a camada do papel de parede), usando `SetParent` e estilos `WS_CHILD`, `WS_EX_TRANSPARENT`, `WS_EX_TOOLWINDOW` e `WS_EX_NOACTIVATE`.
- Cada monitor ativo recebe uma janela própria, posicionada em coordenadas de tela convertidas para o cliente do `WorkerW`. O menu **Monitor** filtra a lista de janelas pelo nome do dispositivo (`Screen.DeviceName`) e cria/remove formulários dinamicamente.
- O uso de CPU é calculado por `GetSystemTimes`, comparando os tempos de ocioso/kernel/usuário entre amostras de 1 segundo.
- A memória usa `GlobalMemoryStatusEx`; a GPU usa os contadores de desempenho `GPU Engine` (categoria `Utilization Percentage`) como estimativa do uso total; a rede soma os contadores `GetIPStatistics` dos adaptadores ativos e calcula a diferença por segundo.
- O papel de parede por monitor é lido pela interface COM `IDesktopWallpaper`; o estilo vem do registro do Windows. A leitura é feita fora do `WM_PAINT`, porque chamadas COM não podem ser feitas durante o processamento síncrono de entrada.
- O vídeo usa `MediaPlayer` do WPF em um thread STA dedicado, renderiza cada quadro com `RenderTargetBitmap` e copia os pixels para um `Bitmap` GDI+ desenhado pelo WinForms.
- O clima usa `HttpClient` com tempo limite de 15 segundos e atualização a cada 20 minutos.
- A inicialização automática grava o caminho do executável na chave `Run` do usuário; se o Explorer ainda não estiver pronto no logon, o acoplamento é tentado novamente por até 30 segundos.
- A fala (saída) usa a API COM `SAPI.SpVoice`, em uma thread STA separada, sem pacotes NuGet. O reconhecimento (entrada) usa `Windows.Media.SpeechRecognition` (WinRT, mesmo motor do app VoiceNotepad) via `net8.0-windows10.0.19041.0`, com fallback para `System.Speech` (SAPI).
- O aplicativo usa instância única (mutex). Se já estiver aberto, exibe um aviso em vez de iniciar outra cópia.

## Solução de problemas

- **O relógio não aparece**: minimize as janelas ou pressione `Win + D`. Use **Abrir** no ícone da bandeja para reposicionar.
- **O relógio sumiu após reiniciar o Explorer**: use **Abrir** no ícone da bandeja para reacoplar.
- **O relógio aparece só em um monitor**: verifique **Monitor → Todos os monitores**. Se um monitor foi desconectado, a seleção volta automaticamente para todos.
- **O fundo personalizado não aparece**: confira se o arquivo ainda existe no caminho escolhido; use **Fundo → Remover fundo personalizado** para voltar ao papel de parede.
- **O vídeo não toca**: o codec pode não estar instalado. O aplicativo volta ao gradiente e registra o motivo no log. Teste um MP4/H.264.
- **Sem voz**: use **Falar a hora agora** na bandeja para testar. Verifique se há uma voz em português instalada, se o volume do sistema está ativo e se o dispositivo de saída correto está selecionado. Falhas de voz ficam registradas em `%LOCALAPPDATA%\RelogioDesktop\erros.log`.
- **Clima errado ou indisponível**: defina a cidade manualmente em **Clima → Definir cidade...** e verifique a conexão com a internet.
- **Não inicia com o Windows**: abra a bandeja e confira se **Iniciar com o Windows** está marcado. Se o executável foi movido, a opção é corrigida ao abrir o aplicativo; marque novamente se necessário.
- **Monitor de voz não responde**: confirme que há um microfone padrão no Windows, que **Voz e IA → Monitor de voz (comandos)** está marcado e que o pacote de Fala/Reconhecimento de fala do Windows está instalado para pt-BR (Configurações > Hora e idioma > Idioma e região > Português (Brasil) > Opções > Fala > Baixar). Fale de forma clara: "computador", espere "Aguardando o pedido." e depois diga "abrir bloco de notas" ou "abrir google chrome". O status aparece em balão na bandeja; reconhecimentos e falhas são registrados em `%LOCALAPPDATA%\RelogioDesktop\voz.log` e `erros.log`.
- **IA não responde**: verifique se **Voz e IA → Configurar voz e IA...** tem provedor, chave e modelo válidos. A chave não é fornecida pelo app; ela deve vir do seu provedor.
- **Erros**: consulte o log em `%LOCALAPPDATA%\RelogioDesktop\erros.log`.

## Estrutura

| Arquivo | Responsabilidade |
| --- | --- |
| `Program.cs` | Instância única, inicialização e log global de erros. |
| `TrayApplicationContext.cs` | Ciclo de vida, bandeja, menus de fundo/clima/widgets/monitor/inicialização e sincronização dos monitores. |
| `ClockModel.cs` | Hora, CPU, RAM, GPU, rede, clima e anúncio compartilhados entre os monitores. |
| `ClockForm.cs` | Desenho do relógio, fundo, clima e cartão de métricas. |
| `AppSettings.cs` | Leitura/gravação de `config.json`. |
| `DesktopHost.cs` | Descoberta do `WorkerW` e acoplamento ao papel de parede. |
| `DesktopWallpaper.cs` | Leitura do papel de parede por monitor e estilo do Windows. |
| `VideoBackground.cs` | Reprodução/renderização do vídeo de fundo via WPF. |
| `CityDialog.cs` | Diálogo de pesquisa e escolha da cidade do clima. |
| `WeatherService.cs` | Geocodificação, localização por IP, clima atual e previsão Open-Meteo. |
| `ForecastDialog.cs` | Janela com a previsão diária de 7 dias. |
| `NativeMethods.cs` | Declarações P/Invoke (janelas e memória). |
| `CpuSampler.cs` | Amostragem de CPU via `GetSystemTimes`. |
| `MemorySampler.cs` | Amostragem de RAM via `GlobalMemoryStatusEx`. |
| `GpuSampler.cs` | Amostragem de uso da GPU via contadores `GPU Engine`. |
| `SystemInfoSampler.cs` | Nome do computador, uptime, rede/IP e uso dos discos. |
| `DriveIoSampler.cs` | Leitura/gravação dos discos via contadores `LogicalDisk`. |
| `NetworkSampler.cs` | Amostragem de rede via `NetworkInterface`. |
| `HourlySpeaker.cs` | Anúncio da hora via SAPI. |
| `StartupRegistration.cs` | Ativação da inicialização automática com o Windows (registro do usuário). |
| `VoiceCommandMonitor.cs` | Escuta contínua de comandos e perguntas (WinRT/SAPI) e aciona ações/IA. |
| `VoiceCommandProcessor.cs` | Interpreta comandos locais (Bloco de Notas, Chrome, Edge, hora) e extrai perguntas. |
| `VoiceAiDialog.cs` | Configuração de voz/IA: provedor, endpoint, modelo e chave de API. |
| `AskAiDialog.cs` | Janela para fazer perguntas à IA por texto. |
| `AiResponder.cs` | Consulta a endpoint compatível OpenAI (NVIDIA NIM). |
| `AppLog.cs` | Registro de erros e eventos de voz em disco. |

## Licença

Distribuído sob a licença MIT. Consulte [LICENSE](LICENSE) para os termos completos.

## Compilação automática

O workflow [`.github/workflows/build.yml`](.github/workflows/build.yml) compila e publica o aplicativo a cada envio para a branch `main`. O executável fica disponível como artefato `relogio-desktop-win-x64` na aba **Actions** do GitHub.
