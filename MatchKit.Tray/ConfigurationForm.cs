using MatchKit.Core;
using System;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace MatchKit.Tray
{
    public partial class ConfigurationForm : Form
    {
        private readonly Icon _formIcon;

        public ConfigurationForm()
        {
            InitializeComponent();
            _formIcon = AppIconLoader.LoadFormIcon();
            Icon = _formIcon;
            Disposed += (_, _) => _formIcon.Dispose();
            LoadExistingConfiguration();
        }

        private void LoadExistingConfiguration()
        {
            ConfigData? config = ConfigurationService.LoadConfiguration();
            if (config != null)
            {
                txtWindowIdentifier.Text = config.WindowIdentifier;
                txtRegexPattern.Text = config.RegexPattern;
                txtUrlTemplate.Text = config.UrlTemplate ?? string.Empty;
                txtJsonKey.Text = config.JsonKey ?? string.Empty;
                txtHotkey.Text = config.Hotkey;
            }
        }

        private void btnSave_Click(object? sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtWindowIdentifier.Text) ||
                string.IsNullOrWhiteSpace(txtRegexPattern.Text) ||
                string.IsNullOrWhiteSpace(txtHotkey.Text))
            {
                MessageBox.Show("Window Identifier, Regex Pattern, and Hotkey are required.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try
            {
                _ = new Regex(txtRegexPattern.Text, RegexOptions.Multiline | RegexOptions.IgnoreCase, TextAutomationService.DefaultRegexTimeout);
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show($"Invalid Regex Pattern: {ex.Message}", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (!string.IsNullOrWhiteSpace(txtUrlTemplate.Text))
            {
                string sampleUrl = txtUrlTemplate.Text.Trim().Replace("$1", "test");
                if (!Uri.TryCreate(sampleUrl, UriKind.Absolute, out Uri? uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    MessageBox.Show("URL Template must be an absolute http:// or https:// URL.", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }

            HotkeyBinding parsedHotkey;
            try
            {
                parsedHotkey = HotkeyParser.Parse(txtHotkey.Text);
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show($"Invalid Hotkey format: {ex.Message}", "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            ConfigData config = new ConfigData
            {
                WindowIdentifier = txtWindowIdentifier.Text.Trim(),
                RegexPattern = txtRegexPattern.Text,
                UrlTemplate = txtUrlTemplate.Text.Trim(),
                JsonKey = txtJsonKey.Text.Trim(),
                Hotkey = parsedHotkey.ToDisplayString()
            };

            try
            {
                ConfigurationService.SaveConfiguration(config);
                MessageBox.Show("Configuration saved successfully!", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to save configuration: {ex.Message}\nPlease ensure the application has administrator privileges.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btnCancel_Click(object? sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }
}
