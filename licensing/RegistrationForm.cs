// The registration dialog, in WinForms.
//
// One dialog for every C# product in the estate, WinForms and WPF alike: a WPF
// application can show this by referencing System.Windows.Forms, which is far
// less work than maintaining two dialogs that must stay worded identically.
//
// Built in code rather than with a designer so it vendors as a single file.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace LicenseKit
{
    /// <summary>The dialog shown when the trial is over and no licence is present.</summary>
    public sealed class RegistrationForm : Form
    {
        private readonly LicenseClient _client;
        private readonly string _product;
        private readonly string _productUrl;
        private readonly string _repositoryUrl;
        private readonly string _supportEmail;

        private TextBox _email;
        private TextBox _key;
        private Label _message;
        private Button _activate;

        /// <summary>True when a licence was accepted and the program may carry on.</summary>
        /// <remarks>Not named Activated: Form already has an event by that name.</remarks>
        public bool WasActivated { get; private set; }

        private RegistrationForm(LicenseClient client, string product, string productUrl,
                                 string repositoryUrl, string supportEmail, string reason)
        {
            _client = client;
            _product = product;
            _productUrl = productUrl;
            _repositoryUrl = repositoryUrl;
            _supportEmail = supportEmail;
            Build(reason);
        }

        /// <summary>
        /// Show the dialog and block until the user activates or gives up.
        /// Returns true when the program may continue without a restart.
        /// </summary>
        public static bool Show(LicenseClient client, string product, string productUrl,
                                string repositoryUrl, string supportEmail, string reason)
        {
            using (var form = new RegistrationForm(client, product, productUrl,
                                                   repositoryUrl, supportEmail, reason))
            {
                form.ShowDialog();
                return form.WasActivated;
            }
        }

        private void Build(string reason)
        {
            Text = Strings.Render(Strings.Title, _product);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            // No close button: the two ways out are Activate and Exit, so a
            // stray click cannot leave the program half-started.
            ControlBox = false;
            ClientSize = new Size(520, 430);
            Font = SystemFonts.MessageBoxFont;

            var headline = new Label
            {
                Text = Strings.Render(Strings.ExpiredHeadline, _product),
                Font = new Font(Font.FontFamily, Font.Size + 1.5f, FontStyle.Bold),
                Location = new Point(20, 18),
                Size = new Size(480, 44),
            };

            var body = new Label
            {
                Text = Strings.Render(Strings.ExpiredBody, _product),
                Location = new Point(20, 64),
                Size = new Size(480, 56),
            };

            var emailLabel = new Label { Text = Strings.FieldEmail, Location = new Point(20, 128), Size = new Size(480, 18) };
            _email = new TextBox { Location = new Point(20, 148), Size = new Size(480, 24) };

            var keyLabel = new Label { Text = Strings.FieldKey, Location = new Point(20, 182), Size = new Size(480, 18) };
            _key = new TextBox { Location = new Point(20, 202), Size = new Size(480, 24) };

            var keyHint = new Label
            {
                Text = Strings.FieldKeyHint,
                ForeColor = SystemColors.GrayText,
                Location = new Point(20, 230),
                Size = new Size(480, 18),
            };

            var buy = Link(Strings.ButtonBuy, 20, 262, () => Open(_productUrl));
            var repo = Link(Strings.ButtonRepo, 130, 262, () => Open(_repositoryUrl));
            var offline = Link(Strings.ButtonOffline, 270, 262, ShowOffline);

            _message = new Label
            {
                Location = new Point(20, 292),
                Size = new Size(480, 52),
                ForeColor = Color.FromArgb(140, 47, 36),
            };
            if (!string.IsNullOrEmpty(reason))
                _message.Text = Strings.FailureFor(reason, _product);

            var exit = new Button
            {
                Text = Strings.ButtonExit,
                Location = new Point(20, 366),
                Size = new Size(110, 32),
            };
            exit.Click += (s, e) => { WasActivated = false; Close(); };

            _activate = new Button
            {
                Text = Strings.ButtonActivate,
                Location = new Point(390, 366),
                Size = new Size(110, 32),
            };
            _activate.Click += (s, e) => TryActivate();

            AcceptButton = _activate;
            Controls.AddRange(new Control[]
            {
                headline, body, emailLabel, _email, keyLabel, _key, keyHint,
                buy, repo, offline, _message, exit, _activate,
            });
        }

        private LinkLabel Link(string text, int x, int y, Action action)
        {
            var link = new LinkLabel
            {
                Text = text,
                Location = new Point(x, y),
                AutoSize = true,
            };
            link.LinkClicked += (s, e) => action();
            return link;
        }

        private static void Open(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
            try { Process.Start(url); } catch (Exception) { /* no browser: nothing to do */ }
        }

        private void TryActivate()
        {
            var email = _email.Text.Trim();
            var key = _key.Text.Trim();
            if (email.Length == 0 || key.Length == 0)
            {
                Fail(Strings.OfflineNeedKey);
                return;
            }

            _activate.Enabled = false;
            _message.ForeColor = SystemColors.ControlText;
            _message.Text = Strings.ActivationWorking;
            Application.DoEvents();

            bool ok;
            try { ok = _client.Activate(key, email); }
            catch (Exception) { ok = false; }

            if (ok)
            {
                _message.Text = Strings.Render(Strings.ActivationOk, _product);
                WasActivated = true;
                Close();
                return;
            }

            var result = LicenseVerifier.Verify(key, _client.Config.PublicKey,
                                                _client.Config.ProductCode, email);
            _activate.Enabled = true;
            Fail(Strings.FailureFor(result.Valid ? "no_slots" : result.Reason, _product));
        }

        private void Fail(string text)
        {
            _message.ForeColor = Color.FromArgb(140, 47, 36);
            _message.Text = text;
        }

        private void ShowOffline()
        {
            var email = _email.Text.Trim();
            var key = _key.Text.Trim();
            if (email.Length == 0 || key.Length == 0)
            {
                Fail(Strings.OfflineNeedKey);
                return;
            }

            string challenge;
            try { challenge = _client.OfflineChallenge(key, email); }
            catch (InvalidOperationException exception)
            {
                Fail(Strings.FailureFor(exception.Message, _product));
                return;
            }

            using (var form = new OfflineForm(_client, _product, _supportEmail, challenge))
            {
                form.ShowDialog(this);
                if (!form.WasActivated) return;
                WasActivated = true;
                Close();
            }
        }
    }

    /// <summary>The offline activation step: show a challenge, take a response.</summary>
    internal sealed class OfflineForm : Form
    {
        private readonly LicenseClient _client;
        private readonly string _product;
        private TextBox _response;
        private Label _message;

        public bool WasActivated { get; private set; }

        public OfflineForm(LicenseClient client, string product, string supportEmail, string challenge)
        {
            _client = client;
            _product = product;

            Text = Strings.OfflineTitle;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(520, 330);
            Font = SystemFonts.MessageBoxFont;

            var body = new Label
            {
                Text = Strings.Render(Strings.OfflineBody, product, "support", supportEmail),
                Location = new Point(20, 18),
                Size = new Size(480, 56),
            };

            var challengeLabel = new Label
            {
                Text = Strings.OfflineFieldChallenge,
                Location = new Point(20, 82),
                Size = new Size(480, 18),
            };
            var challengeBox = new TextBox
            {
                Text = challenge,
                Location = new Point(20, 102),
                Size = new Size(480, 70),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font(FontFamily.GenericMonospace, Font.Size),
            };

            var responseLabel = new Label
            {
                Text = Strings.OfflineFieldResponse,
                Location = new Point(20, 182),
                Size = new Size(480, 18),
            };
            _response = new TextBox
            {
                Location = new Point(20, 202),
                Size = new Size(480, 46),
                Multiline = true,
            };

            _message = new Label { Location = new Point(20, 252), Size = new Size(480, 20) };

            var back = new Button { Text = "Back", Location = new Point(20, 280), Size = new Size(110, 32) };
            back.Click += (s, e) => Close();

            var apply = new Button
            {
                Text = Strings.ButtonActivate,
                Location = new Point(390, 280),
                Size = new Size(110, 32),
            };
            apply.Click += (s, e) => Apply();

            AcceptButton = apply;
            Controls.AddRange(new Control[]
            {
                body, challengeLabel, challengeBox, responseLabel, _response, _message, back, apply,
            });
        }

        private void Apply()
        {
            var text = _response.Text.Trim();
            if (text.Length == 0) return;
            if (_client.OfflineActivate(text))
            {
                WasActivated = true;
                Close();
                return;
            }
            _message.ForeColor = Color.FromArgb(140, 47, 36);
            _message.Text = Strings.FailureFor("bad_signature", _product);
        }
    }
}
