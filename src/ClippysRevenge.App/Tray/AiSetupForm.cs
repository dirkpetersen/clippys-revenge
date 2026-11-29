using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ClippysRevenge.Core;
using Microsoft.Extensions.Logging;

namespace ClippysRevenge.App.Tray;

/// <summary>What the AI setup window needs from the app (SPEC 28.8). Built by Program only; no delegate returns a key.</summary>
internal sealed record AiSetupServices(
    Func<AiKeyState> KeyState,                                   // AiKeyStates.Read(store.LoadApiKey, envKey)
    Action<string?> SaveApiKey,                                  // the same delegate as AiSettingsServices.SaveApiKey
    Action StoreEnvironmentKey,                                  // the same delegate as AiSettingsServices.StoreEnvironmentKey
    Func<AiBackend, IReadOnlyList<SettingsError>?> ChooseBackend, // toggler.EditAi(ai => { ai.ChooseBackend(b); return true; })
    Func<ApiKeyOrigin, CancellationToken, Task<ModelStatus>> CheckKey,
    Func<ClaudeCliCommand?> FindClaude,                          // ClaudeCliLocator.Default.Find(settings.AiDrafting.ClaudeCliPath)
    Func<CancellationToken, Task<ModelStatus>> CheckClaudeCode,
    Func<AiSource> ChosenSource,                                 // modelSwitch.ChooseSource
    Func<bool> DraftsOn,                                         // settings.AiDrafting.Enabled
    Action TurnOnDrafts,                                         // TrayApp.TurnOnAiDrafts (only called while off)
    Action<string> ShellOpen,                                    // TrayApp.ShellOpen
    ILogger? Log = null);

/// <summary>The three-page AI setup window (SPEC 28.8): API key, Claude Code, Done. Changes nothing when closed early.</summary>
internal sealed class AiSetupForm : Form
{
    private readonly AiSetupServices _s;
    private readonly CancellationTokenSource _cts = new();
    private readonly Font _bold;

    private readonly Panel _pKey = new() { Dock = DockStyle.Fill };
    private readonly Panel _pClaude = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Panel _pDone = new() { Dock = DockStyle.Fill, Visible = false };

    // Page ApiKey
    private readonly Label _keyMessage = new() { AutoSize = false };
    private readonly Label _keyBoxLabel = new() { AutoSize = false };
    private readonly TextBox _keyBox = new() { PasswordChar = '*' };
    private readonly Button _btnSave = new() { Text = AiSetupTexts.SaveKeyButton, Enabled = false };
    private readonly Button _btnStoreEnv = new() { Text = AiSetupTexts.StoreEnvButton, Visible = false };
    private readonly Button _btnUse = new() { Text = AiSetupTexts.UseSavedButton, Visible = false };
    private readonly Button _btnCheck = new() { Text = AiSetupTexts.CheckButton, Enabled = false };
    private readonly Label _keyStatus = new() { AutoSize = false };
    private readonly Button _btnDecline = new() { Text = AiSetupTexts.DeclineButton };
    private readonly Button _btnKeyNext = new() { Text = AiSetupTexts.NextButton, Enabled = false };

    // Page ClaudeCode
    private readonly Label _claudeStatus = new() { AutoSize = false };
    private readonly TextBox _cmdBox = new() { ReadOnly = true, Text = AiSetupTexts.InstallCommand, Visible = false };
    private readonly Button _btnCopy = new() { Text = AiSetupTexts.CopyButton, Visible = false };
    private readonly Button _btnInstall = new() { Text = AiSetupTexts.InstallButton, Visible = false };
    private readonly Button _btnSignIn = new() { Text = AiSetupTexts.SignInButton, Visible = false };
    private readonly Label _claudeNote = new() { AutoSize = false, ForeColor = SystemColors.GrayText };
    private readonly Button _btnRecheck = new() { Text = AiSetupTexts.RecheckButton };
    private readonly Button _btnBack = new() { Text = AiSetupTexts.BackButton };
    private readonly Button _btnClaudeNext = new() { Text = AiSetupTexts.NextButton };
    private readonly LinkLabel _guide = new() { Text = AiSetupTexts.SetupGuideText, AutoSize = true };

    // Page Done
    private readonly Label _doneText = new() { AutoSize = false };
    private readonly Button _btnTurnOn = new() { Text = AiSetupTexts.TurnOnButton, Visible = false };
    private readonly Button _btnClose = new() { Text = AiSetupTexts.CloseButton };

    private AiSetupPage _page = AiSetupPage.ApiKey;
    private AiKeyPageView? _keyView;
    private ClaudeCliCommand? _found;
    private bool _keySaved, _claudeReady, _claudeChecked, _busy;
    private int _claudeGen;

    public AiSetupForm(AiSetupServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _s = services;

        Text = AiSetupTexts.Title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        ClientSize = new Size(640, 420);
        _bold = new Font(Font, FontStyle.Bold);

        BuildKeyPage();
        BuildClaudePage();
        BuildDonePage();
        Controls.AddRange([_pKey, _pClaude, _pDone]);

        Load += (_, _) => Fire(() => ShowPageAsync(AiSetupPage.ApiKey));
        Activated += (_, _) =>
        {
            if (_page == AiSetupPage.Done) Fire(RefreshDoneAsync);
        };
        FormClosing += (_, _) => _cts.Cancel();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cts.Cancel();
            _cts.Dispose();
            _bold.Dispose();
        }
        base.Dispose(disposing);
    }

    // ---- layout ----

    private Label Header(Panel p, string text)
    {
        var l = new Label { Text = text, Font = _bold, AutoSize = false };
        l.SetBounds(16, 12, 600, 22);
        p.Controls.Add(l);
        return l;
    }

    private static void Put(Panel p, Control c, int x, int y, int w, int h)
    {
        c.SetBounds(x, y, w, h);
        p.Controls.Add(c);
    }

    private void BuildKeyPage()
    {
        Header(_pKey, AiSetupTexts.KeyHeader);
        Put(_pKey, new Label { Text = AiSetupTexts.KeyIntro, AutoSize = false }, 16, 40, 604, 40);
        Put(_pKey, _keyMessage, 16, 86, 604, 40);
        Put(_pKey, _keyBoxLabel, 16, 130, 400, 18);
        Put(_pKey, _keyBox, 16, 152, 330, 24);
        Put(_pKey, _btnSave, 354, 150, 100, 28);
        Put(_pKey, _btnStoreEnv, 16, 186, 180, 28);
        Put(_pKey, _btnUse, 204, 186, 120, 28);
        Put(_pKey, _btnCheck, 332, 186, 80, 28);
        Put(_pKey, _keyStatus, 16, 224, 604, 40);
        Put(_pKey, new Label { Text = AiSetupTexts.BillingNote, AutoSize = false, ForeColor = SystemColors.GrayText }, 16, 270, 604, 36);
        Put(_pKey, _btnDecline, 16, 376, 240, 30);
        Put(_pKey, _btnKeyNext, 520, 376, 100, 30);

        _keyBox.Enter += (_, _) => _keyBox.SelectAll();
        _keyBox.GotFocus += (_, _) => _keyBox.SelectAll();
        _keyBox.TextChanged += (_, _) => ApplyButtons();
        // A saved-key placeholder must never end up inside a key: clear it before anything is typed or pasted.
        _keyBox.MouseDown += (_, _) => { if (ApiKeyField.Placeholder == _keyBox.Text) _keyBox.Text = ""; };
        _keyBox.KeyPress += (_, e) => { if (!char.IsControl(e.KeyChar) && ApiKeyField.Placeholder == _keyBox.Text) _keyBox.Text = ""; };
        _keyBox.KeyDown += (_, e) =>
        {
            if ((ApiKeyField.Placeholder == _keyBox.Text) && ((e.Control && e.KeyCode == Keys.V) || (e.Shift && e.KeyCode == Keys.Insert)))
                _keyBox.Text = "";
        };
        _btnSave.Click += (_, _) => Fire(() => Busy(SaveKeyAsync));
        _btnStoreEnv.Click += (_, _) => Fire(() => Busy(StoreEnvironmentKeyAsync));
        _btnUse.Click += (_, _) => Fire(() => Busy(UseSavedKeyAsync));
        _btnCheck.Click += (_, _) => Fire(() => Busy(() => CheckKeyAsync(_keyView?.CheckOrigin)));
        _btnDecline.Click += (_, _) => Fire(() => Busy(DeclineAsync));
        _btnKeyNext.Click += (_, _) => Fire(() => ShowPageAsync(AiSetupPage.Done));
    }

    private void BuildClaudePage()
    {
        Header(_pClaude, AiSetupTexts.ClaudeHeader);
        Put(_pClaude, new Label { Text = AiSetupTexts.ClaudeIntro, AutoSize = false }, 16, 40, 604, 60);
        Put(_pClaude, _claudeStatus, 16, 108, 604, 36);
        Put(_pClaude, _cmdBox, 16, 150, 500, 24);
        Put(_pClaude, _btnCopy, 524, 148, 96, 28);
        Put(_pClaude, _btnInstall, 16, 186, 200, 30);
        Put(_pClaude, _btnSignIn, 16, 186, 200, 30);
        Put(_pClaude, _claudeNote, 16, 226, 604, 60);
        Put(_pClaude, _btnRecheck, 16, 292, 100, 28);
        Put(_pClaude, _guide, 16, 332, 300, 20);
        Put(_pClaude, _btnBack, 16, 376, 100, 30);
        Put(_pClaude, _btnClaudeNext, 520, 376, 100, 30);

        _btnRecheck.Click += (_, _) => Fire(() => Busy(RecheckClaudeAsync));
        _btnBack.Click += (_, _) => Fire(() => ShowPageAsync(AiSetupPage.ApiKey));
        _btnClaudeNext.Click += (_, _) => Fire(() => ShowPageAsync(AiSetupPage.Done));
        _guide.LinkClicked += (_, _) =>
        {
            try
            {
                _s.ShellOpen(AiSetupTexts.SetupGuideUrl);
            }
            catch (Exception)
            {
                SetClaudeStatus(AiSetupTexts.SetupGuideText + ": " + AiSetupTexts.SetupGuideUrl, false);
            }
        };
        _btnCopy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(AiSetupTexts.InstallCommand);
            }
            catch (ExternalException)
            {
                // Clipboard busy: the command is visible in the box to copy by hand.
            }
        };
        _btnSignIn.Click += (_, _) =>
        {
            _s.Log?.LogInformation("AI setup: {Action}.", "SignIn");
            if (_found is null || !ClaudeSetupLauncher.StartSignIn(_found))
                SetClaudeStatus(AiSetupTexts.SignInFailed, false);
        };
        _btnInstall.Click += (_, _) =>
        {
            _s.Log?.LogInformation("AI setup: {Action}.", "Install");
            if (!ClaudeSetupLauncher.StartInstaller())
                SetClaudeStatus(AiSetupTexts.InstallFailed, false);
        };
    }

    private void BuildDonePage()
    {
        Header(_pDone, AiSetupTexts.DoneHeader);
        Put(_pDone, _doneText, 16, 48, 604, 130);
        Put(_pDone, _btnTurnOn, 16, 190, 200, 30);
        Put(_pDone, _btnClose, 520, 376, 100, 30);
        _btnClose.Click += (_, _) => Close();
        _btnTurnOn.Click += (_, _) =>
        {
            try
            {
                _s.TurnOnDrafts();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                _doneText.Text = AiMenuTexts.ToggleFailed(ex.Message);
                return;
            }
            Fire(RefreshDoneAsync);
        };
    }

    // ---- plumbing ----

    /// <summary>Runs an async UI action; nothing escapes (an async void handler would crash the app).</summary>
    private async void Fire(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception)
        {
            // Every action reports its own failures; this only keeps the process alive.
        }
    }

    /// <summary>One action at a time; the buttons are off while it runs.</summary>
    private async Task Busy(Func<Task> action)
    {
        if (_busy || IsDisposed) return;
        _busy = true;
        ApplyButtons();
        try
        {
            await action();
        }
        finally
        {
            _busy = false;
            if (!IsDisposed) ApplyButtons();
        }
    }

    private void ApplyButtons()
    {
        var idle = !_busy;
        _btnSave.Enabled = idle && ApiKeyField.Decide(_keyBox.Text, _keySaved) == ApiKeyFieldAction.Save;
        _btnStoreEnv.Enabled = idle;
        _btnUse.Enabled = idle;
        _btnCheck.Enabled = idle && _keyView?.CheckEnabled == true;
        _btnDecline.Enabled = idle;
        _btnKeyNext.Enabled = idle && _keyView?.NextEnabled == true;
        _btnCopy.Enabled = idle;
        _btnInstall.Enabled = idle;
        _btnSignIn.Enabled = idle;
        _btnRecheck.Enabled = idle;
        _btnBack.Enabled = idle;
        _btnClaudeNext.Enabled = idle;
        _btnTurnOn.Enabled = idle;
    }

    private async Task ShowPageAsync(AiSetupPage page)
    {
        if (IsDisposed) return;
        _page = page;
        _pKey.Visible = page == AiSetupPage.ApiKey;
        _pClaude.Visible = page == AiSetupPage.ClaudeCode;
        _pDone.Visible = page == AiSetupPage.Done;
        switch (page)
        {
            case AiSetupPage.ApiKey:
                await RefreshKeyPageAsync();
                break;
            case AiSetupPage.ClaudeCode:
                await Busy(RecheckClaudeAsync);
                break;
            default:
                await RefreshDoneAsync();
                break;
        }
    }

    private void Log(string action) => _s.Log?.LogInformation("AI setup: {Action}.", action);

    // ---- page ApiKey ----

    private async Task RefreshKeyPageAsync()
    {
        AiKeyState state;
        try
        {
            state = await Task.Run(_s.KeyState);
        }
        catch (Exception)
        {
            return;
        }
        if (IsDisposed) return;
        _keySaved = state.KeySaved;
        var view = AiSetupFlow.KeyPage(state);
        _keyView = view;
        _keyMessage.Text = view.Message;
        _btnStoreEnv.Visible = view.ShowStoreEnvironmentKey;
        _btnUse.Visible = view.ShowUseSavedKey;
        _keyBoxLabel.Text = view.KeyBoxLabel;
        // Never overwrite a key the user is typing.
        if (ApiKeyField.Decide(_keyBox.Text, true) != ApiKeyFieldAction.Save)
            _keyBox.Text = view.KeyBoxText;
        ApplyButtons();
    }

    private void SetKeyStatus(string text, bool? ready)
    {
        _keyStatus.Text = text;
        _keyStatus.ForeColor = ready switch
        {
            true => Color.DarkGreen,
            false => Color.Firebrick,
            _ => SystemColors.ControlText,
        };
    }

    private void SetClaudeStatus(string text, bool? ready)
    {
        _claudeStatus.Text = text;
        _claudeStatus.ForeColor = ready switch
        {
            true => Color.DarkGreen,
            false => Color.Firebrick,
            _ => SystemColors.ControlText,
        };
    }

    /// <summary>True when Auto was chosen; otherwise the reason is in the key status line.</summary>
    private async Task<bool> ChooseAsync(AiBackend backend)
    {
        try
        {
            var errors = await Task.Run(() => _s.ChooseBackend(backend));
            if (IsDisposed) return false;
            if (errors is { Count: > 0 })
            {
                SetKeyStatus(errors[0].Message, false);
                return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!IsDisposed) SetKeyStatus(AiMenuTexts.ToggleFailed(ex.Message), false);
            return false;
        }
        catch (Exception)
        {
            if (!IsDisposed) SetKeyStatus(AiMenuTexts.ToggleFailed("something went wrong"), false);
            return false;
        }
    }

    private static string SaveFailedText(Exception ex) => ex switch
    {
        InvalidOperationException => ex.Message,   // AiSetupTexts.EnvGone
        ArgumentException or IOException or UnauthorizedAccessException or CryptographicException => AiTabTexts.KeySaveFailed(ex.Message),
        _ => AiTabTexts.KeySaveFailed("something went wrong"),
    };

    private async Task SaveKeyAsync()
    {
        if (ApiKeyField.Decide(_keyBox.Text, _keySaved) != ApiKeyFieldAction.Save) return;
        var text = _keyBox.Text;
        _keyBox.Text = "";
        Log("SaveKey");
        try
        {
            await Task.Run(() => _s.SaveApiKey(text));
        }
        catch (Exception ex)
        {
            text = "";
            if (!IsDisposed) SetKeyStatus(SaveFailedText(ex), false);
            return;
        }
        text = "";
        await AfterKeySavedAsync();
    }

    private async Task StoreEnvironmentKeyAsync()
    {
        Log("StoreEnvironmentKey");
        try
        {
            await Task.Run(_s.StoreEnvironmentKey);
        }
        catch (Exception ex)
        {
            if (!IsDisposed) SetKeyStatus(SaveFailedText(ex), false);
            return;
        }
        await AfterKeySavedAsync();
    }

    private async Task AfterKeySavedAsync()
    {
        if (IsDisposed) return;
        var chosen = await ChooseAsync(AiBackend.Auto);
        await RefreshKeyPageAsync();
        if (chosen && !IsDisposed) await CheckKeyAsync(ApiKeyOrigin.Saved);
    }

    private async Task UseSavedKeyAsync()
    {
        Log("UseSavedKey");
        if (await ChooseAsync(AiBackend.Auto)) await ShowPageAsync(AiSetupPage.Done);
    }

    private async Task DeclineAsync()
    {
        Log("Decline");
        if (await ChooseAsync(AiBackend.ClaudeCode)) await ShowPageAsync(AiSetupPage.ClaudeCode);
    }

    private async Task CheckKeyAsync(ApiKeyOrigin? origin)
    {
        if (origin is not { } o || IsDisposed) return;
        SetKeyStatus(AiTabTexts.Checking, null);
        try
        {
            var st = await _s.CheckKey(o, _cts.Token);
            if (!IsDisposed) SetKeyStatus(st.Text, st.Ready);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (!IsDisposed) SetKeyStatus(AiTabTexts.CheckFailed, false);
        }
    }

    // ---- page ClaudeCode ----

    private void ApplyClaude(AiClaudePageView v)
    {
        SetClaudeStatus(v.StatusText, v.StatusReady ? true : (bool?)null);
        _btnInstall.Visible = v.ShowInstall;
        _btnSignIn.Visible = v.ShowSignIn;
        _claudeNote.Text = v.Note ?? "";
        _cmdBox.Visible = v.ShowCommand;
        _btnCopy.Visible = v.ShowCommand;
    }

    private async Task RecheckClaudeAsync()
    {
        var gen = ++_claudeGen;
        try
        {
            var found = await Task.Run(_s.FindClaude);
            if (IsDisposed || gen != _claudeGen) return;
            _found = found;
            ApplyClaude(AiSetupFlow.ClaudePage(found is not null, null));
            if (found is null)
            {
                _claudeReady = false;
                _claudeChecked = true;
                SetClaudeStatus(AiSetupTexts.NotInstalled, false);
                return;
            }
            var status = await _s.CheckClaudeCode(_cts.Token);
            if (IsDisposed || gen != _claudeGen) return;
            _claudeReady = status.Ready;
            _claudeChecked = true;
            ApplyClaude(AiSetupFlow.ClaudePage(true, status));
            if (!status.Ready) SetClaudeStatus(status.Text, false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            _claudeReady = false;
            _claudeChecked = true;
            if (!IsDisposed) SetClaudeStatus(AiTabTexts.CheckFailed, false);
        }
    }

    // ---- page Done ----

    private async Task RefreshDoneAsync()
    {
        AiSource source;
        try
        {
            source = await Task.Run(_s.ChosenSource);
        }
        catch (Exception)
        {
            source = AiSource.None;
        }
        if (IsDisposed) return;
        if (source == AiSource.ClaudeCode && !_claudeChecked)
        {
            await RecheckClaudeAsync();   // the Done text needs to know if Claude Code is ready
            if (IsDisposed) return;
        }
        var on = _s.DraftsOn();
        _doneText.Text = AiSetupFlow.DoneText(source, _claudeReady, on);
        _btnTurnOn.Visible = !on;
    }
}
