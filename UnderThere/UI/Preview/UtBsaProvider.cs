using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkyRender;
using SkyRender.Character;
using Mutagen.Bethesda.Archives;
using Mutagen.Bethesda.Environments;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;

namespace UnderThere.UI.Preview
{
    /// <summary>
    /// <see cref="IBsaArchiveProvider"/> over the whole load order, built on the same Mutagen
    /// archive API <see cref="MeshSlotPatcher"/> already uses. Every applicable archive of every
    /// listed plugin is opened once and its file list indexed, so the renderer's per-asset lookups
    /// are dictionary hits rather than archive walks. Broadcast lookups resolve later-loading
    /// plugins first, matching how the game arbitrates archive conflicts.
    /// </summary>
    public sealed class UtBsaProvider : IBsaArchiveProvider
    {
        private sealed class IndexedArchive
        {
            public IndexedArchive(ModKey modKey, string bsaPath, IArchiveReader reader,
                Dictionary<string, IArchiveFile> files)
            {
                ModKey = modKey;
                BsaPath = bsaPath;
                Reader = reader;
                Files = files;
            }

            public ModKey ModKey { get; }
            public string BsaPath { get; }
            public IArchiveReader Reader { get; }
            /// <summary>Archive-relative path (backslashes, case-insensitive) -> file entry.</summary>
            public Dictionary<string, IArchiveFile> Files { get; }
        }

        private readonly IStateProvider _state;
        private readonly object _lock = new();
        /// <summary>Load order, ascending: index 0 loads first. Broadcast lookups walk it backwards.</summary>
        private readonly List<IndexedArchive> _archives = new();
        private volatile bool _opened;

        public UtBsaProvider(IStateProvider state) => _state = state;

        public void EnsureAllArchivesOpened()
        {
            if (_opened) return;
            lock (_lock)
            {
                if (_opened) return;
                var env = _state.Environment;
                // No environment yet: bail WITHOUT latching so a later call can retry.
                if (env == null) return;

                var release = env.GameRelease;
                var dataFolder = env.DataFolderPath;
                var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var listing in env.LoadOrder.ListedOrder)
                {
                    IEnumerable<Noggog.FilePath> paths;
                    try
                    {
                        paths = Archive.GetApplicableArchivePaths(release, dataFolder, listing.ModKey).ToArray();
                    }
                    catch
                    {
                        continue;
                    }

                    foreach (var path in paths)
                    {
                        if (!seenPaths.Add(path.Path)) continue;
                        try
                        {
                            var reader = Archive.CreateReader(release, path);
                            var files = new Dictionary<string, IArchiveFile>(StringComparer.OrdinalIgnoreCase);
                            foreach (var file in reader.Files)
                            {
                                files[file.Path.Replace('/', '\\')] = file;
                            }
                            _archives.Add(new IndexedArchive(listing.ModKey, path.Path, reader, files));
                        }
                        catch
                        {
                            // A single unreadable archive should not take the preview down.
                        }
                    }
                }
                _opened = true;
            }
        }

        public bool TryLocateInBsa(string subpath, out string? containingBsaPath)
        {
            containingBsaPath = null;
            EnsureAllArchivesOpened();
            var normalized = subpath.Replace('/', '\\');
            lock (_lock)
            {
                // Later-loading plugins win, so walk the load order backwards.
                for (int i = _archives.Count - 1; i >= 0; i--)
                {
                    if (_archives[i].Files.ContainsKey(normalized))
                    {
                        containingBsaPath = _archives[i].BsaPath;
                        return true;
                    }
                }
            }
            return false;
        }

        public bool TryLocateInScopedBsa(
            string subpath,
            string folderPath,
            IReadOnlyList<string> modKeyFileNames,
            out string? containingBsaPath)
        {
            containingBsaPath = null;
            if (string.IsNullOrEmpty(folderPath) || modKeyFileNames == null || modKeyFileNames.Count == 0)
            {
                return false;
            }
            EnsureAllArchivesOpened();
            var normalized = subpath.Replace('/', '\\');
            lock (_lock)
            {
                for (int i = _archives.Count - 1; i >= 0; i--)
                {
                    var archive = _archives[i];
                    if (!archive.BsaPath.StartsWith(folderPath, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!modKeyFileNames.Any(n => string.Equals(n, archive.ModKey.FileName,
                            StringComparison.OrdinalIgnoreCase))) continue;
                    if (archive.Files.ContainsKey(normalized))
                    {
                        containingBsaPath = archive.BsaPath;
                        return true;
                    }
                }
            }
            return false;
        }

        public bool TryExtractToDisk(string containingBsaPath, string subpath, string destPath, out string? error)
        {
            if (string.IsNullOrEmpty(containingBsaPath))
            {
                error = "empty containingBsaPath";
                return false;
            }

            IArchiveFile? file = null;
            lock (_lock)
            {
                var archive = _archives.FirstOrDefault(a =>
                    string.Equals(a.BsaPath, containingBsaPath, StringComparison.OrdinalIgnoreCase));
                if (archive == null)
                {
                    error = "archive not indexed: " + containingBsaPath;
                    return false;
                }
                archive.Files.TryGetValue(subpath.Replace('/', '\\'), out file);
            }
            if (file == null)
            {
                error = "'" + subpath + "' not found in " + containingBsaPath;
                return false;
            }

            try
            {
                var dir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                using var source = file.AsStream();
                using var dest = File.Create(destPath);
                source.CopyTo(dest);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.ToString();
                return false;
            }
        }
    }
}
