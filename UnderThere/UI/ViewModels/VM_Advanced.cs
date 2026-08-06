using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using UnderThere.Settings;

namespace UnderThere.UI
{
    /// <summary>
    /// The Meshes &amp; Compatibility page: SOS handling, automatic mesh slot patching, and the two
    /// diagnostics settings.
    /// </summary>
    public class VM_Advanced : ViewModel
    {
        [Reactive] public SOSmode SOSSupport { get; set; } = SOSmode.Auto;
        [Reactive] public bool PatchMeshSlots { get; set; } = true;
        [Reactive] public string MeshOutputFolder { get; set; } = "UnderThere";
        [Reactive] public bool VerboseMode { get; set; }
        [Reactive] public int RandomSeed { get; set; } = 1753;

        public void Load(UTconfig model)
        {
            SOSSupport = model.SOSSupport;
            PatchMeshSlots = model.PatchMeshSlots;
            MeshOutputFolder = model.MeshOutputFolder;
            VerboseMode = model.VerboseMode;
            RandomSeed = model.RandomSeed;
        }

        public void Dump(UTconfig model)
        {
            model.SOSSupport = SOSSupport;
            model.PatchMeshSlots = PatchMeshSlots;
            model.MeshOutputFolder = string.IsNullOrWhiteSpace(MeshOutputFolder) ? "UnderThere" : MeshOutputFolder.Trim();
            model.VerboseMode = VerboseMode;
            model.RandomSeed = RandomSeed;
        }
    }
}
