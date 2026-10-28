using SkyRender;
using SkyRender.Character;
using Mutagen.Bethesda.Plugins;

namespace UnderThere.UI.Preview
{
    /// <summary>
    /// Adapts <see cref="SetPreviewResolver"/> to the rendering tier's
    /// <see cref="INpcMeshDataSource"/>. Unlike NPC Plugin Chooser 2, Under There has no
    /// per-selection mod scoping, so resolution depends only on the LinkCache and the rendering
    /// tier's (FormKey, LinkCache-token) memoization is valid. The preview still calls the
    /// path-accepting LoadAsync directly; this adapter mainly satisfies
    /// <see cref="CharacterPreviewCache"/>'s constructor dependency.
    /// </summary>
    public sealed class UtNpcMeshDataSource : INpcMeshDataSource
    {
        private readonly SetPreviewResolver _resolver;
        private readonly IStateProvider _state;

        public UtNpcMeshDataSource(SetPreviewResolver resolver, IStateProvider state)
        {
            _resolver = resolver;
            _state = state;
        }

        public ResolvedNpcMeshPaths? Resolve(NpcIdentity identity)
        {
            if (!FormKey.TryFactory(identity.CacheKey, out var formKey)) return null;
            return _resolver.ResolveNpc(formKey);
        }

        public object? CurrentInvalidationToken => _state.LinkCache;
    }
}
