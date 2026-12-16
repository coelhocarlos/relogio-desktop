using System.Globalization;

namespace RelogioDesktop;

/// <summary>
/// Mostra a previsão diária de 7 dias para a cidade selecionada.
/// </summary>
internal sealed class ForecastDialog : Form
{
    private readonly DataGridView _grid;
    private readonly Label _status;
    private readonly Button _refresh;
    private readonly Button _close;
    private readonly ClockModel _model;
    private WeatherInfo? _weather;

    public ForecastDialog(ClockModel model)
    {
        _model = model;
        _weather = model.Weather;

        Text = "Clima — previsão de 7 dias";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Font;
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        ClientSize = new Size(560, 360);
        MinimumSize = new Size(480, 300);

        _status = new Label
        {
            Location = new Point(16, 14),
            Size = new Size(430, 22),
            AutoEllipsis = true
        };

        _refresh = new Button
        {
            Text = "Atualizar",
            Location = new Point(452, 10),
            Size = new Size(92, 29)
        };
        _refresh.Click += (_, _) => RefreshForecast();

        _grid = new DataGridView
        {
            Location = new Point(16, 44),
            Size = new Size(528, 270),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            ReadOnly = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            BackgroundColor = Color.FromArgb(248, 250, 252),
            GridColor = Color.FromArgb(203, 213, 225)
        };

        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Dia",
            Width = 120,
            FillWeight = 30
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Tempo",
            Width = 120,
            FillWeight = 25
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Mínima",
            Width = 90,
            FillWeight = 20
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Máxima",
            Width = 90,
            FillWeight = 20
        });

        _close = new Button
        {
            Text = "Fechar",
            Location = new Point(452, 322),
            Size = new Size(92, 29),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            DialogResult = DialogResult.OK
        };

        CancelButton = _close;
        Controls.AddRange(new Control[] { _status, _refresh, _grid, _close });

        _model.Updated += OnModelUpdated;
        Shown += (_, _) => Populate();
    }

    private void OnModelUpdated(object? sender, EventArgs e)
    {
        if (IsDisposed)
        {
            return;
        }

        WeatherInfo? weather = _model.Weather;

        if (!ReferenceEquals(weather, _weather))
        {
            _weather = weather;
            Populate();
        }
        else
        {
            UpdateStatus();
        }
    }

    private void RefreshForecast()
    {
        _model.RefreshWeather();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (_model.Weather is { } weather)
        {
            string updated = weather.UpdatedAt.ToString("dd/MM HH:mm", CultureInfo.GetCultureInfo("pt-BR"));
            _status.Text = $"{weather.City} — atualizado em {updated}{_model.WeatherStatus}";
        }
        else
        {
            _status.Text = string.IsNullOrWhiteSpace(_model.WeatherStatus)
                ? "Carregando previsão..."
                : _model.WeatherStatus;
        }
    }

    private void Populate()
    {
        _grid.Rows.Clear();
        UpdateStatus();

        if (_weather is null)
        {
            return;
        }

        foreach (WeatherDay day in _weather.Days)
        {
            _grid.Rows.Add(
                day.Date.ToString("ddd, dd/MM", CultureInfo.GetCultureInfo("pt-BR")),
                DescribeWeather(day.Code),
                $"{Math.Round(day.Min):0} °C",
                $"{Math.Round(day.Max):0} °C");
        }
    }

    private static string DescribeWeather(int code) => code switch
    {
        0 => "Limpo",
        1 => "Predomínio de sol",
        2 => "Parcialmente nublado",
        3 => "Nublado",
        45 or 48 => "Neblina",
        51 or 53 or 55 or 56 or 57 => "Garoa",
        61 or 63 or 65 or 66 or 67 => "Chuva",
        71 or 73 or 75 or 77 => "Neve",
        80 or 81 or 82 => "Pancadas de chuva",
        85 or 86 => "Pancadas de neve",
        95 => "Trovoada",
        96 or 99 => "Trovoada com granizo",
        _ => "Variado"
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _model.Updated -= OnModelUpdated;
        }

        base.Dispose(disposing);
    }
}
