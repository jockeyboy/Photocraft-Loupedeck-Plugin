namespace Loupedeck.PhotocraftPlugin
{
    using System;

    /// <summary>
    /// A key that shows whether the plugin can reach PhotoCraft. Press it to retry right away.
    /// The full reason for a failure is in the Loupedeck plugin log.
    /// </summary>
    public class StatusCommand : PluginDynamicCommand
    {
        public StatusCommand()
            : base("PhotoCraft Connection", "Shows whether PhotoCraft is connected; press to reconnect", "Commands")
        {
        }

        private PhotocraftPlugin PcPlugin => (PhotocraftPlugin)this.Plugin;

        protected override Boolean OnLoad()
        {
            this.PcPlugin.ConnectionChanged += _ => this.ActionImageChanged();
            return true;
        }

        protected override void RunCommand(String actionParameter)
        {
            var plugin = this.PcPlugin;
            plugin.Fire(async () =>
            {
                var ok = await plugin.Client.EnsureConnectedAsync(force: true).ConfigureAwait(false);
                if (!ok)
                {
                    PluginLog.Warning("PhotoCraft connection: " + plugin.Client.LastError);
                }
                this.ActionImageChanged();
            }, "Reconnect");
        }

        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) =>
            this.PcPlugin.Client.IsConnected ? "PhotoCraft\nConnected" : "PhotoCraft\nOffline";
    }
}
