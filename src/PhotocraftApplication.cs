namespace Loupedeck.PhotocraftPlugin
{
    using System;

    // Links the plugin to PhotoCraft so the Loupedeck software switches to the PhotoCraft
    // profile whenever PhotoCraft is the active window.
    public class PhotocraftApplication : ClientApplication
    {
        public PhotocraftApplication()
        {
        }

        // Windows: photocraft.exe   macOS: PhotoCraft.app (process "PhotoCraft")
        protected override String GetProcessName() => "photocraft";

        protected override Boolean IsProcessNameSupported(String processName) =>
            processName != null && processName.IndexOf("photocraft", StringComparison.OrdinalIgnoreCase) >= 0;

        // macOS bundle id of the release build (nightly builds use ai.storyteller.photocraft.nightly).
        protected override String[] GetBundleNames() => new[] { "ai.storyteller.photocraft", "ai.storyteller.photocraft.nightly" };
    }
}
