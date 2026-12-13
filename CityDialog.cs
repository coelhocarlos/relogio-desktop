namespace RelogioDesktop;

/// <summary>
/// Pequeno diálogo para pesquisar e escolher a cidade usada pelo widget de clima.
/// </summary>
internal sealed class CityDialog : Form
{
    private readonly WeatherService _weather = new();
    private readonly TextBox _query;
    private readonly Button _search;
    private readonly ListBox _results;
    private readonly Label _status;
    private readonly Button _ok;
    private readonly Button _cancel;

    private CancellationTokenSource? _searchRequest;

    public CityDialog()
    {
        Text = "Clima — escolher cidade";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Font;
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        ClientSize = new Size(468, 326);

        var hint = new Label
        {
            Text = "Digite o nome da cidade e clique em Buscar:",
            Location = new Point(16, 14),
            Size = new Size(432, 22)
        };

        _query = new TextBox
        {
            Location = new Point(16, 40),
            Size = new Size(330, 27),
            PlaceholderText = "Ex.: Campinas, São Paulo, Lisboa..."
        };
        _query.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                _ = SearchAsync();
            }
        };

        _search = new Button
        {
            Text = "Buscar",
            Location = new Point(354, 39),
            Size = new Size(90, 29)
        };
        _search.Click += (_, _) => _ = SearchAsync();

        _results = new ListBox
        {
            Location = new Point(16, 82),
            Size = new Size(428, 158),
            IntegralHeight = false,
            DisplayMember = nameof(WeatherLocation.DisplayName)
        };
        _results.DoubleClick += (_, _) => ConfirmSelection();

        _status = new Label
        {
            Text = "A localização automática usa seu IP para estimar a cidade.",
            Location = new Point(16, 248),
            Size = new Size(428, 20),
            ForeColor = SystemColors.GrayText
        };

        _ok = new Button
        {
            Text = "Usar cidade",
            Location = new Point(250, 278),
            Size = new Size(106, 32),
            Enabled = false
        };
        _ok.Click += (_, _) => ConfirmSelection();

        _cancel = new Button
        {
            Text = "Cancelar",
            Location = new Point(364, 278),
            Size = new Size(80, 32),
            DialogResult = DialogResult.Cancel
        };

        CancelButton = _cancel;
        Controls.AddRange(new Control[] { hint, _query, _search, _results, _status, _ok, _cancel });

        _results.SelectedIndexChanged += (_, _) =>
        {
            _ok.Enabled = _results.SelectedItem is WeatherLocation;
        };

        Shown += (_, _) => _query.Focus();
    }

    public WeatherLocation? SelectedLocation { get; private set; }

    private async Task SearchAsync()
    {
        string query = _query.Text.Trim();

        if (query.Length == 0)
        {
            _query.Focus();
            return;
        }

        _searchRequest?.Cancel();
        _searchRequest?.Dispose();
        _searchRequest = new CancellationTokenSource();
        CancellationToken token = _searchRequest.Token;

        _search.Enabled = false;
        _status.Text = "Buscando...";
        _ok.Enabled = false;

        try
        {
            IReadOnlyList<WeatherLocation> locations =
                await _weather.SearchCitiesAsync(query, token);

            if (token.IsCancellationRequested || IsDisposed)
            {
                return;
            }

            _results.BeginUpdate();
            try
            {
                _results.Items.Clear();

                foreach (WeatherLocation location in locations)
                {
                    _results.Items.Add(location);
                }
            }
            finally
            {
                _results.EndUpdate();
            }

            if (locations.Count > 0)
            {
                _results.SelectedIndex = 0;
                _status.Text = locations.Count == 1
                    ? "1 cidade encontrada."
                    : $"{locations.Count} cidades encontradas.";
            }
            else
            {
                _status.Text = "Nenhuma cidade encontrada. Tente outro nome.";
            }
        }
        catch (OperationCanceledException)
        {
            // Uma busca mais nova substituiu esta.
        }
        catch (Exception ex)
        {
            AppLog.Error("Buscar cidade do clima", ex);

            if (!IsDisposed)
            {
                _status.Text = "Não foi possível buscar. Verifique a conexão com a internet.";
            }
        }
        finally
        {
            if (!IsDisposed && !token.IsCancellationRequested)
            {
                _search.Enabled = true;
            }
        }
    }

    private void ConfirmSelection()
    {
        if (_results.SelectedItem is not WeatherLocation location)
        {
            return;
        }

        SelectedLocation = location;
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _searchRequest?.Cancel();
            _searchRequest?.Dispose();
            _searchRequest = null;
        }

        base.Dispose(disposing);
    }
}
