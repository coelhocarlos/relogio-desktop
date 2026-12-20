namespace RelogioDesktop;

internal sealed class AskAiDialog : Form
{
    private readonly TextBox _input;
    public string Question => _input.Text.Trim();

    public AskAiDialog()
    {
        Text = "Perguntar para a IA";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(560, 170);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);

        Controls.Add(new Label
        {
            AutoSize = false,
            Location = new Point(14, 14),
            Size = new Size(530, 40),
            Text = "Digite sua pergunta. A resposta será gerada pela IA configurada e falada no computador."
        });

        _input = new TextBox
        {
            Location = new Point(16, 60),
            Size = new Size(528, 28),
            PlaceholderText = "Ex.: Qual é a capital da França?"
        };

        var ok = new Button
        {
            Text = "Perguntar",
            DialogResult = DialogResult.OK,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Location = new Point(360, 120),
            Size = new Size(90, 30)
        };
        ok.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_input.Text))
            {
                MessageBox.Show(this, "Digite uma pergunta.", "Perguntar para a IA",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.None;
            }
        };

        var cancel = new Button
        {
            Text = "Cancelar",
            DialogResult = DialogResult.Cancel,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Location = new Point(458, 120),
            Size = new Size(84, 30)
        };

        Controls.Add(_input);
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;
    }
}
