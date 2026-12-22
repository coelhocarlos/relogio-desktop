namespace RelogioDesktop;

internal sealed class VoiceAiDialog : Form
{
    private readonly AppSettings _settings;
    private readonly CheckBox _voiceEnabled;
    private readonly CheckBox _aiEnabled;
    private readonly ComboBox _provider;
    private readonly TextBox _apiKey;
    private readonly TextBox _endpoint;
    private readonly TextBox _model;
    private readonly CheckBox _showKey;

    public VoiceAiDialog(AppSettings settings)
    {
        _settings = settings;

        Text = "Voz e IA";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(620, 390);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);

        var info = new Label
        {
            AutoSize = false,
            Location = new Point(16, 14),
            Size = new Size(588, 54),
            Text = "Monitor de voz (Windows Speech Recognition): diga \"abrir bloco de notas\", \"abrir Google Chrome\" ou \"abrir Microsoft Edge\".\n" +
                   "Para perguntas, ative a IA e configure uma chave (NVIDIA NIM ou endpoint compatível OpenAI)."
        };

        _voiceEnabled = new CheckBox
        {
            AutoSize = true,
            Location = new Point(18, 78),
            Text = "Ativar monitor de voz (microfone)",
            Checked = settings.VoiceCommandsEnabled
        };

        _aiEnabled = new CheckBox
        {
            AutoSize = true,
            Location = new Point(18, 106),
            Text = "Ativar modo IA para perguntas",
            Checked = settings.AiEnabled
        };

        var providerLabel = new Label { AutoSize = true, Location = new Point(18, 142), Text = "Provedor:" };
        _provider = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(120, 138),
            Size = new Size(280, 28)
        };
        _provider.Items.AddRange(new object[] { "Desativado", "NVIDIA NIM (build.nvidia.com)", "Compatível OpenAI (endpoint customizado)" });
        _provider.SelectedIndex = settings.AiProvider switch
        {
            AiProviderKind.Nvidia => 1,
            AiProviderKind.OpenAiCompatible => 2,
            _ => 0
        };

        var keyLabel = new Label { AutoSize = true, Location = new Point(18, 180), Text = "Chave API:" };
        _apiKey = new TextBox
        {
            Location = new Point(120, 176),
            Size = new Size(470, 28),
            Text = settings.AiApiKey ?? string.Empty,
            UseSystemPasswordChar = true
        };

        _showKey = new CheckBox
        {
            AutoSize = true,
            Location = new Point(120, 208),
            Text = "Mostrar chave"
        };
        _showKey.CheckedChanged += (_, _) => _apiKey.UseSystemPasswordChar = !_showKey.Checked;

        var endpointLabel = new Label { AutoSize = true, Location = new Point(18, 242), Text = "Endpoint:" };
        _endpoint = new TextBox
        {
            Location = new Point(120, 238),
            Size = new Size(470, 28),
            Text = settings.AiEndpoint ?? string.Empty,
            PlaceholderText = "https://integrate.api.nvidia.com/v1/chat/completions"
        };

        var modelLabel = new Label { AutoSize = true, Location = new Point(18, 278), Text = "Modelo:" };
        _model = new TextBox
        {
            Location = new Point(120, 274),
            Size = new Size(470, 28),
            Text = settings.AiModel ?? "nvidia/nemotron-3.5-lightning-30b-a3b",
            PlaceholderText = "nvidia/nemotron-3.5-lightning-30b-a3b"
        };

        var hint = new Label
        {
            AutoSize = false,
            Location = new Point(120, 308),
            Size = new Size(470, 34),
            ForeColor = Color.DimGray,
            Text = "Chave: https://build.nvidia.com/settings/api-keys | Endpoint: https://integrate.api.nvidia.com/v1 | Modelo de chat ativo (não use riva-translate)."
        };

        var save = new Button
        {
            Text = "Salvar",
            DialogResult = DialogResult.OK,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Location = new Point(414, 346),
            Size = new Size(84, 30)
        };
        save.Click += (_, _) => Apply();

        var cancel = new Button
        {
            Text = "Cancelar",
            DialogResult = DialogResult.Cancel,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Location = new Point(506, 346),
            Size = new Size(84, 30)
        };

        Controls.Add(info);
        Controls.Add(_voiceEnabled);
        Controls.Add(_aiEnabled);
        Controls.Add(providerLabel);
        Controls.Add(_provider);
        Controls.Add(keyLabel);
        Controls.Add(_apiKey);
        Controls.Add(_showKey);
        Controls.Add(endpointLabel);
        Controls.Add(_endpoint);
        Controls.Add(modelLabel);
        Controls.Add(_model);
        Controls.Add(hint);
        Controls.Add(save);
        Controls.Add(cancel);

        AcceptButton = save;
        CancelButton = cancel;
    }

    private void Apply()
    {
        _settings.VoiceCommandsEnabled = _voiceEnabled.Checked;
        _settings.AiEnabled = _aiEnabled.Checked;
        _settings.AiProvider = _provider.SelectedIndex switch
        {
            1 => AiProviderKind.Nvidia,
            2 => AiProviderKind.OpenAiCompatible,
            _ => AiProviderKind.None
        };
        _settings.AiApiKey = string.IsNullOrWhiteSpace(_apiKey.Text) ? null : _apiKey.Text.Trim();
        _settings.AiEndpoint = string.IsNullOrWhiteSpace(_endpoint.Text) ? null : _endpoint.Text.Trim();
        _settings.AiModel = string.IsNullOrWhiteSpace(_model.Text) ? null : _model.Text.Trim();
        _settings.Save();
    }
}
