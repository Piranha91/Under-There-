using Mutagen.Bethesda.Synthesis.Settings;

namespace UnderThere.Settings
{
    /// <summary>
    /// An explicit "this dismember partition becomes that one" instruction for the mesh slot
    /// patcher, used when the automatic pairing in <see cref="UnderThere.MeshSlotPatcher"/> cannot
    /// work out which of an item's meshes belongs on which of its slots (e.g. a single NIF that
    /// holds both a top and a bottom, where the item occupies two slots).
    /// </summary>
    public class UTPartitionRemap
    {
        [SynthesisOrder]
        [SynthesisTooltip("The dismember partition (body part) number currently stored in the mesh.")]
        public int From { get; set; }

        [SynthesisOrder]
        [SynthesisTooltip("The dismember partition (body part) number to write in its place.")]
        public int To { get; set; }
    }
}
