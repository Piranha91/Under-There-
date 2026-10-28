using System;
using System.Windows;
using SkyRender;
using SkyRender.Character;
using OpenTK.Wpf;

namespace UnderThere.UI.Preview
{
    /// <summary>
    /// Dispatches to the WPF UI thread AND makes the owning <see cref="GLWpfControl"/>'s GL
    /// context current before running the action. WPF recreates the Sets page (and with it the
    /// preview control and its GL context) every time the user navigates away and back, while the
    /// viewer VM survives on VM_Main - so GL work the VM issues between render callbacks must be
    /// pinned to the context that owns its objects, not whatever context was left current.
    /// Ported from NPC Plugin Chooser 2's marshaller of the same name.
    /// </summary>
    public sealed class GlContextPinningMarshaller : IRenderThreadMarshaller
    {
        private readonly GLWpfControl _control;

        public GlContextPinningMarshaller(GLWpfControl control)
        {
            _control = control ?? throw new ArgumentNullException(nameof(control));
        }

        public void Invoke(Action action)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess())
            {
                RunPinned(action);
                return;
            }
            dispatcher.Invoke(() => RunPinned(action));
        }

        private void RunPinned(Action action)
        {
            // Context is null before Start() ran and after Dispose(); nothing this viewer owns
            // exists then, so run unpinned rather than dropping the action's bookkeeping.
            try
            {
                _control.Context?.MakeCurrent();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    "GlContextPinningMarshaller: MakeCurrent failed: " + ex.Message);
            }
            action();
        }
    }
}
