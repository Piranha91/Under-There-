using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkyRender;
using SkyRender.Character;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Skyrim;

namespace UnderThere.UI.Preview
{
    /// <summary>
    /// Turns Mutagen records into the neutral inputs CharacterViewer.Rendering consumes: an NPC
    /// FormKey into <see cref="ResolvedNpcMeshPaths"/> (base body/head meshes), and a set's armor
    /// FormKeys into <see cref="MeshOverride"/>s (the garments drawn on top). Ported from NPC
    /// Plugin Chooser 2's NpcMeshResolver, minus everything Under There doesn't have: per-mod
    /// asset scoping, wig/antler handling, and outfit distribution simulation - here the whole
    /// load order is the scope and the "outfit" is always the underwear set being edited.
    /// </summary>
    public sealed class SetPreviewResolver
    {
        // Biped-slot bit constants in MeshOverride's encoding (bit = 1 << (slot - 30)).
        private const int HeadSlotMask = 0x1 | 0x1000; // slot 30 (head/face) | slot 42 (circlet)
        private const int HeadFaceSlotBit = 0x1;       // slot 30
        private const int HairSlotBit = 0x2;           // slot 31
        private const BipedObjectFlag HairSlots = BipedObjectFlag.Hair | BipedObjectFlag.LongHair;

        private readonly IStateProvider _state;

        public SetPreviewResolver(IStateProvider state) => _state = state;

        private ILinkCache? LinkCache => _state.LinkCache;

        /// <summary>
        /// Resolves the preview NPC's own meshes: body/hands/feet (and hair/tail where the race
        /// carries them as armatures), the synthesized FaceGen head + tint paths, skeleton, skin
        /// textures, weight and colors. Null when the NPC record can't be resolved.
        /// </summary>
        public ResolvedNpcMeshPaths? ResolveNpc(FormKey npcFormKey)
        {
            var linkCache = LinkCache;
            if (linkCache == null) return null;
            if (!linkCache.TryResolve<INpcGetter>(npcFormKey, out var npcGetter)) return null;

            // Follow the Traits template chain to its terminus - a templated NPC's face (and
            // FaceGen files) belong to the template. A leveled-list template doesn't resolve as an
            // NPC and simply ends the walk.
            npcGetter = ResolveTraitsTemplate(npcGetter, linkCache);
            var appearanceKey = npcGetter.FormKey;

            var sex = IsFemale(npcGetter) ? NpcGender.Female : NpcGender.Male;
            string npcName = npcGetter.Name?.String ?? npcGetter.EditorID ?? appearanceKey.ToString();

            FormKey? npcRaceKey = !npcGetter.Race.IsNull ? npcGetter.Race.FormKey : null;
            FormKey? armorRaceKey = ResolveArmorRaceKey(npcGetter, linkCache);

            var armorGetter = ResolveWornArmor(npcGetter, linkCache);

            string? bodyPath = null;
            string? handsPath = null;
            string? feetPath = null;
            string? hairPath = null;
            string? tailPath = null;
            var chains = new Dictionary<string, string>();
            var txstTextures = new Dictionary<string, Dictionary<int, string>>();

            if (armorGetter?.Armature != null)
            {
                foreach (var armaLink in armorGetter.Armature)
                {
                    if (!linkCache.TryResolve<IArmorAddonGetter>(armaLink.FormKey, out var armaGetter)) continue;
                    if (armaGetter.BodyTemplate == null) continue;
                    if (!ArmaNamesRace(armaGetter, npcRaceKey, armorRaceKey)) continue;

                    var flags = armaGetter.BodyTemplate.FirstPersonFlags;
                    string? meshPath = GetWorldModelPath(armaGetter, sex);
                    if (meshPath == null) continue;

                    var txstPaths = ResolveTxstTextures(armaGetter, sex, linkCache);

                    if (bodyPath == null && flags.HasFlag(BipedObjectFlag.Body))
                    {
                        bodyPath = meshPath;
                        chains["Body"] = npcName + " → Armature(Body):" + armaLink.FormKey;
                        if (txstPaths.Count > 0) txstTextures["Body"] = txstPaths;
                    }
                    if (handsPath == null && flags.HasFlag(BipedObjectFlag.Hands))
                    {
                        handsPath = meshPath;
                        chains["Hands"] = npcName + " → Armature(Hands):" + armaLink.FormKey;
                        if (txstPaths.Count > 0) txstTextures["Hands"] = txstPaths;
                    }
                    if (feetPath == null && flags.HasFlag(BipedObjectFlag.Feet))
                    {
                        feetPath = meshPath;
                        chains["Feet"] = npcName + " → Armature(Feet):" + armaLink.FormKey;
                        if (txstPaths.Count > 0) txstTextures["Feet"] = txstPaths;
                    }
                    // Overhauls like High Poly NPC Overhaul pair a bald FaceGen scalp with a wig
                    // ARMO on a hair slot; without this pickup such NPCs preview hairless.
                    if (hairPath == null && (flags & HairSlots) != 0)
                    {
                        hairPath = meshPath;
                        chains["Hair"] = npcName + " → Armature(Hair):" + armaLink.FormKey;
                        if (txstPaths.Count > 0) txstTextures["Hair"] = txstPaths;
                    }
                    // Khajiit / Argonian tails are armatures, not baked body shapes.
                    if (tailPath == null && flags.HasFlag(BipedObjectFlag.Tail))
                    {
                        tailPath = meshPath;
                        chains["Tail"] = npcName + " → Armature(Tail):" + armaLink.FormKey;
                        if (txstPaths.Count > 0) txstTextures["Tail"] = txstPaths;
                    }
                }
            }

            string headPath = BuildFaceGenPath(appearanceKey);
            chains["Head"] = npcName + " → FaceGen → " + Path.GetFileName(headPath);

            string faceTintPath = BuildFaceTintPath(appearanceKey);
            string? skeletonPath = ResolveSkeletonPath(npcGetter, sex, linkCache);

            (float R, float G, float B)? textureLightingColor = null;
            var qnam = npcGetter.TextureLighting;
            if (qnam != null)
            {
                textureLightingColor = (qnam.Value.R / 255f, qnam.Value.G / 255f, qnam.Value.B / 255f);
            }

            int weight = Math.Clamp((int)npcGetter.Weight, 0, 100);
            float recordHeight = npcGetter.Height;
            float baseHeight = (float.IsFinite(recordHeight) && recordHeight > 0f) ? recordHeight : 1f;

            (float R, float G, float B)? hairRgb = null;
            if (npcGetter.HairColor != null && !npcGetter.HairColor.IsNull &&
                linkCache.TryResolve<IColorRecordGetter>(npcGetter.HairColor.FormKey, out var hclr))
            {
                var c = hclr.Color;
                hairRgb = (c.R / 255f, c.G / 255f, c.B / 255f);
            }

            return new ResolvedNpcMeshPaths
            {
                BodyMeshPath = bodyPath,
                HandsMeshPath = handsPath,
                FeetMeshPath = feetPath,
                HeadMeshPath = headPath,
                HairMeshPath = hairPath,
                TailMeshPath = tailPath,
                Gender = sex,
                SkeletonPath = skeletonPath,
                ResolutionChains = chains,
                TxstTextures = txstTextures,
                FaceTintPath = faceTintPath,
                TextureLightingColor = textureLightingColor,
                NpcWeight = weight,
                NpcBaseHeight = baseHeight,
                HairColorRgb = hairRgb,
                EyeShapeNames = CollectEyeShapeNames(npcGetter, linkCache),
            };
        }

        /// <summary>
        /// Converts a set's armor records into renderer mesh overrides, drawn on the preview NPC
        /// like an outfit. Slot-hiding follows the engine: a garment hides the base-body slots it
        /// occupies (which also hides the body shape baked into most underwear NIFs), and headgear
        /// never hides the face slot but does hide hair, matching NPC Plugin Chooser 2's rules.
        /// </summary>
        public List<MeshOverride> ResolveSetOverrides(FormKey npcFormKey, IReadOnlyList<FormKey> armorKeys)
        {
            var result = new List<MeshOverride>();
            var linkCache = LinkCache;
            if (linkCache == null) return result;
            if (!linkCache.TryResolve<INpcGetter>(npcFormKey, out var npcGetter)) return result;
            npcGetter = ResolveTraitsTemplate(npcGetter, linkCache);

            var sex = IsFemale(npcGetter) ? NpcGender.Female : NpcGender.Male;
            FormKey? npcRaceKey = !npcGetter.Race.IsNull ? npcGetter.Race.FormKey : null;
            FormKey? armorRaceKey = ResolveArmorRaceKey(npcGetter, linkCache);

            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var armorKey in armorKeys)
            {
                if (armorKey.IsNull) continue;
                if (!linkCache.TryResolve<IArmorGetter>(armorKey, out var armor)) continue;
                AppendArmorMeshOverrides(armor, sex, npcRaceKey, armorRaceKey, linkCache, seenKeys, result);
            }
            return result;
        }

        private void AppendArmorMeshOverrides(IArmorGetter armor, NpcGender sex, FormKey? npcRaceKey,
            FormKey? armorRaceKey, ILinkCache linkCache, HashSet<string> seenKeys, List<MeshOverride> result)
        {
            if (armor.Armature == null) return;
            foreach (var armaLink in armor.Armature)
            {
                if (armaLink == null || armaLink.IsNull) continue;
                if (!linkCache.TryResolve<IArmorAddonGetter>(armaLink.FormKey, out var arma)) continue;
                if (arma.BodyTemplate == null) continue;
                if (!ArmaNamesRace(arma, npcRaceKey, armorRaceKey)) continue;

                int slots = (int)arma.BodyTemplate.FirstPersonFlags;
                if (slots == 0) continue;

                string? meshPath = GetWorldModelPath(arma, sex);
                if (meshPath == null) continue;

                bool isHead = (slots & HeadSlotMask) != 0;
                string key = "Set:" + armor.FormKey + ":" + armaLink.FormKey + ":" + slots;
                if (!seenKeys.Add(key)) continue;

                // Two independent texture channels, mirroring how the records store them:
                // ARMA.SkinTexture (mesh-wide TXST) and WorldModel.AlternateTextures (per-shape
                // TXSTs carrying both 3D Name and 3D Index for rename-proof matching).
                var txst = ResolveTxstTextures(arma, sex, linkCache);
                Dictionary<int, string>? textures = txst.Count > 0 ? txst : null;

                var altTxst = ResolveAlternateTextures(arma, sex, linkCache);
                IReadOnlyList<AlternateTextureSpec>? alternateTextures = null;
                if (altTxst.Count > 0)
                {
                    alternateTextures = altTxst
                        .Select(x => new AlternateTextureSpec
                        {
                            ShapeName = x.ShapeName,
                            ShapeIndex = x.ShapeIndex,
                            Textures = x.Slots,
                        })
                        .ToList();
                }

                // Headgear hides its slots minus the face bit (or the FaceGen face/eyes/brows
                // would be culled), but always hides hair when it occupies slot 30 or 31. Body
                // attire leaves HidesSlots null - it hides exactly what it occupies.
                int? hides = null;
                if (isHead)
                {
                    int headHides = slots & ~HeadFaceSlotBit;
                    if ((slots & (HeadFaceSlotBit | HairSlotBit)) != 0)
                        headHides |= HairSlotBit;
                    hides = headHides;
                }

                result.Add(new MeshOverride
                {
                    Key = key,
                    MeshPath = meshPath,
                    BipedSlots = slots,
                    HidesSlots = hides,
                    Kind = isHead ? MeshOverrideKind.Headgear : MeshOverrideKind.Armor,
                    Textures = textures,
                    AlternateTextures = alternateTextures,
                    AllowLoadOrderFallback = true,
                });
            }
        }

        // ── Record helpers ───────────────────────────────────────────────────────────────

        private static bool IsFemale(INpcGetter npc) =>
            npc.Configuration.Flags.HasFlag(NpcConfiguration.Flag.Female);

        private static INpcGetter ResolveTraitsTemplate(INpcGetter npc, ILinkCache linkCache)
        {
            var current = npc;
            for (int i = 0; i < 10; i++)
            {
                if (!current.Configuration.TemplateFlags.HasFlag(NpcConfiguration.TemplateFlag.Traits)) break;
                if (current.Template == null || current.Template.IsNull) break;
                if (!linkCache.TryResolve<INpcGetter>(current.Template.FormKey, out var next)) break;
                current = next;
            }
            return current;
        }

        private static IArmorGetter? ResolveWornArmor(INpcGetter npcGetter, ILinkCache linkCache)
        {
            if (npcGetter.WornArmor != null && !npcGetter.WornArmor.IsNull &&
                linkCache.TryResolve<IArmorGetter>(npcGetter.WornArmor.FormKey, out var wornArmor))
            {
                return wornArmor;
            }

            if (!npcGetter.Race.IsNull &&
                linkCache.TryResolve<IRaceGetter>(npcGetter.Race.FormKey, out var race) &&
                race.Skin != null && !race.Skin.IsNull &&
                linkCache.TryResolve<IArmorGetter>(race.Skin.FormKey, out var raceSkin))
            {
                return raceSkin;
            }

            return null;
        }

        /// <summary>The race's ArmorRace (RNAM) - what the engine actually matches armatures
        /// against. Custom-race followers point it at a vanilla race so vanilla armatures apply;
        /// comparing the NPC's own race alone would drop their whole body.</summary>
        private static FormKey? ResolveArmorRaceKey(INpcGetter npcGetter, ILinkCache linkCache)
        {
            if (npcGetter.Race.IsNull) return null;
            if (!linkCache.TryResolve<IRaceGetter>(npcGetter.Race.FormKey, out var race)) return null;
            if (race.ArmorRace.IsNull) return null;
            var armorRace = race.ArmorRace.FormKey;
            return armorRace.Equals(race.FormKey) ? null : armorRace;
        }

        private static bool ArmaNamesRace(IArmorAddonGetter arma, FormKey? npcRaceKey, FormKey? armorRaceKey)
        {
            if (npcRaceKey == null) return true;
            if (arma.Race != null && !arma.Race.IsNull)
            {
                var armaRace = arma.Race.FormKey;
                if (armaRace.Equals(npcRaceKey.Value)) return true;
                if (armorRaceKey.HasValue && armaRace.Equals(armorRaceKey.Value)) return true;
            }
            if (arma.AdditionalRaces != null)
            {
                foreach (var addRace in arma.AdditionalRaces)
                {
                    if (addRace == null || addRace.IsNull) continue;
                    var addKey = addRace.FormKey;
                    if (addKey.Equals(npcRaceKey.Value)) return true;
                    if (armorRaceKey.HasValue && addKey.Equals(armorRaceKey.Value)) return true;
                }
            }
            return false;
        }

        private static string? GetWorldModelPath(IArmorAddonGetter armaGetter, NpcGender sex)
        {
            if (armaGetter.WorldModel == null) return null;
            var model = sex == NpcGender.Female ? armaGetter.WorldModel.Female : armaGetter.WorldModel.Male;
            if (model?.File == null) return null;
            string path = model.File.GivenPath;
            if (string.IsNullOrWhiteSpace(path)) return null;
            return PrefixRoot(path, "meshes");
        }

        private static Dictionary<int, string> ResolveTxstTextures(
            IArmorAddonGetter armaGetter, NpcGender sex, ILinkCache linkCache)
        {
            var result = new Dictionary<int, string>();
            try
            {
                if (armaGetter.SkinTexture == null) return result;
                var skinTextureLink = sex == NpcGender.Female ? armaGetter.SkinTexture.Female : armaGetter.SkinTexture.Male;
                if (skinTextureLink == null || skinTextureLink.IsNull) return result;
                if (!linkCache.TryResolve<ITextureSetGetter>(skinTextureLink.FormKey, out var txst)) return result;
                PopulateTxstSlots(txst, result);
            }
            catch
            {
                // A malformed TXST just leaves the NIF's embedded textures in place.
            }
            return result;
        }

        private static List<(string ShapeName, int ShapeIndex, Dictionary<int, string> Slots)>
            ResolveAlternateTextures(IArmorAddonGetter armaGetter, NpcGender sex, ILinkCache linkCache)
        {
            var result = new List<(string, int, Dictionary<int, string>)>();
            try
            {
                var model = sex == NpcGender.Female ? armaGetter.WorldModel?.Female : armaGetter.WorldModel?.Male;
                var alts = model?.AlternateTextures;
                if (alts == null || alts.Count == 0) return result;

                foreach (var alt in alts)
                {
                    if (alt == null) continue;
                    string shapeName = alt.Name ?? string.Empty;
                    int shapeIndex = alt.Index;
                    if (string.IsNullOrWhiteSpace(shapeName) && shapeIndex < 0) continue;
                    if (alt.NewTexture.IsNull) continue;
                    if (!linkCache.TryResolve<ITextureSetGetter>(alt.NewTexture.FormKey, out var txst)) continue;

                    var slots = new Dictionary<int, string>();
                    PopulateTxstSlots(txst, slots);
                    if (slots.Count > 0) result.Add((shapeName, shapeIndex, slots));
                }
            }
            catch
            {
                // Same policy as ResolveTxstTextures.
            }
            return result;
        }

        /// <summary>Maps a TextureSet's fields onto the renderer's NIF-order slot indices. The
        /// dual-purpose TX02 goes to both slot 2 (subsurface, skin shaders) and slot 5 (env mask,
        /// env-mapped gear); explicit height wins slot 3 over a detail map. This ordering carries
        /// audit history in NPC Plugin Chooser 2 - keep it in sync with its PopulateTxstSlots.</summary>
        private static void PopulateTxstSlots(ITextureSetGetter txst, Dictionary<int, string> slots)
        {
            void TryAdd(int slot, string? path)
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                slots[slot] = PrefixRoot(path, "textures");
            }

            TryAdd(0, txst.Diffuse?.DataRelativePath.Path);
            TryAdd(1, txst.NormalOrGloss?.DataRelativePath.Path);
            TryAdd(2, txst.EnvironmentMaskOrSubsurfaceTint?.DataRelativePath.Path);
            TryAdd(5, txst.EnvironmentMaskOrSubsurfaceTint?.DataRelativePath.Path);
            TryAdd(3, txst.GlowOrDetailMap?.DataRelativePath.Path);
            TryAdd(3, txst.Height?.DataRelativePath.Path);
            TryAdd(4, txst.Environment?.DataRelativePath.Path);
            TryAdd(6, txst.Multilayer?.DataRelativePath.Path);
            TryAdd(7, txst.BacklightMaskOrSpecular?.DataRelativePath.Path);
        }

        private static string PrefixRoot(string path, string root)
        {
            if (path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }
            return root + "\\" + path;
        }

        private static string BuildFaceGenPath(FormKey formKey) =>
            "meshes\\actors\\character\\FaceGenData\\FaceGeom\\" + formKey.ModKey.FileName + "\\" +
            formKey.ID.ToString("X8") + ".nif";

        private static string BuildFaceTintPath(FormKey formKey) =>
            "textures\\actors\\character\\FaceGenData\\FaceTint\\" + formKey.ModKey.FileName + "\\" +
            formKey.ID.ToString("X8") + ".dds";

        private static string? ResolveSkeletonPath(INpcGetter npcGetter, NpcGender sex, ILinkCache linkCache)
        {
            if (npcGetter.Race.IsNull) return null;
            if (!linkCache.TryResolve<IRaceGetter>(npcGetter.Race.FormKey, out var race)) return null;
            if (race.SkeletalModel == null) return null;
            var skelModel = sex == NpcGender.Female ? race.SkeletalModel.Female : race.SkeletalModel.Male;
            if (skelModel?.File == null) return null;
            string path = skelModel.File.GivenPath;
            if (string.IsNullOrWhiteSpace(path)) return null;
            return PrefixRoot(path, "meshes");
        }

        /// <summary>Shape names of the NPC's Eyes head parts (EditorID + ExtraParts' EditorIDs -
        /// FaceGen bakes one shape per part, named after it), so the renderer classifies custom
        /// eye meshes correctly. Record-attached parts only; the renderer's name heuristic remains
        /// the fallback for race-default eyes.</summary>
        private static IReadOnlySet<string> CollectEyeShapeNames(INpcGetter npcGetter, ILinkCache linkCache)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var hpLink in npcGetter.HeadParts)
            {
                if (hpLink.IsNull) continue;
                if (!linkCache.TryResolve<IHeadPartGetter>(hpLink.FormKey, out var headPart)) continue;
                if (headPart.Type != HeadPart.TypeEnum.Eyes) continue;
                AddHeadPartNames(headPart, linkCache, result, depth: 0);
            }
            return result;
        }

        private static void AddHeadPartNames(IHeadPartGetter headPart, ILinkCache linkCache,
            HashSet<string> names, int depth)
        {
            if (depth > 4) return;
            if (!string.IsNullOrWhiteSpace(headPart.EditorID)) names.Add(headPart.EditorID);
            foreach (var extraLink in headPart.ExtraParts)
            {
                if (extraLink.IsNull) continue;
                if (!linkCache.TryResolve<IHeadPartGetter>(extraLink.FormKey, out var extra)) continue;
                AddHeadPartNames(extra, linkCache, names, depth + 1);
            }
        }
    }
}
