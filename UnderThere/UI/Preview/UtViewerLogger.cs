using System;
using SkyRender;
using SkyRender.Character;

namespace UnderThere.UI.Preview
{
    /// <summary>
    /// Routes CharacterViewer.Rendering's diagnostics to Debug output. Under There has no log
    /// window of its own; errors additionally go to the console so a Synthesis-launched settings
    /// session captures them in its redirected stdout.
    /// </summary>
    public sealed class UtViewerLogger : IRenderLogger
    {
        public void LogMessage(string message)
        {
            System.Diagnostics.Debug.WriteLine("[CharacterViewer] " + message);
        }

        public void LogError(string message)
        {
            System.Diagnostics.Debug.WriteLine("[CharacterViewer:ERROR] " + message);
            Console.WriteLine("[Preview:ERROR] " + message);
        }

        public void LogError(string message, Exception ex)
        {
            LogError(message + ": " + ex);
        }
    }
}
