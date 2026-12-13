namespace Loupedeck.PhotocraftPlugin
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json.Nodes;

    /// <summary>
    /// Every command PhotoCraft has (500+), read from the running app with engine.commands and
    /// grouped by menu. The list fills in the first time the plugin connects to PhotoCraft, so it
    /// always matches the PhotoCraft version you have installed.
    /// </summary>
    public class AllCommands : PluginDynamicCommand
    {
        private readonly HashSet<String> _added = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<String, String> _labels = new();
        private Boolean _loading;

        public AllCommands()
            : base("All PhotoCraft Commands", "Every command in your PhotoCraft version", "All Commands")
        {
            this.MakeProfileAction("list;Choose a PhotoCraft command:");
        }

        private PhotocraftPlugin PcPlugin => (PhotocraftPlugin)this.Plugin;

        protected override Boolean OnLoad()
        {
            this.PcPlugin.ConnectionChanged += up =>
            {
                if (up)
                {
                    this.LoadCommands();
                }
            };
            if (this.PcPlugin.Client.IsConnected)
            {
                this.LoadCommands();
            }
            return true;
        }

        private void LoadCommands()
        {
            if (this._loading)
            {
                return;
            }
            this._loading = true;
            var plugin = this.PcPlugin;
            plugin.Fire(async () =>
            {
                try
                {
                    var list = await plugin.Client.CallAsync("engine.commands", null, 15000).ConfigureAwait(false) as JsonArray;
                    if (list == null)
                    {
                        return;
                    }
                    var added = 0;
                    foreach (var row in list)
                    {
                        var id = row?["id"]?.GetValue<String>();
                        if (String.IsNullOrEmpty(id) || id.StartsWith("toolSelect.", StringComparison.Ordinal) || BlockedForAutomation(id) || !this._added.Add(id))
                        {
                            continue;
                        }
                        var label = row["label"]?.GetValue<String>();
                        if (String.IsNullOrWhiteSpace(label))
                        {
                            label = id;
                        }
                        var group = "Other";
                        if (row["menu"] is JsonArray menu && menu.Count > 0)
                        {
                            var parts = new List<String>();
                            foreach (var m in menu)
                            {
                                var s = m?.GetValue<String>();
                                if (!String.IsNullOrWhiteSpace(s))
                                {
                                    parts.Add(s);
                                }
                                if (parts.Count == 2)
                                {
                                    break; // two levels is plenty on a Loupedeck
                                }
                            }
                            if (parts.Count > 0)
                            {
                                group = String.Join(" - ", parts);
                            }
                        }
                        else if (id.Contains('.'))
                        {
                            group = id.Substring(0, id.IndexOf('.'));
                        }
                        this._labels[id] = label.TrimEnd('…', '.');
                        this.AddParameter(id, this._labels[id], "All - " + group);
                        added++;
                    }
                    if (added > 0)
                    {
                        this.ParametersChanged();
                        PluginLog.Info($"Loaded {added} PhotoCraft commands");
                    }
                }
                finally
                {
                    this._loading = false;
                }
            }, "Loading PhotoCraft's command list");
        }

        // PhotoCraft refuses file.* commands from its control channel (they reach the disk by path),
        // except File > New, the Close commands and a few path-free ones. Save with Loupedeck's own
        // Keyboard Shortcut action (Ctrl+S) instead.
        private static Boolean BlockedForAutomation(String id) =>
            id.StartsWith("file.", StringComparison.Ordinal)
            && id != "file.new"
            && !id.StartsWith("file.close", StringComparison.Ordinal)
            && id != "file.fileInfo";

        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize)
        {
            actionParameter = ProfileParams.Resolve(actionParameter);
            return actionParameter != null && this._labels.TryGetValue(actionParameter, out var l) ? l : actionParameter;
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            actionParameter = ProfileParams.Resolve(actionParameter);
            return PcIcons.Get(actionParameter);
        }

        protected override void RunCommand(String actionParameter)
        {
            actionParameter = ProfileParams.Resolve(actionParameter);
            this.PcPlugin.Run(actionParameter);
        }
    }
}
