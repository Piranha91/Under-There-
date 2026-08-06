using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Archives;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using nifly;
using Noggog;
using UnderThere.Settings;

namespace UnderThere
{
    /// <summary>
    /// Rewrites the dismember partition (body part) numbers inside an underwear item's meshes so
    /// the geometry lands on the same biped slots the patcher writes into that item's ARMO/ARMA
    /// records. Under There used to set only the records and print a to-do list asking the user to
    /// open each NIF in NifSkope and change the BSDismemberSkinInstance partitions by hand; a
    /// record and a mesh that disagree means the underwear renders on a slot the game is not
    /// hiding, which is what all the manual instructions in the old settings packs were for.
    ///
    /// <para>Nothing is edited in place. Each source mesh is copied to
    /// <c>Data\meshes\&lt;MeshOutputFolder&gt;\&lt;original sub-path&gt;</c>, the copy is patched, and the
    /// Armor Addon record is re-pointed at it. A source that needs no change (its partitions
    /// already match the requested slots) is not copied and the record keeps its original path, so
    /// a run with no slot overrides produces no files at all.</para>
    ///
    /// <para>Sources are read from loose files first and from the owning plugin's BSAs second, so
    /// items from BSA-packed mods work without the user extracting anything.</para>
    /// </summary>
    public sealed class MeshSlotPatcher : IDisposable
    {
        /// <summary>Lowest/highest dismember partition ID treated as a biped slot. Skyrim's
        /// partitions in this range are numbered identically to the biped object slots
        /// (SBP_32_BODY is slot 32), which is what makes the remap a straight number swap.
        /// Values outside the range (the 130/230 head variants, mod-specific IDs) are left alone
        /// unless an explicit override names them.</summary>
        private const int MinPartition = 30;
        private const int MaxPartition = 61;

        private readonly GameRelease _gameRelease;
        private readonly DirectoryPath _dataFolder;
        private readonly string _outputFolder;
        private readonly bool _verbose;

        /// <summary>Archive readers, opened lazily per owning plugin. Held open for the whole run
        /// because several items usually come from the same mod.</summary>
        private readonly Dictionary<ModKey, List<IArchiveReader>> _archivesByMod = new();

        /// <summary>Every data-relative source path already handled this run, mapped to the
        /// data-relative path the record should now use (null when the source needed no change).
        /// One Armor Addon is frequently shared by several items, and the male/female models of one
        /// addon often point at the same file.</summary>
        private readonly Dictionary<string, string?> _processed = new(StringComparer.OrdinalIgnoreCase);

        private readonly List<string> _warnings = new();

        public int MeshesPatched { get; private set; }
        public IReadOnlyList<string> Warnings => _warnings;

        public MeshSlotPatcher(GameRelease gameRelease, DirectoryPath dataFolder, string outputFolder, bool verbose)
        {
            _gameRelease = gameRelease;
            _dataFolder = dataFolder;
            _outputFolder = string.IsNullOrWhiteSpace(outputFolder) ? "UnderThere" : outputFolder.Trim().Trim('\\', '/');
            _verbose = verbose;
        }

        /// <summary>
        /// Patches every mesh referenced by <paramref name="arma"/> so its partitions land on
        /// <paramref name="targetSlots"/>, and re-points the record at the patched copies.
        /// </summary>
        /// <param name="originalSlots">The slots the addon occupied BEFORE the patcher rewrote its
        /// record. These identify which of a mesh's partitions are "this item's slot" as opposed to
        /// body-part markers that happen to live in the same file - see <see cref="BuildMap"/>.</param>
        public void PatchArmorAddon(IArmorAddon arma, IReadOnlyList<int> originalSlots, IReadOnlyList<int> targetSlots, IReadOnlyList<UTPartitionRemap> overrides)
        {
            if (targetSlots.Count == 0) return;

            foreach (var model in EnumerateModels(arma))
            {
                PatchModel(arma, model, originalSlots, targetSlots, overrides);
            }
        }

        private static IEnumerable<Model> EnumerateModels(IArmorAddon arma)
        {
            if (arma.WorldModel?.Male != null) yield return arma.WorldModel.Male;
            if (arma.WorldModel?.Female != null) yield return arma.WorldModel.Female;
            if (arma.FirstPersonModel?.Male != null) yield return arma.FirstPersonModel.Male;
            if (arma.FirstPersonModel?.Female != null) yield return arma.FirstPersonModel.Female;
        }

        private void PatchModel(IArmorAddon arma, Model model, IReadOnlyList<int> originalSlots, IReadOnlyList<int> targetSlots, IReadOnlyList<UTPartitionRemap> overrides)
        {
            var recordedPath = model.File.DataRelativePath.Path;
            if (recordedPath.IsNullOrWhitespace()) return;

            if (_processed.TryGetValue(recordedPath, out var alreadyDone))
            {
                if (alreadyDone != null) TryRepoint(arma, model, alreadyDone);
                return;
            }

            // An Armor Addon stores the weight-pair base name; the engine appends _0 / _1 at load
            // time. Both variants (and the un-suffixed file, for meshes that carry no weight
            // slider) have to be patched, and the record still points at the base name afterwards.
            var variants = ResolveVariants(recordedPath);
            if (variants.Count == 0)
            {
                Warn($"could not find the mesh '{recordedPath}' for Armor Addon {Describe(arma)} " +
                     "as a loose file or in its plugin's archives - its slots were changed in the record only.");
                _processed[recordedPath] = null;
                return;
            }

            var destBase = ToOutputPath(recordedPath);
            var written = new List<string>();
            var patchedAny = false;

            foreach (var (variantSource, variantRelPath) in variants)
            {
                var destRel = ToOutputPath(variantRelPath);
                var destAbs = Path.Combine(_dataFolder.Path, destRel);

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(destAbs)!);
                    variantSource.CopyTo(destAbs);
                    written.Add(destAbs);
                }
                catch (Exception ex)
                {
                    Warn($"could not write '{destRel}': {ex.Message}");
                    continue;
                }

                var changed = RepartitionNif(destAbs, variantRelPath, originalSlots, targetSlots, overrides);
                if (changed > 0)
                {
                    patchedAny = true;
                    MeshesPatched++;
                    if (_verbose)
                    {
                        Console.WriteLine("  Patched {0} partition(s) in {1}", changed, destRel);
                    }
                }
            }

            // All-or-nothing per record. The weight variants share one recorded path, so once the
            // record points into the output folder EVERY variant has to be there - a _1 that was
            // patched and a _0 that needed no change would otherwise leave heavy-weight NPCs
            // wearing an underwear mesh that no longer exists. When nothing changed at all the
            // copies are removed instead, so a run with no slot overrides writes no files.
            if (!patchedAny)
            {
                foreach (var path in written) TryDelete(path);
            }

            _processed[recordedPath] = patchedAny ? destBase : null;
            if (patchedAny) TryRepoint(arma, model, destBase);
        }

        private void TryRepoint(IArmorAddon arma, Model model, string dataRelativePath)
        {
            if (!model.File.TrySetPath(dataRelativePath))
            {
                Warn($"could not re-point Armor Addon {Describe(arma)} at the patched mesh '{dataRelativePath}'.");
            }
        }

        /// <summary>
        /// Data-relative destination for a data-relative source path: the sub-path below
        /// <c>Meshes\</c> is preserved under the patcher's own folder, so
        /// <c>Meshes\clothes\ut\bra.nif</c> becomes <c>Meshes\UnderThere\clothes\ut\bra.nif</c>.
        /// </summary>
        private string ToOutputPath(string dataRelativePath)
        {
            var sub = dataRelativePath;
            if (sub.StartsWith("meshes\\", StringComparison.OrdinalIgnoreCase) ||
                sub.StartsWith("meshes/", StringComparison.OrdinalIgnoreCase))
            {
                sub = sub.Substring("meshes\\".Length);
            }
            return Path.Combine("meshes", _outputFolder, sub);
        }

        /// <summary>
        /// The files that actually exist on disk (or in an archive) for a recorded mesh path,
        /// paired with their own data-relative paths: the recorded name itself plus its
        /// <c>_0</c> / <c>_1</c> weight variants.
        /// </summary>
        private List<(IMeshSource Source, string RelPath)> ResolveVariants(string recordedPath)
        {
            var results = new List<(IMeshSource, string)>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var candidate in WeightVariants(recordedPath))
            {
                // The candidate list overlaps itself when the record already names a _0/_1 file.
                if (!seen.Add(candidate)) continue;
                if (TryFindMesh(candidate, out var source) && source != null)
                {
                    results.Add((source, candidate));
                }
            }
            return results;
        }

        private static IEnumerable<string> WeightVariants(string recordedPath)
        {
            yield return recordedPath;

            var dir = Path.GetDirectoryName(recordedPath) ?? string.Empty;
            var name = Path.GetFileNameWithoutExtension(recordedPath);
            var ext = Path.GetExtension(recordedPath);
            if (name.EndsWith("_0", StringComparison.Ordinal) || name.EndsWith("_1", StringComparison.Ordinal))
            {
                // Already a weight variant (some mods record one directly); offer its sibling too.
                var stem = name.Substring(0, name.Length - 2);
                yield return Path.Combine(dir, stem + "_0" + ext);
                yield return Path.Combine(dir, stem + "_1" + ext);
                yield break;
            }

            yield return Path.Combine(dir, name + "_0" + ext);
            yield return Path.Combine(dir, name + "_1" + ext);
        }

        private bool TryFindMesh(string dataRelativePath, out IMeshSource? source)
        {
            var loose = Path.Combine(_dataFolder.Path, dataRelativePath);
            if (File.Exists(loose))
            {
                source = new LooseMeshSource(loose);
                return true;
            }

            foreach (var reader in _archivesByMod.Values.SelectMany(x => x))
            {
                if (TryFindInArchive(reader, dataRelativePath, out var archiveFile) && archiveFile != null)
                {
                    source = new ArchiveMeshSource(archiveFile);
                    return true;
                }
            }

            source = null;
            return false;
        }

        /// <summary>
        /// Opens (once) the archives belonging to <paramref name="modKey"/> so meshes shipped
        /// inside a BSA can be found. Called before the item's addons are patched.
        /// </summary>
        public void RegisterSourcePlugin(ModKey modKey)
        {
            if (_archivesByMod.ContainsKey(modKey)) return;

            var readers = new List<IArchiveReader>();
            _archivesByMod[modKey] = readers;

            IEnumerable<FilePath> paths;
            try
            {
                paths = Archive.GetApplicableArchivePaths(_gameRelease, _dataFolder, modKey).ToArray();
            }
            catch (Exception ex)
            {
                Warn($"could not enumerate the archives of {modKey}: {ex.Message}");
                return;
            }

            foreach (var path in paths)
            {
                try
                {
                    readers.Add(Archive.CreateReader(_gameRelease, path));
                    if (_verbose)
                    {
                        Console.WriteLine("  Opened archive {0} for underwear meshes", path.Name);
                    }
                }
                catch (Exception ex)
                {
                    Warn($"could not open archive '{path}': {ex.Message}");
                }
            }
        }

        private static bool TryFindInArchive(IArchiveReader reader, string dataRelativePath, out IArchiveFile? file)
        {
            var normalized = dataRelativePath.Replace('/', '\\');
            try
            {
                file = reader.Files.FirstOrDefault(x => x.Path.Equals(normalized, StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                file = null;
            }
            return file != null;
        }

        /// <summary>
        /// Swaps the partition IDs inside one NIF and saves it. Only the <c>partID</c> field of
        /// each <c>BSDismemberSkinInstance</c> partition entry is touched - the same single field
        /// the manual NifSkope procedure edited - so the skin partition blocks, triangle-to-
        /// partition mapping and vertex data are all left exactly as authored.
        /// </summary>
        /// <returns>Number of partition entries changed; 0 if the file needed no change or could
        /// not be read.</returns>
        private int RepartitionNif(string nifPath, string sourceRelPath, IReadOnlyList<int> originalSlots, IReadOnlyList<int> targetSlots, IReadOnlyList<UTPartitionRemap> overrides)
        {
            using var nif = new NifFile();
            if (nif.Load(nifPath) != 0)
            {
                Warn($"nifly could not read '{sourceRelPath}'; its partitions were left alone.");
                return 0;
            }

            var header = nif.GetHeader();
            var instances = CollectDismemberInstances(nif, header);
            if (instances.Count == 0)
            {
                Warn($"'{sourceRelPath}' has no dismembered (BSDismemberSkinInstance) geometry, so it " +
                     "carries no slot information to patch. If it renders on the wrong slot, it needs a " +
                     "manual fix.");
                return 0;
            }

            var present = new SortedSet<ushort>();
            foreach (var instance in instances)
            {
                foreach (var id in ReadPartitionIds(instance)) present.Add(id);
            }

            var map = BuildMap(present, originalSlots, targetSlots, overrides, sourceRelPath);
            if (map.Count == 0) return 0;

            var changed = 0;
            foreach (var instance in instances)
            {
                changed += ApplyMap(instance, map);
            }

            if (changed == 0) return 0;

            if (nif.Save(nifPath) != 0)
            {
                Warn($"nifly could not save the patched copy of '{sourceRelPath}'.");
                return 0;
            }
            return changed;
        }

        private static List<BSDismemberSkinInstance> CollectDismemberInstances(NifFile nif, NiHeader header)
        {
            var instances = new List<BSDismemberSkinInstance>();
            using var shapes = nif.GetShapes();
            foreach (var shape in shapes)
            {
                if (!shape.HasSkinInstance()) continue;
                var skinRef = shape.SkinInstanceRef();
                if (skinRef == null || skinRef.IsEmpty()) continue;
                if (header.GetBlockById(skinRef.index) is BSDismemberSkinInstance dismember)
                {
                    instances.Add(dismember);
                }
            }
            return instances;
        }

        private static IEnumerable<ushort> ReadPartitionIds(BSDismemberSkinInstance instance)
        {
            var partitions = instance.partitions;
            if (partitions == null) yield break;
            using var items = partitions.items();
            for (var i = 0; i < items.Count; i++)
            {
                yield return items[i].partID;
            }
        }

        private static int ApplyMap(BSDismemberSkinInstance instance, IReadOnlyDictionary<ushort, ushort> map)
        {
            var partitions = instance.partitions;
            if (partitions == null) return 0;

            var changed = 0;
            using var items = partitions.items();
            using var replacement = new vectorPartitionInfo();
            for (var i = 0; i < items.Count; i++)
            {
                var existing = items[i];
                var info = new BSDismemberSkinInstance.PartitionInfo
                {
                    flags = existing.flags,
                    partID = existing.partID
                };
                if (map.TryGetValue(existing.partID, out var replacementId) && replacementId != existing.partID)
                {
                    info.partID = replacementId;
                    changed++;
                }
                replacement.Add(info);
            }

            if (changed > 0) partitions.SetItems(replacement);
            return changed;
        }

        /// <summary>
        /// Works out which of a mesh's partitions becomes which slot.
        ///
        /// <para>Only the partitions matching a slot the item ALREADY occupied are candidates. That
        /// distinction matters because underwear meshes routinely ship with a body baked in: DrSlumpX's
        /// Milkmaid top is one NIF holding the garment plus the 3BBB body, whose shapes carry
        /// partitions 32, 34 and 38. 34 and 38 are the forearm and calf markers that let gauntlets
        /// and boots hide those parts of the body - moving them onto the underwear's slot would
        /// break that. Only 32, the slot the record says this item is on, is the one meant to move.</para>
        ///
        /// <para>Candidates and requested slots are then each sorted and paired by rank, which is
        /// the right answer for the ordinary cases. A single requested slot takes every candidate,
        /// which is what "put this item on slot 49" means for a mesh built of several pieces.</para>
        ///
        /// <para>Explicit <paramref name="overrides"/> win over all of it, and anything left
        /// unpaired is reported rather than guessed at.</para>
        /// </summary>
        private Dictionary<ushort, ushort> BuildMap(
            SortedSet<ushort> present,
            IReadOnlyList<int> originalSlots,
            IReadOnlyList<int> targetSlots,
            IReadOnlyList<UTPartitionRemap> overrides,
            string sourceRelPath)
        {
            var map = new Dictionary<ushort, ushort>();
            foreach (var over in overrides)
            {
                // Out-of-range sources are honoured deliberately: mods do use IDs outside 30-61.
                map[(ushort)over.From] = (ushort)over.To;
            }

            var remainingSlots = targetSlots.Distinct().OrderBy(x => x)
                .Where(x => !map.Values.Contains((ushort)x)).ToList();
            if (remainingSlots.Count == 0) return map;

            var inRange = present.Where(x => x >= MinPartition && x <= MaxPartition && !map.ContainsKey(x)).ToList();
            var candidates = inRange.Where(x => originalSlots.Contains(x)).ToList();

            if (candidates.Count == 0)
            {
                if (inRange.Count == 1)
                {
                    // The mesh and the record disagreed about the item's slot (a hand-edited mesh,
                    // or a record edited without the mesh). With only one partition in play there is
                    // no ambiguity about which one the user means.
                    candidates = inRange;
                }
                else
                {
                    Warn($"'{sourceRelPath}' has no dismember partition matching the item's current " +
                         $"slot(s) ({FormatList(originalSlots)}); its partitions are {FormatList(inRange)}. " +
                         "Nothing was remapped - add a Partition Override to this item to say which " +
                         "partition should move.");
                    return map;
                }
            }

            if (remainingSlots.Count == 1)
            {
                foreach (var partition in candidates) map[partition] = (ushort)remainingSlots[0];
                return map;
            }

            var paired = Math.Min(candidates.Count, remainingSlots.Count);
            for (var i = 0; i < paired; i++)
            {
                map[candidates[i]] = (ushort)remainingSlots[i];
            }

            if (candidates.Count != remainingSlots.Count)
            {
                Warn($"'{sourceRelPath}' has {candidates.Count} partition(s) to move " +
                     $"({FormatList(candidates)}) but {remainingSlots.Count} slot(s) were requested " +
                     $"({FormatList(remainingSlots)}). The first {paired} were paired in order; add " +
                     "Partition Overrides to this item if that is not the pairing you want.");
            }

            return map;
        }

        private static string FormatList<T>(IEnumerable<T> values)
        {
            var text = string.Join(", ", values);
            return text.Length == 0 ? "none" : text;
        }

        private static string Describe(IArmorAddonGetter arma) =>
            arma.EditorID.IsNullOrWhitespace() ? arma.FormKey.ToString() : $"{arma.EditorID} ({arma.FormKey})";

        private void Warn(string message)
        {
            _warnings.Add(message);
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // Leaving a redundant identical copy behind is harmless; it is byte-for-byte the
                // file it shadows.
            }
        }

        public void Dispose()
        {
            foreach (var reader in _archivesByMod.Values.SelectMany(x => x))
            {
                (reader as IDisposable)?.Dispose();
            }
            _archivesByMod.Clear();
        }

        private interface IMeshSource
        {
            void CopyTo(string destination);
        }

        private sealed class LooseMeshSource : IMeshSource
        {
            private readonly string _path;
            public LooseMeshSource(string path) => _path = path;
            public void CopyTo(string destination) => File.Copy(_path, destination, true);
        }

        private sealed class ArchiveMeshSource : IMeshSource
        {
            private readonly IArchiveFile _file;
            public ArchiveMeshSource(IArchiveFile file) => _file = file;

            public void CopyTo(string destination)
            {
                using var source = _file.AsStream();
                using var dest = File.Create(destination);
                source.CopyTo(dest);
            }
        }
    }
}
