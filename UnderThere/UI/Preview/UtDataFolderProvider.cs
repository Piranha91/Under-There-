using SkyRender;
using SkyRender.Character;

namespace UnderThere.UI.Preview
{
    /// <summary>
    /// Adapts <see cref="IStateProvider"/> to the renderer's <see cref="IDataFolderProvider"/>.
    /// The invalidation token is the LinkCache instance - Under There builds its environment once
    /// per session, so in practice it never changes, but the contract is honored anyway.
    /// </summary>
    public sealed class UtDataFolderProvider : IDataFolderProvider
    {
        private readonly IStateProvider _state;

        public UtDataFolderProvider(IStateProvider state) => _state = state;

        public string DataFolderPath => _state.Environment?.DataFolderPath.ToString() ?? string.Empty;

        public object? CurrentLoadOrderToken => _state.LinkCache;
    }
}
