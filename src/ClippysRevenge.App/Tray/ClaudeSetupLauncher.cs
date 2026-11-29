using System.Diagnostics;
using ClippysRevenge.Core;

namespace ClippysRevenge.App.Tray;

/// <summary>
/// Opens a visible console for Claude Code sign-in, or a visible PowerShell window running Anthropic's installer
/// (SPEC 28.9). Clippy reads no output, waits for nothing and never sees the sign-in.
/// </summary>
internal static class ClaudeSetupLauncher
{
    /// <summary>The found claude with no extra argument: Claude Code starts interactively and offers its own sign-in.</summary>
    public static bool StartSignIn(ClaudeCliCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var psi = new ProcessStartInfo(command.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = false,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        foreach (var a in command.PrefixArgs) psi.ArgumentList.Add(a);
        psi.Environment.Remove(EnvironmentApiKey.VariableName);
        return Start(psi);
    }

    /// <summary>Only after the user clicked and saw the exact command (AiSetupTexts.InstallNote).</summary>
    public static bool StartInstaller()
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = false,
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NoExit");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(AiSetupTexts.InstallCommand);
        return Start(psi);
    }

    private static bool Start(ProcessStartInfo psi)
    {
        try
        {
            using var p = Process.Start(psi);
            return p is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
