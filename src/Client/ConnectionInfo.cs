namespace Loupedeck.PhotocraftPlugin
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Text.Json.Nodes;

    /// <summary>Where PhotoCraft's control server is and the token for it.</summary>
    public sealed record ControlEndpoint(Int32 Port, String Token, String Source);

    /// <summary>
    /// Finds PhotoCraft's control channel.
    ///
    /// 1. Environment overrides (same names PhotoCraft itself uses):
    ///    PHOTOCRAFT_CONTROL_PORT + PHOTOCRAFT_CONTROL_TOKEN_FILE (or PHOTOCRAFT_CONTROL_TOKEN).
    ///    Use these when you launch PhotoCraft yourself with --control.
    /// 2. The connection file PhotoCraft publishes while "AI Integrations" / agent control is on:
    ///    Windows: %APPDATA%\Photocraft\agent-connection.json
    ///    macOS:   ~/Library/Application Support/Photocraft/agent-connection.json
    ///    Linux:   $XDG_CONFIG_HOME/photocraft (or ~/.config/photocraft)/agent-connection.json
    /// </summary>
    public static class ConnectionInfo
    {
        public static String SettingsDirectory()
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (OperatingSystem.IsWindows())
            {
                var appData = Environment.GetEnvironmentVariable("APPDATA");
                if (String.IsNullOrEmpty(appData))
                {
                    appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                }
                return Path.Combine(appData, "Photocraft");
            }
            if (OperatingSystem.IsMacOS())
            {
                return Path.Combine(home, "Library", "Application Support", "Photocraft");
            }
            var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            var config = !String.IsNullOrEmpty(xdg) && Path.IsPathRooted(xdg) ? xdg : Path.Combine(home, ".config");
            return Path.Combine(config, "photocraft");
        }

        public static ControlEndpoint Discover(out String problem)
        {
            problem = null;

            // 1. Explicit environment overrides.
            var envPort = Environment.GetEnvironmentVariable("PHOTOCRAFT_CONTROL_PORT");
            if (Int32.TryParse(envPort, out var port) && port is > 0 and < 65536)
            {
                var token = Environment.GetEnvironmentVariable("PHOTOCRAFT_CONTROL_TOKEN");
                var tokenFile = Environment.GetEnvironmentVariable("PHOTOCRAFT_CONTROL_TOKEN_FILE");
                if (String.IsNullOrWhiteSpace(token) && !String.IsNullOrWhiteSpace(tokenFile))
                {
                    token = TryReadToken(tokenFile, out problem);
                }
                if (IsToken(token))
                {
                    return new ControlEndpoint(port, token.Trim().ToLowerInvariant(), "environment");
                }
                problem ??= "PHOTOCRAFT_CONTROL_PORT is set but no valid token was found";
                return null;
            }

            // 2. The connection file the app publishes.
            var file = Path.Combine(SettingsDirectory(), "agent-connection.json");
            if (!File.Exists(file))
            {
                problem = "PhotoCraft isn't sharing a control connection. Open PhotoCraft and turn on Edit › Preferences › AI Integrations (or ArtCraft Launcher › Settings › AI agents).";
                return null;
            }

            JsonNode json;
            try
            {
                json = JsonNode.Parse(File.ReadAllText(file));
            }
            catch (Exception e)
            {
                problem = $"Couldn't read {file}: {e.Message}";
                return null;
            }

            var p = json?["port"]?.GetValue<Int32>() ?? 0;
            var tf = json?["tokenFile"]?.GetValue<String>();
            var pid = json?["pid"]?.GetValue<Int32>() ?? 0;
            if (p <= 0 || String.IsNullOrEmpty(tf))
            {
                problem = $"{file} has no port or token file";
                return null;
            }

            // The file can be stale (macOS keeps it after quitting, or after a crash).
            if (pid > 0 && !IsPhotoCraftProcess(pid))
            {
                problem = "PhotoCraft isn't running (the connection file is left over from an earlier session).";
                return null;
            }

            var tok = TryReadToken(tf, out problem);
            return IsToken(tok) ? new ControlEndpoint(p, tok.Trim().ToLowerInvariant(), "agent-connection.json") : null;
        }

        private static Boolean IsPhotoCraftProcess(Int32 pid)
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                return !proc.HasExited && proc.ProcessName.IndexOf("photocraft", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                return false;
            }
        }

        private static String TryReadToken(String path, out String problem)
        {
            problem = null;
            try
            {
                return File.ReadAllText(path).Trim();
            }
            catch (Exception e)
            {
                problem = $"Couldn't read PhotoCraft's token file: {e.Message}";
                return null;
            }
        }

        private static Boolean IsToken(String t)
        {
            if (String.IsNullOrWhiteSpace(t))
            {
                return false;
            }
            t = t.Trim();
            if (t.Length != 64)
            {
                return false;
            }
            foreach (var c in t)
            {
                if (!Uri.IsHexDigit(c))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
