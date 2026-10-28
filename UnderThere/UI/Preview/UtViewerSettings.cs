using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using SkyRender;
using SkyRender.Character;

namespace UnderThere.UI.Preview
{
    /// <summary>
    /// In-memory <see cref="ICharacterViewerSettings"/> implementation. The interface's many
    /// render-pipeline members are default-implemented with the library's out-of-box look, so only
    /// the required members are backed here. Lighting presets the user saves through the viewer's
    /// panel live for the session only - the preview is a mannequin viewport, not a portrait
    /// composer, so persisting them was deliberately skipped.
    /// </summary>
    public sealed class UtViewerSettings : ICharacterViewerSettings
    {
        private string _lightingLayout = string.Empty;
        private string _lightingColorScheme = string.Empty;
        private bool _verboseLog;

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Raise(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public string CharacterViewerLightingLayout
        {
            get => _lightingLayout;
            set
            {
                if (_lightingLayout == value) return;
                _lightingLayout = value;
                Raise(nameof(CharacterViewerLightingLayout));
            }
        }

        public string CharacterViewerLightingColorScheme
        {
            get => _lightingColorScheme;
            set
            {
                if (_lightingColorScheme == value) return;
                _lightingColorScheme = value;
                Raise(nameof(CharacterViewerLightingColorScheme));
            }
        }

        public IList<LightingLayout> UserLightingLayouts { get; } =
            new ObservableCollection<LightingLayout>();

        public IList<LightingColorScheme> UserLightingColorSchemes { get; } =
            new ObservableCollection<LightingColorScheme>();

        public bool CharacterViewerVerboseLog
        {
            get => _verboseLog;
            set
            {
                if (_verboseLog == value) return;
                _verboseLog = value;
                Raise(nameof(CharacterViewerVerboseLog));
            }
        }
    }
}
