using ReactiveUI;

namespace UnderThere.UI
{
    /// <summary>
    /// Base for every view model here. ReactiveObject supplies the change notification that the
    /// <c>[Reactive]</c> properties (woven by ReactiveUI.Fody) and the Mutagen record pickers -
    /// themselves ReactiveUI views - are built on.
    /// </summary>
    public abstract class ViewModel : ReactiveObject
    {
    }
}
