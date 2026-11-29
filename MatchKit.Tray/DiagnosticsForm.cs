using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MatchKit.Tray
{
    internal sealed class DiagnosticsForm : Form
    {
        private readonly TextBox _txtReport;
        private readonly Button _btnCopy;
        private readonly Button _btnClose;
        private readonly Icon _formIcon;
        private readonly Font _reportFont;

        public DiagnosticsForm(string reportText)
        {
            _formIcon = AppIconLoader.LoadFormIcon();
            _reportFont = new Font("Consolas", 9.5f, FontStyle.Regular);

            Text = "MatchKit Diagnostics";
            Icon = _formIcon;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(560, 340);
            ClientSize = new Size(680, 400);

            _txtReport = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = _reportFont,
                Text = reportText,
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                Location = new Point(12, 12),
                Size = new Size(656, 336)
            };

            _btnCopy = new Button
            {
                Text = "Copy to Clipboard",
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                Size = new Size(130, 28),
                Location = new Point(448, 360)
            };
            _btnCopy.Click += OnCopyClick;

            _btnClose = new Button
            {
                Text = "Close",
                DialogResult = DialogResult.OK,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                Size = new Size(80, 28),
                Location = new Point(588, 360)
            };

            AcceptButton = _btnClose;
            CancelButton = _btnClose;

            Controls.Add(_txtReport);
            Controls.Add(_btnCopy);
            Controls.Add(_btnClose);
        }

        private void OnCopyClick(object? sender, EventArgs e)
        {
            try
            {
                if (!string.IsNullOrEmpty(_txtReport.Text))
                {
                    Clipboard.SetText(_txtReport.Text);
                    _btnCopy.Text = "Copied";
                }
            }
            catch (ExternalException)
            {
                MessageBox.Show(
                    "Unable to access the Windows clipboard right now. You can select and copy the text manually.",
                    "Clipboard Busy",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _reportFont.Dispose();
                _formIcon.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
