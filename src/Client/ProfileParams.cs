namespace Loupedeck.PhotocraftPlugin
{
    using System;
    using System.Collections.Concurrent;
    using System.IO;
    using System.Text.Json.Nodes;
    using System.Text.RegularExpressions;

    /// <summary>
    /// Loupedeck 6.5 hands a dropdown ("list") action its saved instance id
    /// (e.g. "896B…-73B5…") instead of the value picked in the dropdown. The value is stored in
    /// Loupedeck's profile files as "legacyProfileActionParameter"; this looks it up there.
    /// Anything that isn't an instance id is returned unchanged.
    /// </summary>
    internal static class ProfileParams
    {
        private static readonly Regex InstanceId = new("^[0-9A-Fa-f]{32}-[0-9A-Fa-f]{32}$", RegexOptions.Compiled);
        private static readonly ConcurrentDictionary<String, String> Map = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Object ScanLock = new();
        private static DateTime s_lastScanUtc = DateTime.MinValue;

        public static String Resolve(String actionParameter)
        {
            if (actionParameter == null || !InstanceId.IsMatch(actionParameter))
            {
                return actionParameter;
            }
            if (Map.TryGetValue(actionParameter, out var v))
            {
                return v;
            }
            Scan();
            if (Map.TryGetValue(actionParameter, out v))
            {
                return v;
            }
            PluginLog.Warning($"No saved setting found for Loupedeck action instance {actionParameter}");
            return actionParameter;
        }

        private static void Scan()
        {
            lock (ScanLock)
            {
                // A new instance appears when the user places an action; don't rescan more than every 2 s.
                if ((DateTime.UtcNow - s_lastScanUtc).TotalSeconds < 2)
                {
                    return;
                }
                s_lastScanUtc = DateTime.UtcNow;
                foreach (var root in Roots())
                {
                    if (!Directory.Exists(root))
                    {
                        continue;
                    }
                    foreach (var file in Directory.EnumerateFiles(root, "ProfileInfo.json", SearchOption.AllDirectories))
                    {
                        try
                        {
                            Read(file);
                        }
                        catch (Exception e)
                        {
                            PluginLog.Warning($"Reading {file}: {e.Message}");
                        }
                    }
                }
            }
        }

        private static void Read(String file)
        {
            var text = File.ReadAllText(file);
            if (text.IndexOf("Photocraft___", StringComparison.Ordinal) < 0)
            {
                return;
            }
            var json = JsonNode.Parse(text);
            foreach (var listName in new[] { "profileCommands", "profileAdjustments" })
            {
                if (json?[listName] is not JsonArray list)
                {
                    continue;
                }
                foreach (var item in list)
                {
                    var name = item?["name"]?.GetValue<String>();
                    var param = item?["legacyProfileActionParameter"]?.GetValue<String>();
                    if (name == null || param == null || name.IndexOf("Photocraft___", StringComparison.Ordinal) < 0)
                    {
                        continue;
                    }
                    var cut = name.LastIndexOf("___", StringComparison.Ordinal);
                    if (cut > 0)
                    {
                        Map[name.Substring(cut + 3)] = param;
                    }
                }
            }
        }

        private static String[] Roots()
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return new[]
            {
                Path.Combine(local, "Logi", "LogiPluginService", "Applications"),
                Path.Combine(home, "Library", "Application Support", "Logi", "LogiPluginService", "Applications"),
            };
        }
    }
}
