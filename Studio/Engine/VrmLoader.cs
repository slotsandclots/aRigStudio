using System.Runtime.InteropServices;

namespace Studio;

public static class VrmLoader
{
    static readonly string[] CanonicalBones =
    [
        "root", "hips", "spine", "chest", "upperChest", "neck", "head",
        "leftEye", "rightEye",
        "leftShoulder", "leftUpperArm", "leftLowerArm", "leftHand",
        "leftThumbProximal", "leftThumbIntermediate", "leftThumbDistal",
        "leftIndexProximal", "leftIndexIntermediate", "leftIndexDistal",
        "leftMiddleProximal", "leftMiddleIntermediate", "leftMiddleDistal",
        "leftRingProximal", "leftRingIntermediate", "leftRingDistal",
        "leftLittleProximal", "leftLittleIntermediate", "leftLittleDistal",
        "rightShoulder", "rightUpperArm", "rightLowerArm", "rightHand",
        "rightThumbProximal", "rightThumbIntermediate", "rightThumbDistal",
        "rightIndexProximal", "rightIndexIntermediate", "rightIndexDistal",
        "rightMiddleProximal", "rightMiddleIntermediate", "rightMiddleDistal",
        "rightRingProximal", "rightRingIntermediate", "rightRingDistal",
        "rightLittleProximal", "rightLittleIntermediate", "rightLittleDistal",
        "leftUpperLeg", "leftLowerLeg", "leftFoot", "leftToes",
        "rightUpperLeg", "rightLowerLeg", "rightFoot", "rightToes"
    ];

    public static string FindBaseVrm(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            string full = Path.GetFullPath(explicitPath);
            if (File.Exists(full)) return full;
            throw new FileNotFoundException($"The selected base VRM is missing. Restore it at {full}.", full);
        }
        // A working directory can contain another project's vendor tree.
        // Prefer the exact base distributed with this build.
        foreach (string root in CharacterRecipe.SearchRoots().Prepend(AppContext.BaseDirectory))
        {
            string p = Path.Combine(root, "vendor", "vroid-base-female", "Base_Female.vrm");
            if (File.Exists(p)) return Path.GetFullPath(p);
        }
        throw new FileNotFoundException("Could not locate vendor/vroid-base-female/Base_Female.vrm from working directory or AppContext.BaseDirectory.");
    }

    sealed record CachedVrm(DateTime LastWriteUtc, byte[] JsonBytes, byte[] Bin, System.Collections.Concurrent.ConcurrentDictionary<int, (int[] Pixels, int W, int H)> Images);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, CachedVrm> VrmCache = new(StringComparer.Ordinal);

    static CachedVrm LoadCachedVrm(string path)
    {
        DateTime stamp = File.GetLastWriteTimeUtc(path);
        if (VrmCache.TryGetValue(path, out var cached) && cached.LastWriteUtc == stamp)
            return cached;

        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 20 || BitConverter.ToUInt32(bytes, 0) != 0x46546C67u)
            throw new InvalidDataException("Invalid VRM/GLB header.");

        int jsonLen = BitConverter.ToInt32(bytes, 12);
        byte[] jsonBytes = bytes.AsSpan(20, jsonLen).ToArray();
        int binOffset = 20 + jsonLen;
        int binLen = BitConverter.ToInt32(bytes, binOffset);
        byte[] bin = bytes.AsSpan(binOffset + 8, binLen).ToArray();

        var fresh = new CachedVrm(stamp, jsonBytes, bin, new());
        VrmCache[path] = fresh;
        return fresh;
    }

    internal static int[] SkeletonParents(JsonArray nodes)
    {
        var parents = new int[nodes.Count];
        Array.Fill(parents, -1);
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is not JsonObject node || node["children"] is not (null or JsonArray))
                throw new InvalidDataException("Damaged VRM skeleton: invalid joint data.");
            if (node["children"] is not JsonArray children) continue;
            foreach (var child in children)
            {
                if (child is not JsonValue value || !value.TryGetValue<int>(out int index) ||
                    (uint)index >= (uint)nodes.Count || parents[index] != -1)
                    throw new InvalidDataException("Damaged VRM skeleton: a joint is missing or has multiple parents.");
                parents[index] = i;
            }
        }

        // Check every component, including disconnected joints. Avoid recursion on deep files.
        var checkedPath = new bool[nodes.Count];
        var visiting = new bool[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
        {
            for (int j = i; j >= 0 && !checkedPath[j]; j = parents[j])
            {
                if (visiting[j])
                    throw new InvalidDataException("Damaged VRM skeleton: joint parents form a cycle. Please re-export the character.");
                visiting[j] = true;
            }
            for (int j = i; j >= 0 && !checkedPath[j]; j = parents[j]) checkedPath[j] = true;
        }
        return parents;
    }

    public static Rig LoadBase(BodySpec? body = null, FaceSpec? face = null, string? vrmPath = null)
    {
        body ??= new BodySpec();
        face ??= new FaceSpec();

        string path = FindBaseVrm(vrmPath);
        var vrm = LoadCachedVrm(path);
        var gltf = JsonNode.Parse(vrm.JsonBytes)!;
        byte[] bin = vrm.Bin;

        var nodes = gltf["nodes"] as JsonArray ?? throw new InvalidDataException("Damaged VRM skeleton: missing joints.");
        var parentNode = SkeletonParents(nodes);

        // Compute world position of every glTF node flipped 180 deg around Y (x => -x, z => -z) so base faces +Z.
        var nodeWorld = new V[nodes.Count];
        V ComputeWorld(int idx)
        {
            V p = V.Zero;
            int cur = idx;
            while (cur >= 0)
            {
                if (nodes[cur]?["translation"] is JsonArray t)
                    p += new V(-t[0]!.GetValue<float>(), t[1]!.GetValue<float>(), -t[2]!.GetValue<float>());
                cur = parentNode[cur];
            }
            return p;
        }
        for (int i = 0; i < nodes.Count; i++) nodeWorld[i] = ComputeWorld(i);

        // Extract 54 VRM humanoid bones
        var humanNodes = new Dictionary<string, int>(StringComparer.Ordinal);
        var nodeToBone = new Dictionary<int, string>();
        foreach (var hb in gltf["extensions"]!["VRM"]!["humanoid"]!["humanBones"]!.AsArray())
        {
            string bName = hb!["bone"]!.ToString();
            int nIdx = Rig.Index(hb["node"]);
            humanNodes[bName] = nIdx;
            nodeToBone[nIdx] = bName;
        }

        var boneIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var boneWorld = new V[CanonicalBones.Length];
        var boneParentName = new string[CanonicalBones.Length];

        for (int i = 0; i < CanonicalBones.Length; i++)
        {
            string bName = CanonicalBones[i];
            boneIndex[bName] = i;
            if (bName == "root")
            {
                boneWorld[i] = V.Zero;
                boneParentName[i] = "";
                continue;
            }
            if (!humanNodes.TryGetValue(bName, out int nIdx))
                throw new InvalidDataException($"Base VRM missing humanoid bone \"{bName}\".");
            boneWorld[i] = nodeWorld[nIdx];
            int p = parentNode[nIdx];
            string pName = "root";
            while (p >= 0)
            {
                if (nodeToBone.TryGetValue(p, out string? found)) { pName = found; break; }
                p = parentNode[p];
            }
            boneParentName[i] = pName;
        }

        // Map every skin joint index to kept 55-bone index (remapping J_Sec_* to nearest humanoid ancestor)
        int[] BuildSkinRemap(JsonNode skinNode)
        {
            var joints = skinNode["joints"]!.AsArray();
            var remap = new int[joints.Count];
            for (int i = 0; i < joints.Count; i++)
            {
                int nIdx = Rig.Index(joints[i]);
                int cur = nIdx;
                int mapped = boneIndex["hips"];
                while (cur >= 0)
                {
                    if (nodeToBone.TryGetValue(cur, out string? found)) { mapped = boneIndex[found]; break; }
                    cur = parentNode[cur];
                }
                remap[i] = mapped;
            }
            return remap;
        }

        var skinRemaps = gltf["skins"]!.AsArray().Select(s => BuildSkinRemap(s!)).ToArray();

        // Decode helpers (respect accessor byteOffset and componentType)
        ReadOnlySpan<byte> AccessorBytes(int accIdx, out int count, out int compType)
        {
            var acc = gltf["accessors"]![accIdx]!;
            int bvIdx = Rig.Index(acc["bufferView"]);
            var bv = gltf["bufferViews"]![bvIdx]!;
            int bvOff = bv["byteOffset"]?.GetValue<int>() ?? 0;
            int accOff = acc["byteOffset"]?.GetValue<int>() ?? 0;
            int bvLen = Rig.Index(bv["byteLength"]);
            count = Rig.Index(acc["count"]);
            compType = Rig.Index(acc["componentType"]);
            return bin.AsSpan(bvOff + accOff, bvLen - accOff);
        }

        V[] ReadVec3Flipped(int accIdx)
        {
            var span = AccessorBytes(accIdx, out int count, out _);
            var raw = MemoryMarshal.Cast<byte, V>(span).Slice(0, count);
            var dst = new V[count];
            for (int i = 0; i < count; i++)
                dst[i] = new V(-raw[i].X, raw[i].Y, -raw[i].Z);
            return dst;
        }

        Vector2[] ReadVec2(int accIdx)
        {
            var span = AccessorBytes(accIdx, out int count, out _);
            return MemoryMarshal.Cast<byte, Vector2>(span).Slice(0, count).ToArray();
        }

        int[] ReadIndices(int accIdx)
        {
            var span = AccessorBytes(accIdx, out int count, out int compType);
            var dst = new int[count];
            if (compType == 5125)
                MemoryMarshal.Cast<byte, int>(span).Slice(0, count).CopyTo(dst);
            else if (compType == 5123)
            {
                var u16 = MemoryMarshal.Cast<byte, ushort>(span).Slice(0, count);
                for (int i = 0; i < count; i++) dst[i] = u16[i];
            }
            else
            {
                for (int i = 0; i < count; i++) dst[i] = span[i];
            }
            return dst;
        }

        (ushort[] bones, float[] weights) ReadSkinWeights(int jAcc, int wAcc, int[] remap)
        {
            var jSpan = AccessorBytes(jAcc, out int vCount, out int jComp);
            var wSpan = AccessorBytes(wAcc, out _, out _);
            var rawW = MemoryMarshal.Cast<byte, float>(wSpan).Slice(0, vCount * 4);
            var bones = new ushort[vCount * 4];
            var weights = new float[vCount * 4];

            ReadOnlySpan<ushort> j16 = jComp == 5123 ? MemoryMarshal.Cast<byte, ushort>(jSpan).Slice(0, vCount * 4) : default;
            for (int v = 0; v < vCount; v++)
            {
                int b0 = 0, b1 = 0, b2 = 0, b3 = 0;
                float w0 = 0, w1 = 0, w2 = 0, w3 = 0;
                int used = 0;
                for (int k = 0; k < 4; k++)
                {
                    float w = rawW[v * 4 + k];
                    if (w <= 1e-6f) continue;
                    int rawJ = jComp == 5123 ? j16[v * 4 + k] : jSpan[v * 4 + k];
                    int mapped = rawJ >= 0 && rawJ < remap.Length ? remap[rawJ] : 0;
                    if (used > 0 && b0 == mapped) w0 += w;
                    else if (used > 1 && b1 == mapped) w1 += w;
                    else if (used > 2 && b2 == mapped) w2 += w;
                    else if (used > 3 && b3 == mapped) w3 += w;
                    else
                    {
                        if (used == 0) { b0 = mapped; w0 = w; used = 1; }
                        else if (used == 1) { b1 = mapped; w1 = w; used = 2; }
                        else if (used == 2) { b2 = mapped; w2 = w; used = 3; }
                        else { b3 = mapped; w3 = w; used = 4; }
                    }
                }
                float sum = w0 + w1 + w2 + w3;
                if (sum <= 1e-6f) { b0 = boneIndex["hips"]; w0 = 1f; sum = 1f; }
                float inv = 1f / sum;
                bones[v * 4] = (ushort)b0; weights[v * 4] = w0 * inv;
                bones[v * 4 + 1] = (ushort)b1; weights[v * 4 + 1] = w1 * inv;
                bones[v * 4 + 2] = (ushort)b2; weights[v * 4 + 2] = w2 * inv;
                bones[v * 4 + 3] = (ushort)b3; weights[v * 4 + 3] = w3 * inv;
            }
            return (bones, weights);
        }

        (int[] pixels, int w, int h)? ReadTexture(JsonNode mat)
        {
            if (mat["pbrMetallicRoughness"]?["baseColorTexture"] is not { } tex) return null;
            int texIdx = Rig.Index(tex["index"]);
            int imgIdx = Rig.Index(gltf["textures"]![texIdx]!["source"]);
            int bvIdx = Rig.Index(gltf["images"]![imgIdx]!["bufferView"]);
            var decoded = vrm.Images.GetOrAdd(bvIdx, idx =>
            {
                var bv = gltf["bufferViews"]![idx]!;
                int off = bv["byteOffset"]?.GetValue<int>() ?? 0;
                int len = Rig.Index(bv["byteLength"]);
                return Png.Read(bin.AsSpan(off, len));
            });
            return ((int[])decoded.Pixels.Clone(), decoded.W, decoded.H);
        }

        var rig = new Rig("Empty") { Procedural = true };

        // Map mesh index -> skin index
        var meshSkin = new Dictionary<int, int>();
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i]?["mesh"] != null && nodes[i]?["skin"] != null)
                meshSkin[Rig.Index(nodes[i]!["mesh"])] = Rig.Index(nodes[i]!["skin"]);
        }

        var targetSkinRgb = RecipeColor.Parse(body.Skin, 0xFFE4D8);
        var skinShadowRgb = RecipeColor.Parse(body.SkinShadow, 0xDBA4A4);
        var rimRgb = RecipeColor.Parse(body.RimColor, 0xFFFFFF);
        float skinSss = Math.Clamp(body.Sss, 0f, 1f);
        int skinSssRgb = RecipeColor.Parse(body.SssColor, 0xE86C58);
        float skinRough = Math.Clamp(body.SkinRoughness, 0.15f, 0.95f);
        float skinSpec = Math.Clamp(body.SkinSpecular, 0f, 1.2f), skinGlow = .2f * Math.Clamp(body.SkinGlow, 0f, 1f);
        float skinCoat = Math.Clamp(body.SkinClearcoat, 0f, 0.8f);
        var eyeRgb = RecipeColor.Parse(face.Eyes.Color, 0x3AA0C8);
        var browRgb = RecipeColor.Parse(face.BrowColor, 0x4A3C54);
        int? eyelineRgb = face.EyelineColor != null ? RecipeColor.Parse(face.EyelineColor, 0x241B24) : null;

        // Reference average skin RGB sampled from Face_00_SKIN so Body and Face match 100% seamlessly
        (float r, float g, float b)? refSkinMean = null;

        var meshes = gltf["meshes"]!.AsArray();
        var materials = gltf["materials"]!.AsArray();

        // 1) Process Body.baked -> merge Body_00_SKIN primitives into skin_body (OPAQUE, zero holes)
        // First find Face_00_SKIN texture to compute exact reference skin tone
        foreach (var mesh in meshes)
        {
            foreach (var pr in mesh!["primitives"]!.AsArray())
            {
                var mat = materials[Rig.Index(pr!["material"])]!;
                string mName = mat["name"]!.ToString();
                if (mName.Contains("Face_00_SKIN", StringComparison.OrdinalIgnoreCase))
                {
                    if (ReadTexture(mat) is { } ft)
                    {
                        refSkinMean = SampleAverageSkin(ft.pixels, ft.w, ft.h);
                        break;
                    }
                }
            }
            if (refSkinMean != null) break;
        }

        for (int mi = 0; mi < meshes.Count; mi++)
        {
            var mesh = meshes[mi]!;
            string meshName = mesh["name"]?.ToString() ?? "";
            int skinIdx = meshSkin.GetValueOrDefault(mi, 0);
            int[] remap = skinRemaps[skinIdx];

            if (meshName.StartsWith("Body", StringComparison.OrdinalIgnoreCase))
            {
                var skinPrims = new List<JsonNode>();
                JsonNode? skinMat = null;
                foreach (var pr in mesh["primitives"]!.AsArray())
                {
                    var mat = materials[Rig.Index(pr!["material"])]!;
                    string mName = mat["name"]!.ToString();
                    if (mName.Contains("Body_00_SKIN", StringComparison.OrdinalIgnoreCase))
                    {
                        skinPrims.Add(pr);
                        skinMat ??= mat;
                    }
                }
                if (skinPrims.Count > 0 && skinMat != null)
                {
                    var bodySurf = MergePrimitives("skin_body", skinPrims, remap, ReadVec3Flipped, ReadVec2, ReadIndices, ReadSkinWeights, morphCount: 0);
                    bodySurf.Alpha = "OPAQUE";
                    bodySurf.TwoSided = false;
                    bodySurf.MaterialGroup = "Skin";
                    bodySurf.Color = 0xffffff;
                    bodySurf.Tint = 0xffffff;
                    if (ReadTexture(skinMat) is { } tex)
                    {
                        var mean = refSkinMean ?? SampleAverageSkin(tex.pixels, tex.w, tex.h);
                        refSkinMean ??= mean;
                        CleanBodySkinTexture(tex.pixels, mean, targetSkinRgb, MaleBody.Wanted(body) || body.SkinGlow > 0);
                        bodySurf.Pixels = tex.pixels;
                        bodySurf.W = tex.w;
                        bodySurf.H = tex.h;
                    }
                    bodySurf.Style = new MaterialStyle
                    {
                        Roughness = skinRough,
                        Specular = skinSpec, Emissive = skinGlow,
                        Clearcoat = skinCoat,
                        ClearcoatRoughness = 0.22f,
                        Rim = skinSpec > 0.30f ? 0.48f : 0.30f,
                        RimColor = rimRgb,
                        ShadowTint = skinShadowRgb,
                        ShadowShift = 0.08f,
                        Sss = skinSss,
                        SssColor = skinSssRgb,
                        Outline = true,
                        ReceiveShadow = true
                    };
                    rig.Parts.Add(bodySurf);
                }
            }
            else if (meshName.StartsWith("Face", StringComparison.OrdinalIgnoreCase))
            {
                var prims = mesh["primitives"]!.AsArray();
                if (prims.Count > 0 && prims[0]?["extras"]?["targetNames"] is JsonArray tNames)
                {
                    rig.Expressions = tNames.Select(n => StripMorphPrefix(n!.ToString())).ToArray();
                }
                int morphCount = rig.Expressions.Length;

                // Group face primitives by material index so duplicate Face_00_SKIN primitives merge cleanly
                var groups = new List<(int matIdx, List<JsonNode> list)>();
                foreach (var pr in prims)
                {
                    int matIdx = Rig.Index(pr!["material"]);
                    var existing = groups.Find(g => g.matIdx == matIdx);
                    if (existing.list != null) existing.list.Add(pr);
                    else groups.Add((matIdx, [pr]));
                }

                foreach (var (matIdx, list) in groups)
                {
                    var mat = materials[matIdx]!;
                    string rawName = mat["name"]!.ToString();
                    string shortName = CleanFaceName(rawName);
                    if (shortName == "face_eye_extra") continue; // Skip unused empty extra overlay
                    if (shortName == "face_eyelash" && !face.Eyes.Lashes) continue;

                    var surf = MergePrimitives(shortName, list, remap, ReadVec3Flipped, ReadVec2, ReadIndices, ReadSkinWeights, morphCount);
                    surf.MaterialGroup = "Face";
                    surf.Alpha = mat["alphaMode"]?.ToString() ?? "OPAQUE";
                    surf.Cutoff = mat["alphaCutoff"]?.GetValue<float>() ?? 0.5f;
                    surf.TwoSided = mat["doubleSided"]?.GetValue<bool>() ?? false;
                    surf.Color = mat["pbrMetallicRoughness"]?["baseColorFactor"] is { } f ? Rig.ToColor(Rig.ArrayOf(f)) : 0xffffff;
                    surf.Tint = surf.Color;

                    if (ReadTexture(mat) is { } tex)
                    {
                        if (shortName == "face_skin")
                        {
                            var mean = refSkinMean ?? SampleAverageSkin(tex.pixels, tex.w, tex.h);
                            refSkinMean ??= mean;
                            FillMaskedSkinHolesAndRecolor(tex.pixels, mean, targetSkinRgb);
                            FaceFinish.MatchBody(tex.pixels, targetSkinRgb);
                            if (MaleBody.Wanted(body)) FaceFinish.EvenSkin(tex.pixels, tex.w, tex.h, targetSkinRgb);
                            FaceFinish.CleanChin(tex.pixels, tex.w, tex.h);
                            if (MaleBody.Wanted(body)) FaceFinish.DrawMale(surf, tex.pixels, tex.w, tex.h, targetSkinRgb, MaleBody.Drawn(targetSkinRgb));
                            surf.Alpha = "OPAQUE";
                            surf.Color = 0xffffff;
                            surf.Tint = 0xffffff;
                        }
                        else if (shortName == "face_eye_iris")
                        {
                            FaceFinish.PaintIris(tex.pixels, tex.w, tex.h, eyeRgb,
                                face.Eyes.Glow is { } glow ? RecipeColor.Parse(glow, eyeRgb) : null,
                                Math.Clamp(face.Eyes.Depth, 0, 1), face.Eyes.Detail);
                            surf.Color = 0xffffff;
                            surf.Tint = 0xffffff;
                        }
                        else if (shortName == "face_eye_highlight")
                        {
                            FaceFinish.PaintHighlight(tex.pixels, tex.w, tex.h, RecipeColor.Parse(face.Eyes.Highlight, 0xffffff));
                            surf.Color = 0xffffff;
                            surf.Tint = 0xffffff;
                        }
                        else if (shortName == "face_brow")
                        {
                            RecolorSolidAlphaTexture(tex.pixels, browRgb);
                            if (MaleBody.Wanted(body)) FaceFinish.JoinBrows(tex.pixels, tex.w, tex.h);
                            surf.Color = 0xffffff;
                            surf.Tint = 0xffffff;
                        }
                        else if ((shortName == "face_eyeline" || shortName == "face_eyelash") && eyelineRgb.HasValue)
                        {
                            RecolorSolidAlphaTexture(tex.pixels, eyelineRgb.Value);
                            surf.Color = 0xffffff;
                            surf.Tint = 0xffffff;
                        }
                        if (shortName == "face_eyeline" && face.Eyes.LineWeight < 1f) FaceFinish.ThinLidLine(tex.pixels, tex.w, tex.h, Math.Clamp(face.Eyes.LineWeight, .3f, 1f));
                        surf.Pixels = tex.pixels;
                        surf.W = tex.w;
                        surf.H = tex.h;
                    }

                    surf.Style = FaceStyleFor(shortName, skinShadowRgb, rimRgb, face.OverHairAlpha, skinSss, skinSssRgb, skinRough, skinSpec, skinCoat);
                    if (shortName == "face_skin") surf.Style.Emissive = skinGlow;
                    rig.Parts.Add(surf);
                }
            }
        }

        FaceFinish.SizeIris(rig, Math.Clamp(face.Eyes.IrisSize, .8f, 1.3f));
        FaceFinish.RestMouth(rig, Math.Clamp(face.Smile, -1, 1));
        FaceFinish.OpenMouth(rig);

        // Apply recipe body proportion scaling & smooth anatomical shaping BEFORE hair & garments
        body.CheckFit();
        bool male = MaleBody.Wanted(body);
        ApplyBodyProportions(rig, boneWorld, boneIndex, male ? MaleBody.Neutral(body) : body);
        if (male)
        {
            MaleBody.Shape(rig, boneWorld, boneIndex, body);
            MaleBody.Paint(rig, boneWorld, boneIndex, body, MaleBody.Drawn(targetSkinRgb), !face.MaleHead);
            RecomputeWeldedSmoothNormals(rig.Parts.Single(p => p.Name == "skin_body"));
        }

        else if (face.ChinShadow > 0)
            MaleBody.PaintChinShadow(rig, boneWorld, boneIndex, Math.Clamp(face.ChinShadow, 0, 1), RecipeColor.Scale(RecipeColor.Lerp(targetSkinRgb, skinShadowRgb, .8f), .80f));
        if (face.Eyes.LidShadow > 0) FaceFinish.ShadeUnderLid(rig, Math.Clamp(face.Eyes.LidShadow, 0, 1));
        if (face.LipLine > 0) FaceFinish.DrawLips(rig, Math.Clamp(face.LipLine, 0, 1), targetSkinRgb);
        if (face.SoftEars > 0 && rig.Parts.Find(p => p.Name == "face_skin") is { } eared) FaceFinish.SoftenEars(eared, Math.Clamp(face.SoftEars, 0, 1), targetSkinRgb);

        // Stamp subtle warm cleavage/underbust shading on curvy skin_body (keeps fair skin r>=165!)
        if (!male && (body.Bust >= 1.25f || body.Cleavage >= 0.25f) && rig.Parts.Find(p => p.Name == "skin_body") is { } shadedBody && shadedBody.Pixels != null)
            PaintAnatomicalBustShading(shadedBody, boneWorld, boneIndex, body, targetSkinRgb, skinShadowRgb);

        // Stamp optional crisp deltoid arm decal (e.g. "07" on Nyx's left upper arm)
        if (!string.IsNullOrWhiteSpace(body.ArmDecal) && rig.Parts.Find(p => p.Name == "skin_body") is { } decalBody && decalBody.Pixels != null)
        {
            int decalRgb = RecipeColor.Parse(body.ArmDecalColor, 0x262838);
            StampLeftDeltoidDecal(decalBody, boneWorld, boneIndex, body.ArmDecal.Trim(), decalRgb);
        }

        // Set joint centres before computing parent offsets, bind matrices and garment fits.
        if (body.FitsArms)
            ArmFit.Apply(rig.Parts.Single(p => p.Name == "skin_body"), boneWorld, boneIndex, boneParentName, body);
        if (body.SocketSpacing != 1f)
            FitPelvis(rig.Parts.Single(p => p.Name == "skin_body"), boneWorld, boneIndex, body.SocketSpacing);

        if (body.BendSupport > 0)
            LegFit.Apply(rig.Parts.Single(p => p.Name == "skin_body"), boneWorld, boneIndex, body.BendSupport);
        if (body.TwistSupport > 0)
            ForearmFit.Apply(rig.Parts.Single(p => p.Name == "skin_body"), boneWorld, boneIndex, body.TwistSupport);

        // Build final 55-bone Joint hierarchy with local offsets from shaped world positions
        rig.Base.Clear();
        for (int i = 0; i < CanonicalBones.Length; i++)
        {
            string bName = CanonicalBones[i];
            string pName = boneParentName[i];
            V offset = pName == "" ? boneWorld[i] : boneWorld[i] - boneWorld[boneIndex[pName]];
            rig.Base.Add(new Joint(bName, pName, offset));
        }

        rig.InitProceduralShares();
        return rig;
    }

    static Surface MergePrimitives(
        string name,
        List<JsonNode> prims,
        int[] remap,
        Func<int, V[]> readVec3,
        Func<int, Vector2[]> readVec2,
        Func<int, int[]> readIndices,
        Func<int, int, int[], (ushort[], float[])> readWeights,
        int morphCount)
    {
        var verts = new List<V>();
        var norms = new List<V>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();
        var bones = new List<ushort>();
        var weights = new List<float>();
        var morphLists = morphCount > 0 ? Enumerable.Range(0, morphCount).Select(_ => new List<V>()).ToArray() : [];

        foreach (var pr in prims)
        {
            int vBase = verts.Count;
            var attr = pr["attributes"]!;
            var pos = readVec3(Rig.Index(attr["POSITION"]));
            var nrm = readVec3(Rig.Index(attr["NORMAL"]));
            var uv = attr["TEXCOORD_0"] != null ? readVec2(Rig.Index(attr["TEXCOORD_0"])) : new Vector2[pos.Length];
            var (b, w) = readWeights(Rig.Index(attr["JOINTS_0"]), Rig.Index(attr["WEIGHTS_0"]), remap);
            var idx = readIndices(Rig.Index(pr["indices"]));

            verts.AddRange(pos);
            norms.AddRange(nrm);
            uvs.AddRange(uv);
            bones.AddRange(b);
            weights.AddRange(w);
            for (int i = 0; i < idx.Length; i++) indices.Add(idx[i] + vBase);

            if (morphCount > 0)
            {
                var targets = pr["targets"]?.AsArray();
                for (int m = 0; m < morphCount; m++)
                {
                    if (targets != null && m < targets.Count && targets[m]?["POSITION"] != null)
                        morphLists[m].AddRange(readVec3(Rig.Index(targets[m]!["POSITION"])));
                    else
                        morphLists[m].AddRange(new V[pos.Length]);
                }
            }
        }

        return new Surface
        {
            Name = name,
            Vertices = verts.ToArray(),
            Normals = norms.ToArray(),
            Uv = uvs.ToArray(),
            Indices = indices.ToArray(),
            Bones = bones.ToArray(),
            Weights = weights.ToArray(),
            Morphs = morphLists.Select(l => l.ToArray()).ToArray()
        };
    }

    static string StripMorphPrefix(string raw)
    {
        const string prefix = "Face.M_F00_000_00_Fcl_";
        if (raw.StartsWith(prefix, StringComparison.Ordinal))
            return raw[prefix.Length..];
        int idx = raw.IndexOf("Fcl_", StringComparison.Ordinal);
        return idx >= 0 ? raw[(idx + 4)..] : raw;
    }

    static string CleanFaceName(string raw)
    {
        string lower = raw.ToLowerInvariant();
        if (lower.Contains("face_00_skin")) return "face_skin";
        if (lower.Contains("facemouth")) return "face_mouth";
        if (lower.Contains("eyewhite")) return "face_eye_white";
        if (lower.Contains("faceeyeline")) return "face_eyeline";
        if (lower.Contains("faceeyelash")) return "face_eyelash";
        if (lower.Contains("facebrow")) return "face_brow";
        if (lower.Contains("eyeiris")) return "face_eye_iris";
        if (lower.Contains("eyehighlight")) return "face_eye_highlight";
        if (lower.Contains("eyeextra")) return "face_eye_extra";
        return "face_" + lower;
    }

    static MaterialStyle FaceStyleFor(string name, int skinShadow, int rimColor, float overHairAlpha, float skinSss, int skinSssRgb, float skinRough, float skinSpec, float skinCoat) => name switch
    {
        "face_brow" or "face_eyeline" or "face_eyelash" => new MaterialStyle
        {
            Roughness = 0.80f,
            Rim = 0.05f,
            RenderLayer = 2,
            OverHairAlpha = Math.Clamp(overHairAlpha, 0.25f, 0.90f),
            Outline = false,
            ReceiveShadow = false
        },
        "face_eye_highlight" => new MaterialStyle
        {
            Roughness = 0.10f,
            Specular = 0.4f,
            Rim = 0f,
            Emissive = 0.65f,
            Outline = false,
            ReceiveShadow = false
        },
        "face_eye_iris" => new MaterialStyle
        {
            Roughness = 0.14f,
            Specular = 0.65f,
            Clearcoat = 0.80f,
            ClearcoatRoughness = 0.05f,
            Rim = 0.08f,
            Emissive = 0.12f,
            Outline = false,
            ReceiveShadow = false
        },
        "face_eye_white" or "face_mouth" => new MaterialStyle
        {
            Roughness = 0.55f,
            Specular = 0.15f,
            Rim = 0.05f,
            Outline = false,
            ReceiveShadow = false
        },
        _ => new MaterialStyle
        {
            Roughness = Math.Clamp(skinRough + 0.06f, 0.30f, 0.92f),
            Specular = skinSpec * 0.65f,
            Clearcoat = skinCoat * 0.50f,
            ClearcoatRoughness = 0.28f,
            Rim = skinSpec > 0.30f ? 0.38f : 0.28f,
            RimColor = rimColor,
            ShadowTint = skinShadow,
            ShadowShift = 0.10f,
            Sss = skinSss,
            SssColor = skinSssRgb,
            Outline = true,
            ReceiveShadow = true
        }
    };

    static (float r, float g, float b) SampleAverageSkin(int[] pixels, int w, int h)
    {
        double sr = 0, sg = 0, sb = 0;
        long cnt = 0;
        // Sample clean warm bright skin pixels (high percentile cheeks/forehead, avoiding shadows/lips/cutouts)
        for (int i = 0; i < pixels.Length; i++)
        {
            int p = pixels[i];
            int a = (p >>> 24) & 255;
            if (a < 250) continue;
            int r = (p >> 16) & 255, g = (p >> 8) & 255, b = p & 255;
            if (r > 220 && g > 185 && b > 160 && r >= g && g >= b - 4)
            {
                sr += r; sg += g; sb += b; cnt++;
            }
        }
        if (cnt < 100) return (248f, 224f, 210f);
        return ((float)(sr / cnt), (float)(sg / cnt), (float)(sb / cnt));
    }

    static void FillMaskedSkinHolesAndRecolor(int[] pixels, (float r, float g, float b) refMean, int targetRgb)
    {
        var (tr, tg, tb) = RecipeColor.Unpack(targetRgb);
        // Support full skin-tone spectrum from porcelain (#FFE5D9) to rich warm caramel/bronze (#A87258, #BA8262)
        float kr = Math.Clamp(tr / Math.Max(160f, refMean.r), 0.25f, 1.06f);
        float kg = Math.Clamp(tg / Math.Max(140f, refMean.g), 0.25f, 1.06f);
        float kb = Math.Clamp(tb / Math.Max(120f, refMean.b), 0.22f, 1.06f);
        bool isRichTan = (tr + tg + tb) < 560;
        int solidTarget = RecipeColor.Pack(tr, tg, tb, 255);

        for (int i = 0; i < pixels.Length; i++)
        {
            int p = pixels[i];
            int a = (p >>> 24) & 255;
            if (a < 250)
            {
                pixels[i] = solidTarget;
                continue;
            }
            int r = (p >> 16) & 255, g = (p >> 8) & 255, b = p & 255;
            float nr = r * kr, ng = g * kg, nb = b * kb;
            // On rich tan/bronze faces, preserve lively warm coral lip/cheek tints without muddying them
            if (isRichTan && (r - g) > 36 && r > 175 && g < 185)
            {
                nr = nr * 0.65f + Math.Min(230f, tr * 1.18f) * 0.35f;
                ng = ng * 0.65f + (tg * 0.88f) * 0.35f;
                nb = nb * 0.65f + (tb * 0.85f) * 0.35f;
            }
            pixels[i] = RecipeColor.Pack(
                (int)MathF.Round(Math.Clamp(nr, 0f, 255f)),
                (int)MathF.Round(Math.Clamp(ng, 0f, 255f)),
                (int)MathF.Round(Math.Clamp(nb, 0f, 255f)), 255);
        }
    }

    static void CleanBodySkinTexture(int[] pixels, (float r, float g, float b) refMean, int targetRgb, bool exact = false)
    {
        // VRoid Base_Female's Body_00_SKIN texture has painted-on pale-blue camisole straps, white underwear,
        // dark knee-high socks, and alpha-cutout holes. Compute the EXACT matched skin tone post-(kr,kg,kb)
        // synchronized with Face_00_SKIN across the entire porcelain-to-bronze spectrum (ZERO neck seam!).
        var (tr, tg, tb) = RecipeColor.Unpack(targetRgb);
        float kr = Math.Clamp(tr / Math.Max(160f, refMean.r), 0.25f, 1.06f);
        float kg = Math.Clamp(tg / Math.Max(140f, refMean.g), 0.25f, 1.06f);
        float kb = Math.Clamp(tb / Math.Max(120f, refMean.b), 0.22f, 1.06f);

        double sr = 0, sg = 0, sb = 0;
        long cnt = 0;
        for (int i = 0; i < pixels.Length; i++)
        {
            int p = pixels[i];
            if (((p >>> 24) & 255) < 250) continue;
            int r = (p >> 16) & 255, g = (p >> 8) & 255, b = p & 255;
            if (r is >= 215 and <= 246 && g is >= 178 and <= 222 && b is >= 152 and <= 204 &&
                (r - g) >= 14 && (g - b) >= 8 && (r - b) >= 24)
            {
                sr += r; sg += g; sb += b; cnt++;
            }
        }
        float cleanR = cnt > 200 ? (float)(sr / cnt) : refMean.r;
        float cleanG = cnt > 200 ? (float)(sg / cnt) : refMean.g;
        float cleanB = cnt > 200 ? (float)(sb / cnt) : refMean.b;

        // Synchronize neck-to-face tone cleanly across both pale and rich bronze/tan skin tones
        float baseR = cleanR * 0.55f + refMean.r * 0.45f;
        float baseG = cleanG * 0.55f + refMean.g * 0.45f;
        float baseB = cleanB * 0.55f + refMean.b * 0.45f;

        int matchedR = (int)MathF.Round(Math.Clamp(baseR * kr, 0f, 255f));
        int matchedG = (int)MathF.Round(Math.Clamp(baseG * kg, 0f, 255f));
        int matchedB = (int)MathF.Round(Math.Clamp(baseB * kb, 0f, 255f));
        if (exact)
        {
            // The face is evened to exactly the asked colour (FaceFinish.EvenSkin). Start the body from the
            // same flat colour, so neither the neck nor the old clothing patches show a step.
            Array.Fill(pixels, RecipeColor.Pack(tr, tg, tb, 255));
            return;
        }
        int seamlessSkin = RecipeColor.Pack(matchedR, matchedG, matchedB, 255);

        for (int i = 0; i < pixels.Length; i++)
        {
            int p = pixels[i];
            int a = (p >>> 24) & 255;
            if (a < 250)
            {
                pixels[i] = seamlessSkin;
                continue;
            }
            int r = (p >> 16) & 255, g = (p >> 8) & 255, b = p & 255;
            bool warmSkin = r >= 198 && g >= 156 && b >= 132 &&
                (r - g) >= 12 && (r - b) >= 22 && (g - b) >= 6 &&
                MathF.Abs(r - cleanR) < 26f && MathF.Abs(g - cleanG) < 30f && MathF.Abs(b - cleanB) < 30f;
            if (!warmSkin)
            {
                pixels[i] = seamlessSkin;
                continue;
            }
            float nr = Math.Clamp(r * kr, 0f, 255f);
            float ng = Math.Clamp(g * kg, 0f, 255f);
            float nb = Math.Clamp(b * kb, 0f, 255f);
            int fr = (int)MathF.Round(nr * 0.22f + matchedR * 0.78f);
            int fg = (int)MathF.Round(ng * 0.22f + matchedG * 0.78f);
            int fb = (int)MathF.Round(nb * 0.22f + matchedB * 0.78f);
            pixels[i] = RecipeColor.Pack(fr, fg, fb, 255);
        }
    }

    static void StampLeftDeltoidDecal(Surface body, V[] boneWorld, Dictionary<string, int> bIdx, string text, int rgb)
    {
        if (body.Pixels == null || body.W < 64 || body.H < 64 || body.Uv.Length != body.Vertices.Length) return;
        V lUpper = boneWorld[bIdx["leftUpperArm"]];
        V lLower = boneWorld[bIdx["leftLowerArm"]];
        // Clean mid-upper-arm front-outer deltoid target, well clear of the shoulder crease!
        V armAxis = V.Normalize(lLower - lUpper);
        V target = V.Lerp(lUpper, lLower, 0.32f) + new V(0f, 0.010f, 0.036f);

        // Locate exact hit triangle on the outer-front left upper arm so we get an exact 2x2 UV Jacobian
        // (guaranteed upright, un-skewed, un-mirrored stencil regardless of VRoid's UV island rotation!)
        int bestTri = -1;
        float bestD2 = float.MaxValue;
        V bestCenter = default, bestNrm = V.UnitZ;
        Vector2 bestUv = default;
        for (int t = 0; t + 2 < body.Indices.Length; t += 3)
        {
            int ia = body.Indices[t], ib = body.Indices[t + 1], ic = body.Indices[t + 2];
            V va = body.Vertices[ia], vb = body.Vertices[ib], vc = body.Vertices[ic];
            V c = (va + vb + vc) * (1f / 3f);
            if (c.X < lUpper.X + 0.03f) continue;
            V n = V.Cross(vb - va, vc - va);
            if (n.LengthSquared() < 1e-10f) continue;
            n = V.Normalize(n);
            if (n.Z < 0.25f) continue;
            float d2 = (c - target).LengthSquared();
            if (d2 < bestD2)
            {
                bestD2 = d2;
                bestTri = t;
                bestCenter = c;
                bestNrm = n;
                bestUv = (body.Uv[ia] + body.Uv[ib] + body.Uv[ic]) * (1f / 3f);
            }
        }
        if (bestTri < 0 || bestD2 > 0.01f) return;

        // Orthonormal 3D stencil frame on the deltoid:
        // eRight points along +armAxis (left-to-right when viewed from front), eDown points down along skin tangent (-Y projected)
        V eRight = V.Normalize(armAxis - bestNrm * V.Dot(armAxis, bestNrm));
        V eDown = V.Normalize(V.Cross(bestNrm, eRight));
        if (eDown.Y > 0f) eDown = -eDown; // ensure +Y of stencil goes downward in world space!

        // Compute exact dUV/dRight and dUV/dDown from the triangle's 3 vertices
        int i0 = body.Indices[bestTri], i1 = body.Indices[bestTri + 1], i2 = body.Indices[bestTri + 2];
        V dp1 = body.Vertices[i1] - body.Vertices[i0], dp2 = body.Vertices[i2] - body.Vertices[i0];
        Vector2 duv1 = body.Uv[i1] - body.Uv[i0], duv2 = body.Uv[i2] - body.Uv[i0];
        float x1 = V.Dot(dp1, eRight), y1 = V.Dot(dp1, eDown);
        float x2 = V.Dot(dp2, eRight), y2 = V.Dot(dp2, eDown);
        float det = x1 * y2 - x2 * y1;
        if (MathF.Abs(det) < 1e-9f) return;
        float invDet = 1f / det;
        // dUv / dRight (per meter) and dUv / dDown (per meter)
        Vector2 duvDr = (duv1 * y2 - duv2 * y1) * invDet;
        Vector2 duvDd = (duv2 * x1 - duv1 * x2) * invDet;

        // Physical stencil dimensions on skin: 2.4cm wide x 1.7cm tall
        const float halfW = 0.012f, halfH = 0.0085f;
        Vector2 c00 = bestUv - duvDr * halfW - duvDd * halfH;
        Vector2 c10 = bestUv + duvDr * halfW - duvDd * halfH;
        Vector2 c01 = bestUv - duvDr * halfW + duvDd * halfH;
        Vector2 c11 = bestUv + duvDr * halfW + duvDd * halfH;
        float uMin = MathF.Min(MathF.Min(c00.X, c10.X), MathF.Min(c01.X, c11.X));
        float uMax = MathF.Max(MathF.Max(c00.X, c10.X), MathF.Max(c01.X, c11.X));
        float vMin = MathF.Min(MathF.Min(c00.Y, c10.Y), MathF.Min(c01.Y, c11.Y));
        float vMax = MathF.Max(MathF.Max(c00.Y, c10.Y), MathF.Max(c01.Y, c11.Y));

        int px0 = Math.Clamp((int)MathF.Floor(uMin * body.W) - 1, 0, body.W - 1);
        int px1 = Math.Clamp((int)MathF.Ceiling(uMax * body.W) + 1, 0, body.W - 1);
        int py0 = Math.Clamp((int)MathF.Floor(vMin * body.H) - 1, 0, body.H - 1);
        int py1 = Math.Clamp((int)MathF.Ceiling(vMax * body.H) + 1, 0, body.H - 1);

        // Inverse Jacobian: map (du, dv) -> physical (rMeters, dMeters)
        float jDet = duvDr.X * duvDd.Y - duvDd.X * duvDr.Y;
        if (MathF.Abs(jDet) < 1e-8f) return;
        float invJ = 1f / jDet;

        static string Glyph(char c) => c switch
        {
            '0' => "01110100011001110101110011000101110",
            '1' => "00100011000010000100001000010001110",
            '2' => "01110100010000100110010001000011111",
            '3' => "11110000010000101110000010000111110",
            '4' => "00010001100101010010111110001000010",
            '5' => "11111100001111000001000011000101110",
            '6' => "00110010001000011110100011000101110",
            '7' => "11111000010001000100010000100001000",
            '8' => "01110100011000101110100011000101110",
            '9' => "01110100011000101111000010001001100",
            _ => "01110100011000111111100011000110001"
        };

        string label = text.Length > 3 ? text[..3] : text;
        int cols = label.Length * 6 - 1;
        for (int py = py0; py <= py1; py++)
        {
            float v = (py + 0.5f) / body.H;
            float dv = v - bestUv.Y;
            for (int px = px0; px <= px1; px++)
            {
                float u = (px + 0.5f) / body.W;
                float du = u - bestUv.X;
                float rM = (du * duvDd.Y - dv * duvDd.X) * invJ;
                float dM = (dv * duvDr.X - du * duvDr.Y) * invJ;
                float fx = (rM + halfW) / (2f * halfW);
                float fy = (dM + halfH) / (2f * halfH);
                if (fx < 0f || fx > 1f || fy < 0f || fy > 1f) continue;

                bool ink = false;
                // Clean tactical top/bottom hairline rule bars + crisp 5x7 stencil glyphs
                if ((fy < 0.10f || fy > 0.90f) && fx >= 0.08f && fx <= 0.92f) ink = true;
                else if (fy >= 0.18f && fy <= 0.82f && fx >= 0.10f && fx <= 0.90f)
                {
                    float gx = (fx - 0.10f) / 0.80f * cols;
                    float gy = (fy - 0.18f) / 0.64f * 7f;
                    int ci = (int)gx / 6;
                    int cx = (int)gx % 6;
                    int cy = Math.Clamp((int)gy, 0, 6);
                    if (ci >= 0 && ci < label.Length && cx < 5)
                    {
                        string g = Glyph(char.ToUpperInvariant(label[ci]));
                        if (g[cy * 5 + cx] == '1') ink = true;
                    }
                }
                if (ink)
                {
                    int idx = py * body.W + px;
                    int bg = body.Pixels[idx] & 0xffffff;
                    body.Pixels[idx] = RecipeColor.WithAlpha(RecipeColor.Lerp(bg, rgb, 0.86f), 255);
                }
            }
        }
    }

    static void RecolorSolidAlphaTexture(int[] pixels, int targetRgb)
    {
        var (tr, tg, tb) = RecipeColor.Unpack(targetRgb);
        for (int i = 0; i < pixels.Length; i++)
        {
            int p = pixels[i];
            int a = (p >>> 24) & 255;
            if (a == 0) continue;
            int r = (p >> 16) & 255, g = (p >> 8) & 255, b = p & 255;
            float lum = (0.299f * r + 0.587f * g + 0.114f * b) / 255f;
            float shade = 0.72f + 0.35f * lum;
            pixels[i] = RecipeColor.Pack((int)(tr * shade), (int)(tg * shade), (int)(tb * shade), a);
        }
    }

    // Hip width sculpts the outline. Hip spacing moves the two leg sockets and the
    // surrounding skin together, keeping the knees and feet in their rest positions.
    static void FitPelvis(Surface skin, V[] joints, Dictionary<string, int> index, float spacing)
    {
        float amount = Math.Clamp(spacing, BodySpec.MinSpacing, BodySpec.MaxSpacing) - 1f;
        float center = joints[index["hips"]].X, waist = joints[index["spine"]].Y;
        foreach (string side in new[] { "left", "right" })
        {
            int joint = index[side + "UpperLeg"];
            V hip = joints[joint];
            float radius = hip.X - center, knee = joints[index[side + "LowerLeg"]].Y;
            if (MathF.Abs(radius) < 1e-5f || knee >= hip.Y || hip.Y >= waist) continue;
            float shift = radius * amount;
            joints[joint].X += shift;
            for (int i = 0; i < skin.Vertices.Length; i++)
            {
                V p = skin.Vertices[i];
                float lateral = (p.X - center) / radius;
                if (lateral <= 0 || p.Y <= knee || p.Y >= waist) continue;
                // Use position, not per-vertex weights, so UV seam copies stay welded.
                // Fade to zero at the midline and translate the outer hip as one piece.
                float blend = SmoothStep(knee, hip.Y, p.Y) * SmoothStep(waist, hip.Y, p.Y);
                skin.Vertices[i].X += shift * SmoothStep(0, 1, lateral) * blend;
            }
        }
        RecomputeWeldedSmoothNormals(skin);
    }

    static void ApplyBodyProportions(Rig rig, V[] boneWorld, Dictionary<string, int> bIdx, BodySpec spec)
    {
        float legScale = Math.Clamp(spec.LegLength, 0.85f, 1.28f);
        float torsoScale = Math.Clamp(spec.TorsoLength, 0.78f, 1.20f);
        float neckScale = Math.Clamp(spec.NeckLength, 0.75f, 1.25f);
        float headScale = Math.Clamp(spec.Head, 0.78f, 1.28f);
        float shoulderScale = Math.Clamp(spec.Shoulders, 0.82f, 1.24f);
        float pelvisScale = Math.Clamp(spec.PelvisWidth, 0.85f, 1.35f);
        float targetHeight = Math.Clamp(spec.Height, 1.35f, 2.05f);
        float waistAmt = Math.Clamp(spec.Waist, 0.62f, 1.38f) - 1f;
        float stomach = Math.Clamp(spec.Stomach, -0.40f, 1.00f);
        float ribcageAmt = Math.Clamp(spec.Ribcage, 0.78f, 1.25f) - 1f;
        float bustAmt = Math.Clamp(spec.Bust, 0.70f, 2.70f) - 1f;
        float cleavage = Math.Clamp(spec.Cleavage, 0f, 1f);
        float bustLift = Math.Clamp(spec.BustLift, -0.5f, 0.5f);
        float bustDrop = Math.Clamp(spec.BustDrop, 0f, 1f);
        float lumbar = Math.Clamp(spec.Lumbar, 0f, 1f);
        float hipsAmt = Math.Clamp(spec.Hips, 0.80f, 1.65f) - 1f;
        float thighsAmt = Math.Clamp(spec.Thighs, 0.80f, 1.65f) - 1f;
        float calvesAmt = Math.Clamp(spec.Calves, 0.80f, 1.40f) - 1f;
        float glutesAmt = Math.Clamp(spec.Glutes, 0.80f, 1.75f) - 1f;
        float legThick = Math.Clamp(spec.LegThickness, 0.80f, 1.40f);
        float armThick = Math.Clamp(spec.ArmThickness, 0.80f, 1.45f);
        float curves = Math.Clamp(spec.Curves, 0f, 1f);
        float hRef = targetHeight / 1.66f;

        string[] lArmBones = ["leftUpperArm", "leftLowerArm", "leftHand",
            "leftThumbProximal", "leftThumbIntermediate", "leftThumbDistal",
            "leftIndexProximal", "leftIndexIntermediate", "leftIndexDistal",
            "leftMiddleProximal", "leftMiddleIntermediate", "leftMiddleDistal",
            "leftRingProximal", "leftRingIntermediate", "leftRingDistal",
            "leftLittleProximal", "leftLittleIntermediate", "leftLittleDistal"];
        string[] rArmBones = ["rightUpperArm", "rightLowerArm", "rightHand",
            "rightThumbProximal", "rightThumbIntermediate", "rightThumbDistal",
            "rightIndexProximal", "rightIndexIntermediate", "rightIndexDistal",
            "rightMiddleProximal", "rightMiddleIntermediate", "rightMiddleDistal",
            "rightRingProximal", "rightRingIntermediate", "rightRingDistal",
            "rightLittleProximal", "rightLittleIntermediate", "rightLittleDistal"];
        var lArmSet = lArmBones.Where(bIdx.ContainsKey).Select(n => bIdx[n]).ToHashSet();
        var rArmSet = rArmBones.Where(bIdx.ContainsKey).Select(n => bIdx[n]).ToHashSet();
        var allArmSet = new HashSet<int>(lArmSet);
        allArmSet.UnionWith(rArmSet);

        float hipY = boneWorld[bIdx["hips"]].Y;
        float footY = 0f;
        float legSpan = Math.Max(0.1f, hipY - footY);
        float hipShiftY = legSpan * (legScale - 1f);

        // 1) Leg length scaling
        if (Math.Abs(legScale - 1f) > 1e-4f)
        {
            float MapY(float y) => y <= hipY ? footY + (y - footY) * legScale : y + hipShiftY;
            for (int i = 0; i < boneWorld.Length; i++)
                if (i != bIdx["root"]) boneWorld[i] = boneWorld[i] with { Y = MapY(boneWorld[i].Y) };
            foreach (var part in rig.Parts)
                for (int i = 0; i < part.Vertices.Length; i++)
                    part.Vertices[i] = part.Vertices[i] with { Y = MapY(part.Vertices[i].Y) };
        }

        // 1b) Torso / spine vertical length scaling (arms & head move rigidly so arms stay round and face undistorted)
        if (Math.Abs(torsoScale - 1f) > 1e-4f)
        {
            float tHipY = boneWorld[bIdx["hips"]].Y;
            float tNeckY = boneWorld[bIdx["neck"]].Y;
            float tArmY = boneWorld[bIdx["leftUpperArm"]].Y;
            float torsoSpan = Math.Max(0.1f, tNeckY - tHipY);
            float torsoShiftY = torsoSpan * (torsoScale - 1f);
            float armShiftY = Math.Clamp(tArmY - tHipY, 0f, torsoSpan) * (torsoScale - 1f);

            float MapTorsoY(float y) => y <= tHipY ? y : (y >= tNeckY ? y + torsoShiftY : tHipY + (y - tHipY) * torsoScale);
            for (int i = 0; i < boneWorld.Length; i++)
            {
                if (i == bIdx["root"]) continue;
                if (allArmSet.Contains(i))
                    boneWorld[i] = boneWorld[i] with { Y = boneWorld[i].Y + armShiftY };
                else
                    boneWorld[i] = boneWorld[i] with { Y = MapTorsoY(boneWorld[i].Y) };
            }
            foreach (var part in rig.Parts)
            {
                bool isFace = part.MaterialGroup == "Face";
                for (int i = 0; i < part.Vertices.Length; i++)
                {
                    var v = part.Vertices[i];
                    if (isFace) { part.Vertices[i] = v with { Y = v.Y + torsoShiftY }; continue; }
                    float aw = WeightInSet(part, i, allArmSet);
                    float yT = MapTorsoY(v.Y);
                    part.Vertices[i] = v with { Y = aw > 1e-4f ? float.Lerp(yT, v.Y + armShiftY, aw) : yT };
                }
            }
        }

        // 1c) Neck length scaling (head & face move rigidly)
        if (Math.Abs(neckScale - 1f) > 1e-4f)
        {
            float nY = boneWorld[bIdx["neck"]].Y;
            float hY = boneWorld[bIdx["head"]].Y;
            float neckSpan = Math.Max(0.02f, hY - nY);
            float neckShiftY = neckSpan * (neckScale - 1f);
            int headIdx = bIdx["head"], lEyeIdx = bIdx["leftEye"], rEyeIdx = bIdx["rightEye"];
            var headSet = new HashSet<int> { headIdx, lEyeIdx, rEyeIdx };

            float MapNeckY(float y) => y <= nY ? y : (y >= hY ? y + neckShiftY : nY + (y - nY) * neckScale);
            for (int i = 0; i < boneWorld.Length; i++)
            {
                if (i == bIdx["root"]) continue;
                if (headSet.Contains(i)) boneWorld[i] = boneWorld[i] with { Y = boneWorld[i].Y + neckShiftY };
                else if (boneWorld[i].Y > nY) boneWorld[i] = boneWorld[i] with { Y = MapNeckY(boneWorld[i].Y) };
            }
            foreach (var part in rig.Parts)
            {
                bool isFace = part.MaterialGroup == "Face";
                for (int i = 0; i < part.Vertices.Length; i++)
                {
                    var v = part.Vertices[i];
                    if (isFace) { part.Vertices[i] = v with { Y = v.Y + neckShiftY }; continue; }
                    if (v.Y <= nY) continue;
                    float hw = WeightInSet(part, i, headSet);
                    float yN = MapNeckY(v.Y);
                    part.Vertices[i] = v with { Y = hw > 1e-4f ? float.Lerp(yN, v.Y + neckShiftY, hw) : yN };
                }
            }
        }

        // 2) Head proportion scaling (around head pivot)
        V headPivot = boneWorld[bIdx["head"]];
        int headBone = bIdx["head"], lEye = bIdx["leftEye"], rEye = bIdx["rightEye"], neckBone = bIdx["neck"];
        if (Math.Abs(headScale - 1f) > 1e-4f)
        {
            boneWorld[lEye] = headPivot + (boneWorld[lEye] - headPivot) * headScale;
            boneWorld[rEye] = headPivot + (boneWorld[rEye] - headPivot) * headScale;
            foreach (var part in rig.Parts)
            {
                bool isFace = part.MaterialGroup == "Face";
                for (int i = 0; i < part.Vertices.Length; i++)
                {
                    float hw = isFace ? 1f : WeightOf(part, i, headBone, lEye, rEye);
                    if (hw <= 1e-4f) continue;
                    float s = 1f + (headScale - 1f) * hw;
                    part.Vertices[i] = headPivot + (part.Vertices[i] - headPivot) * s;
                }
                if (isFace)
                    for (int m = 0; m < part.Morphs.Length; m++)
                        for (int i = 0; i < part.Morphs[m].Length; i++)
                            part.Morphs[m][i] *= headScale;
            }
        }

        // 3) Shoulder width adjustment (smoothly shifts shoulders & rigid arms horizontally)
        if (Math.Abs(shoulderScale - 1f) > 1e-4f)
        {
            float lShX = boneWorld[bIdx["leftUpperArm"]].X;
            float dxArm = lShX * (shoulderScale - 1f);
            boneWorld[bIdx["leftShoulder"]] += new V(dxArm * 0.45f, 0, 0);
            boneWorld[bIdx["rightShoulder"]] -= new V(dxArm * 0.45f, 0, 0);
            foreach (int id in lArmSet) boneWorld[id] += new V(dxArm, 0, 0);
            foreach (int id in rArmSet) boneWorld[id] -= new V(dxArm, 0, 0);

            float shY = boneWorld[bIdx["upperChest"]].Y;
            float shSpan = Math.Max(0.05f, boneWorld[bIdx["neck"]].Y - boneWorld[bIdx["chest"]].Y);
            foreach (var part in rig.Parts)
            {
                if (part.MaterialGroup == "Face") continue;
                for (int i = 0; i < part.Vertices.Length; i++)
                {
                    float lw = WeightInSet(part, i, lArmSet);
                    float rw = WeightInSet(part, i, rArmSet);
                    var v = part.Vertices[i];
                    if (lw + rw > 0.01f)
                    {
                        part.Vertices[i] = v with { X = v.X + (lw - rw) * dxArm };
                    }
                    else
                    {
                        float near = 1f - Math.Abs(v.Y - shY) / (shSpan * 0.9f);
                        if (near > 0f)
                        {
                            float sm = near * near * (3f - 2f * near);
                            part.Vertices[i] = v with { X = v.X * (1f + (shoulderScale - 1f) * sm * 0.7f) };
                        }
                    }
                }
            }
        }

        // 3b) Skeletal pelvis & full leg-chain width (moves hip -> knee -> ankle -> foot with natural Q-angle)
        if (Math.Abs(pelvisScale - 1f) > 1e-4f)
        {
            float lHipX = boneWorld[bIdx["leftUpperLeg"]].X;
            float dxHip = lHipX * (pelvisScale - 1f);
            float pHipY = boneWorld[bIdx["leftUpperLeg"]].Y;
            float pKneeY = boneWorld[bIdx["leftLowerLeg"]].Y;
            float pAnkleY = boneWorld[bIdx["leftFoot"]].Y;
            float pSpineY = boneWorld[bIdx["spine"]].Y;
            float pChestY = boneWorld[bIdx["chest"]].Y;

            var lFullLeg = new HashSet<int> { bIdx["leftUpperLeg"], bIdx["leftLowerLeg"], bIdx["leftFoot"] };
            var rFullLeg = new HashSet<int> { bIdx["rightUpperLeg"], bIdx["rightLowerLeg"], bIdx["rightFoot"] };
            if (bIdx.TryGetValue("leftToes", out int lToes)) lFullLeg.Add(lToes);
            if (bIdx.TryGetValue("rightToes", out int rToes)) rFullLeg.Add(rToes);

            float LegDx(float y)
            {
                if (y >= pHipY) return dxHip;
                if (y >= pKneeY) return float.Lerp(dxHip * 0.62f, dxHip, (y - pKneeY) / Math.Max(0.01f, pHipY - pKneeY));
                if (y >= pAnkleY) return float.Lerp(dxHip * 0.48f, dxHip * 0.62f, (y - pAnkleY) / Math.Max(0.01f, pKneeY - pAnkleY));
                return dxHip * 0.48f;
            }

            boneWorld[bIdx["leftUpperLeg"]] += new V(dxHip, 0, 0);
            boneWorld[bIdx["rightUpperLeg"]] -= new V(dxHip, 0, 0);
            boneWorld[bIdx["leftLowerLeg"]] += new V(dxHip * 0.62f, 0, 0);
            boneWorld[bIdx["rightLowerLeg"]] -= new V(dxHip * 0.62f, 0, 0);
            boneWorld[bIdx["leftFoot"]] += new V(dxHip * 0.48f, 0, 0);
            boneWorld[bIdx["rightFoot"]] -= new V(dxHip * 0.48f, 0, 0);
            if (bIdx.TryGetValue("leftToes", out int lt)) boneWorld[lt] += new V(dxHip * 0.48f, 0, 0);
            if (bIdx.TryGetValue("rightToes", out int rt)) boneWorld[rt] -= new V(dxHip * 0.48f, 0, 0);

            var pelvisTorsoSet = new HashSet<int> { bIdx["hips"], bIdx["spine"], bIdx["chest"] };
            foreach (var part in rig.Parts)
            {
                if (part.MaterialGroup == "Face") continue;
                for (int i = 0; i < part.Vertices.Length; i++)
                {
                    var v = part.Vertices[i];
                    if (v.Y > pChestY + 0.04f) continue;
                    float lw = WeightInSet(part, i, lFullLeg);
                    float rw = WeightInSet(part, i, rFullLeg);
                    float tw = WeightInSet(part, i, pelvisTorsoSet);
                    float legShift = (lw - rw) * LegDx(v.Y);
                    float torsoEnv = SmoothStep(pChestY + 0.02f, pSpineY - 0.01f, v.Y);
                    float torsoShift = v.X * (pelvisScale - 1f) * torsoEnv * tw;
                    part.Vertices[i] = v with { X = v.X + legShift + torsoShift };
                }
            }
        }

        // 4) Uniform height scale & exact floor grounding (minY == 0)
        float minY = float.MaxValue, maxY = float.MinValue;
        foreach (var part in rig.Parts)
            foreach (var v in part.Vertices)
            {
                if (v.Y < minY) minY = v.Y;
                if (v.Y > maxY) maxY = v.Y;
            }
        float curH = Math.Max(0.2f, maxY - minY);
        float hScale = targetHeight / curH;
        for (int i = 0; i < boneWorld.Length; i++)
        {
            if (i == bIdx["root"]) continue;
            boneWorld[i] = new V(boneWorld[i].X * hScale, (boneWorld[i].Y - minY) * hScale, boneWorld[i].Z * hScale);
        }
        foreach (var part in rig.Parts)
        {
            for (int i = 0; i < part.Vertices.Length; i++)
            {
                var v = part.Vertices[i];
                part.Vertices[i] = new V(v.X * hScale, (v.Y - minY) * hScale, v.Z * hScale);
            }
            for (int m = 0; m < part.Morphs.Length; m++)
                for (int i = 0; i < part.Morphs[m].Length; i++)
                    part.Morphs[m][i] *= hScale;
        }

        // 5) Curvy Anime Anatomy Sculpting: localized bust & hip/glute subdivision, teardrop dual-lobe bust,
        //    lumbar S-curve, decoupled hourglass waist/ribcage, continuous hip-to-thigh sweep, and proportional glutes.
        if (rig.Parts.Find(p => p.Name == "skin_body") is { } bodyPart)
        {
            float lowY = boneWorld[bIdx["hips"]].Y;
            float spineY = boneWorld[bIdx["spine"]].Y;
            float chestY = boneWorld[bIdx["chest"]].Y;
            float upperChestY = boneWorld[bIdx["upperChest"]].Y;
            float neckY = boneWorld[bIdx["neck"]].Y;
            float spineZ = boneWorld[bIdx["spine"]].Z;
            V lHip0 = boneWorld[bIdx["leftUpperLeg"]], lKnee = boneWorld[bIdx["leftLowerLeg"]], lAnkle = boneWorld[bIdx["leftFoot"]];
            V rHip0 = boneWorld[bIdx["rightUpperLeg"]], rKnee = boneWorld[bIdx["rightLowerLeg"]], rAnkle = boneWorld[bIdx["rightFoot"]];

            // Conformal T-junction-free subdivision on bust AND curvy lower body (hips/glutes/upper thighs)
            if (bustAmt > 0.25f || cleavage > 0.25f || bustDrop > 0.20f || spec.ChestStrength > 0)
                SubdivideRegion(bodyPart, chestY - 0.050f * hRef, neckY - 0.012f * hRef, 0.165f * hRef, spineZ + 0.010f * hRef);
            if (bustAmt > 0.95f)
                SubdivideRegion(bodyPart, chestY - 0.035f * hRef, neckY - 0.022f * hRef, 0.155f * hRef, spineZ + 0.025f * hRef);
            if (spec.WaistStrength > 0 || spec.HipStrength > 0 || spec.ThighStrength > 0)
                SubdivideRegion(bodyPart, float.Lerp(lKnee.Y, lHip0.Y, .15f), chestY - .05f * hRef, .30f * hRef, float.NegativeInfinity);
            else if (hipsAmt > 0.16f || glutesAmt > 0.18f || thighsAmt > 0.18f || lumbar > 0.15f || Math.Abs(stomach) > 0.15f)
                SubdivideRegion(bodyPart, float.Lerp(lKnee.Y, lowY, 0.35f), spineY + 0.055f * hRef, 0.28f * hRef, float.NegativeInfinity);

            // Widen hip pivots gently on wide-hipped curvy designs when PelvisWidth wasn't explicitly set
            if (hipsAmt > 0.12f && Math.Abs(pelvisScale - 1f) < 1e-4f)
            {
                float hipBoneShift = MathF.Min(0.016f * hRef, (hipsAmt - 0.12f) * 0.028f * hRef);
                boneWorld[bIdx["leftUpperLeg"]] += new V(hipBoneShift, 0f, 0f);
                boneWorld[bIdx["rightUpperLeg"]] -= new V(hipBoneShift, 0f, 0f);
            }
            if (lumbar > 0.01f)
            {
                boneWorld[bIdx["spine"]] += new V(0f, 0f, 0.008f * lumbar * hRef);
                boneWorld[bIdx["hips"]] -= new V(0f, 0f, 0.005f * lumbar * hRef);
            }

            var torsoSet = new HashSet<int> { bIdx["hips"], bIdx["spine"], bIdx["chest"], bIdx["upperChest"] };
            var seatSet = new HashSet<int> { bIdx["hips"], bIdx["spine"], bIdx["leftUpperLeg"], bIdx["rightUpperLeg"] };
            var lLegSet = new HashSet<int> { bIdx["leftUpperLeg"], bIdx["leftLowerLeg"] };
            var rLegSet = new HashSet<int> { bIdx["rightUpperLeg"], bIdx["rightLowerLeg"] };

            V lHip = boneWorld[bIdx["leftUpperLeg"]];
            V rHip = boneWorld[bIdx["rightUpperLeg"]];

            // Measure natural left/right breast lobe centers directly on skin_body before sculpting
            float peakX = 0.056f * hRef, peakY = upperChestY + (neckY - upperChestY) * 0.14f;
            float bestZ = -10f;
            for (int i = 0; i < bodyPart.Vertices.Length; i++)
            {
                V pv = bodyPart.Vertices[i];
                if (pv.Y >= chestY && pv.Y <= neckY - 0.025f * hRef && pv.X >= 0.028f * hRef && pv.X <= 0.115f * hRef && pv.Z > bestZ)
                {
                    bestZ = pv.Z;
                    peakX = pv.X;
                    peakY = pv.Y;
                }
            }
            float bx = Math.Clamp(peakX, 0.046f * hRef, 0.072f * hRef);
            float by = Math.Clamp(peakY, chestY + 0.03f * hRef, neckY - 0.045f * hRef);
            float byEff = by - 0.014f * bustDrop * hRef;
            float bustZoneHalfY = Math.Max(0.065f * hRef, (neckY - chestY) * 0.56f);
            float waistCentre = float.Lerp(spineY, chestY, 0.46f);
            float waistReach = Math.Max(0.082f * hRef, (upperChestY - lowY) * 0.50f);

            var bustSubVerts = new List<int>();
            var hipSubVerts = new List<int>();
            for (int i = 0; i < bodyPart.Vertices.Length; i++)
            {
                V v0 = bodyPart.Vertices[i];
                V v = v0;
                float tw = WeightInSet(bodyPart, i, torsoSet);
                float sw = WeightInSet(bodyPart, i, seatSet);
                float absX0 = MathF.Abs(v0.X);
                float side0 = v0.X >= 0f ? 1f : -1f;

                // Protect sculpted bust dome from being squashed by narrow waist / ribcage cinching
                float bustProtect = 0f;
                if (v0.Z > spineZ + 0.012f * hRef && (bustAmt > 0.05f || bustDrop > 0.05f))
                {
                    float bpZ = SmoothStep(spineZ + 0.012f * hRef, spineZ + 0.052f * hRef, v0.Z);
                    float bpY = 1f - SmoothStep(0.042f * hRef, 0.105f * hRef, MathF.Abs(v0.Y - byEff));
                    bustProtect = bpZ * bpY;
                }

                // A) Ribcage, Waist & Midsection / Stomach Fullness (evaluated from rest v0, decoupled from bust dome)
                if ((tw > 0.01f || sw > 0.01f) && (Math.Abs(waistAmt) > 1e-4f || Math.Abs(ribcageAmt) > 1e-4f || Math.Abs(stomach) > 1e-4f))
                {
                    float sx = 1f, sz = 1f;
                    if (tw > 0.01f && Math.Abs(waistAmt) > 1e-4f)
                    {
                        float near = 1f - Math.Abs(v0.Y - waistCentre) / waistReach;
                        if (near > 0f)
                        {
                            float sm = near * near * (3f - 2f * near) * tw * (1f - 0.85f * bustProtect);
                            sx += waistAmt * sm;
                            // Positive waist width expands the obliques/flanks primarily in X so wider waists stay sleek in side profile.
                            sz += waistAmt * sm * (waistAmt > 0f ? 0.28f : 0.72f);
                        }
                    }
                    if (tw > 0.01f && Math.Abs(ribcageAmt) > 1e-4f)
                    {
                        float ribUp = SmoothStep(waistCentre - 0.03f * hRef, chestY + 0.015f * hRef, v0.Y);
                        float ribDn = 1f - SmoothStep(upperChestY + 0.02f * hRef, neckY - 0.01f * hRef, v0.Y);
                        float rSm = ribUp * ribDn * tw * (1f - 0.82f * bustProtect);
                        sx += ribcageAmt * rSm;
                        sz += ribcageAmt * rSm * 0.48f;
                    }
                    float dzBellyFull = 0f;
                    if (Math.Abs(stomach) > 1e-4f)
                    {
                        float midW = MathF.Min(1f, tw + sw * 0.55f) * (1f - 0.86f * bustProtect);
                        float midY = float.Lerp(lowY, waistCentre, 0.72f);
                        float midSpan = Math.Max(0.135f * hRef, (upperChestY - lowY) * 0.68f);
                        float midNear = 1f - MathF.Abs(v0.Y - midY) / midSpan;
                        if (midNear > 0f && midW > 0.01f)
                        {
                            float midSm = midNear * midNear * (3f - 2f * midNear) * midW;
                            // Softens narrow waist flanks/obliques and builds healthy midsection width & gentle depth
                            sx += stomach * 0.34f * midSm;
                            sz += stomach * 0.12f * midSm;
                            if (midSm > 0.15f) hipSubVerts.Add(i);
                        }
                        // Soft natural lower-to-mid abdomen contour
                        float bellyY = float.Lerp(lowY - 0.008f * hRef, spineY + 0.020f * hRef, 0.52f);
                        float frontMaskS = SmoothStep(spineZ - 0.015f * hRef, spineZ + 0.042f * hRef, v0.Z);
                        float bellyYEnv = 1f - SmoothStep(0.018f * hRef, Math.Max(0.12f * hRef, (chestY - lowY) * 0.68f), MathF.Abs(v0.Y - bellyY));
                        float bellyXEnv = 1f - SmoothStep(0.025f * hRef, 0.155f * hRef, absX0);
                        dzBellyFull = stomach * 0.012f * hRef * bellyYEnv * bellyXEnv * frontMaskS * midW;
                    }
                    v = new V(v.X * sx, v.Y, spineZ + (v.Z - spineZ) * sz + dzBellyFull);
                }

                // B) Feminine Lumbar S-Curve (Lordosis) + Subtle Lower-Belly Contour
                if ((tw > 0.01f || sw > 0.01f) && lumbar > 0.001f)
                {
                    float backMask = SmoothStep(spineZ + 0.015f * hRef, spineZ - 0.045f * hRef, v0.Z);
                    float frontMaskL = SmoothStep(spineZ - 0.01f * hRef, spineZ + 0.055f * hRef, v0.Z);
                    float swayY = 1f - SmoothStep(0.015f * hRef, 0.145f * hRef, MathF.Abs(v0.Y - waistCentre));
                    // Keep lumbar arch focused cleanly on the back/flanks so the front abdomen stays sleek instead of protruding.
                    float dzSway = 0.016f * lumbar * hRef * swayY * (0.10f + 0.90f * backMask) * tw;

                    // Subtle natural lower abdomen contour (gentle curve, never protruding)
                    float bellyY = float.Lerp(lowY, spineY, 0.22f);
                    float bellyEnv = (1f - SmoothStep(0.012f * hRef, 0.095f * hRef, MathF.Abs(v0.Y - bellyY)))
                        * (1f - SmoothStep(0.020f * hRef, 0.110f * hRef, absX0)) * frontMaskL * sw;
                    float dzBelly = 0.0025f * lumbar * hRef * bellyEnv;

                    // Gentle pelvic/sacrum rearward tilt flowing into glutes
                    float sacrumEnv = (1f - SmoothStep(0.015f * hRef, 0.135f * hRef, MathF.Abs(v0.Y - (lowY - 0.03f * hRef)))) * sw;
                    float dzSacrum = -0.014f * lumbar * hRef * sacrumEnv * (0.20f + 0.80f * backMask);

                    v = v with { Z = v.Z + dzSway + dzBelly + dzSacrum };
                }

                // C) Dual-Lobe Anatomical Bust (supports both push-up & gravity-weighted teardrop anime silhouettes)
                if (tw > 0.01f && (Math.Abs(bustAmt) > 1e-4f || cleavage > 0.01f || bustDrop > 0.01f) && v0.Z > spineZ - 0.008f * hRef)
                {
                    float frontMask = SmoothStep(spineZ - 0.006f * hRef, spineZ + 0.048f * hRef, v0.Z);
                    float yBand = 1f - SmoothStep(0.020f * hRef, bustZoneHalfY * (1.15f + 0.22f * bustDrop), MathF.Abs(v0.Y - byEff));

                    if (frontMask > 0f && yBand > 0f)
                    {
                        float posBust = MathF.Max(0f, bustAmt);
                        float rxLobe = (0.064f + 0.016f * posBust + 0.006f * bustDrop) * hRef;
                        float ryUp = (0.064f + 0.014f * posBust + 0.028f * bustDrop) * hRef;
                        float ryDn = (0.058f + 0.018f * posBust + 0.012f * bustDrop) * hRef;

                        float dx = (v0.X - side0 * bx) / rxLobe;
                        float dy = (v0.Y - byEff) / (v0.Y >= byEff ? ryUp : ryDn);
                        float r2 = dx * dx + dy * dy;
                        float falloff = r2 < 1.38f ? MathF.Pow(1f - r2 / 1.38f, 1.58f) : 0f;

                        // Smooth teardrop shaping: long gentle upper slope + fuller rounded lower belly
                        float upperSlope = SmoothStep(0.05f, 0.85f, dy);
                        float lowerBelly = SmoothStep(0.12f, -0.45f, dy) * (1f - SmoothStep(-0.62f, -1.08f, dy));
                        float teardropFall = float.Lerp(falloff, falloff * (1f - 0.22f * upperSlope + 0.24f * lowerBelly), bustDrop);

                        // Anchor sternum cleanly at x==0 so lobes swell on BOTH sides creating real 3D cleavage
                        float valleyWidth = (0.029f - 0.010f * cleavage) * hRef;
                        float sternumGate = SmoothStep(0.002f * hRef, MathF.Max(0.014f * hRef, valleyWidth), absX0);

                        if (teardropFall > 0.001f)
                        {
                            if (bustAmt > 0f)
                            {
                                float dz = bustAmt * 0.072f * hRef * teardropFall * sternumGate * frontMask * tw;
                                float outerFrac = SmoothStep(-0.05f, 0.85f, dx * side0);
                                float innerFrac = SmoothStep(-0.05f, 0.85f, -dx * side0);
                                float dOutX = side0 * bustAmt * (0.030f + 0.006f * bustDrop) * hRef * teardropFall * outerFrac * frontMask * tw;
                                float dInX = -side0 * cleavage * MathF.Min(1.0f, bustAmt) * 0.018f * hRef * teardropFall * innerFrac * SmoothStep(0.006f * hRef, 0.030f * hRef, absX0) * frontMask * tw;
                                float candX = v.X + dOutX + dInX;
                                float newX = side0 * SoftMinAbsX(candX * side0, absX0, 0.004f * hRef);

                                float upperFrac = SmoothStep(-0.15f, 0.75f, dy);
                                float lowerFrac = SmoothStep(0.15f, -0.75f, dy);
                                float dropShift = -0.016f * bustDrop * lowerBelly;
                                float dY = ((0.013f * (0.45f + bustLift) * upperFrac - 0.015f * (1f - bustLift * 0.55f) * lowerFrac) * (1f - 0.35f * bustDrop) + dropShift)
                                    * bustAmt * hRef * teardropFall * sternumGate * frontMask * tw;

                                v = new V(newX, v.Y + dY, v.Z + dz);
                                bustSubVerts.Add(i);
                            }
                            else
                            {
                                float dz = bustAmt * 0.045f * hRef * falloff * sternumGate * frontMask * tw;
                                v = new V(v.X, v.Y, v.Z + dz);
                            }
                        }

                        // Gently recess center sternum crease so anime cleavage reads cleanly in 3/4 & bust views
                        if (cleavage > 0.05f && bustAmt > 0.05f && absX0 < 0.026f * hRef)
                        {
                            float centerValley = 1f - SmoothStep(0.001f * hRef, 0.025f * hRef, absX0);
                            float vCrease = 1f - SmoothStep(0.010f * hRef, 0.062f * hRef, MathF.Abs(v0.Y - (byEff + 0.005f * hRef)));
                            float recess = 0.011f * hRef * cleavage * MathF.Min(1.1f, bustAmt) * centerValley * vCrease * frontMask * tw;
                            v = v with { Z = v.Z - recess };
                        }
                    }
                }

                // D & E) Unified Continuous Hourglass Hips + Plush Tapered Thighs (non-compounding from v0!)
                // Peak hip width sits naturally at the greater trochanter (below hip bone, flowing seamlessly into upper thigh)
                float hipDx = 0f, hipDz = 0f, hipWeight = 0f;
                if (sw > 0.01f && Math.Abs(hipsAmt) > 1e-4f)
                {
                    float hipCentre = lowY - (0.045f + 0.032f * curves) * hRef;
                    float hipReachUp = Math.Max(0.145f * hRef, (spineY - hipCentre) * 1.48f);
                    float hipReachDn = Math.Max(0.20f * hRef, (hipCentre - lKnee.Y) * (0.64f + 0.24f * curves));
                    float dy = v0.Y - hipCentre;
                    float near = 1f - MathF.Abs(dy) / (dy >= 0f ? hipReachUp : hipReachDn);
                    if (near > 0f)
                    {
                        // Softer upward shoulder into the waist eliminates any angular high-hip shelf
                        float shape = near * near * (3f - 2f * near);
                        if (dy > 0f) shape = MathF.Pow(shape, 1.25f);
                        float sm = shape * sw;
                        // Keep inner crotch/upper-thigh from being pulled laterally outward when hips widen
                        float outerGuard = v0.Y < lowY - 0.020f * hRef
                            ? float.Lerp(SmoothStep(0.014f * hRef, 0.088f * hRef, absX0), 1f, SmoothStep(lowY - 0.11f * hRef, lowY - 0.01f * hRef, v0.Y))
                            : 1f;
                        hipDx = v0.X * hipsAmt * sm * 0.78f * outerGuard;
                        hipDz = (v0.Z - spineZ) * hipsAmt * sm * 0.44f;
                        hipWeight = sm;
                        if (sm > 0.12f) hipSubVerts.Add(i);
                    }
                }

                float thighDx = 0f, thighDz = 0f;
                bool hasThigh = false;
                float thighSign = side0;
                if (Math.Abs(thighsAmt) > 1e-4f || Math.Abs(legThick - 1f) > 1e-4f)
                {
                    float lw = WeightInSet(bodyPart, i, lLegSet);
                    float rw = WeightInSet(bodyPart, i, rLegSet);
                    if (lw > 0.12f || rw > 0.12f)
                    {
                        bool isLeft = lw >= rw;
                        thighSign = isLeft ? 1f : -1f;
                        V topP0 = isLeft ? lHip0 : rHip0, midP = isLeft ? lKnee : rKnee, botP = isLeft ? lAnkle : rAnkle;
                        if (v0.Y < topP0.Y + 0.05f * hRef && v0.Y > botP.Y)
                        {
                            V axisP0 = v0.Y >= midP.Y
                                ? V.Lerp(midP, topP0, Math.Clamp((v0.Y - midP.Y) / Math.Max(0.01f, topP0.Y - midP.Y), 0f, 1f))
                                : V.Lerp(botP, midP, Math.Clamp((v0.Y - botP.Y) / Math.Max(0.01f, midP.Y - botP.Y), 0f, 1f));
                            float w = Math.Max(lw, rw);

                            // Smooth continuous thigh bell flowing into the outer trochanter (zero hip-thigh shelf)
                            float thighEnv = 0f;
                            if (v0.Y > midP.Y + 0.028f * hRef)
                            {
                                float fUp = (v0.Y - (midP.Y + 0.028f * hRef)) / Math.Max(0.05f, (topP0.Y + 0.02f * hRef) - (midP.Y + 0.028f * hRef));
                                thighEnv = SmoothStep(0f, 0.52f, fUp) * (1f - 0.12f * SmoothStep(0.95f, 1.18f, fUp));
                            }
                            float sxDelta = (legThick - 1f) * w + thighsAmt * thighEnv * w * 0.84f;
                            float szDelta = (legThick - 1f) * w + thighsAmt * thighEnv * w * 0.78f;
                            thighDx = (v0.X - axisP0.X) * sxDelta;
                            thighDz = (v0.Z - axisP0.Z) * szDelta;
                            hasThigh = true;
                        }
                    }
                }

                // Harmonize hip flare + outer thigh expansion without double-multiplying into saddlebags
                if (hipDx != 0f || thighDx != 0f || hipDz != 0f || thighDz != 0f)
                {
                    float combDx = hipDx + thighDx;
                    if (hipDx * thighDx > 0f && hipWeight > 0.01f)
                    {
                        float overlap = MathF.Min(MathF.Abs(hipDx), MathF.Abs(thighDx));
                        combDx -= MathF.Sign(hipDx) * overlap * 0.50f;
                    }
                    float combDz = hipDz + thighDz;
                    if (hipDz * thighDz > 0f && hipWeight > 0.01f)
                        combDz -= MathF.Sign(hipDz) * MathF.Min(MathF.Abs(hipDz), MathF.Abs(thighDz)) * 0.38f;

                    float nx = v.X + combDx;
                    if (hasThigh)
                        nx = thighSign * SoftMinAbsX(nx * thighSign, absX0, 0.005f * hRef);
                    v = new V(nx, v.Y, v.Z + combDz);
                }

                // F) Proportional Rounded Rear Glutes (scales with hip width + crisp lower gluteal fold!)
                if (sw > 0.01f && Math.Abs(glutesAmt) > 1e-4f && v0.Z < spineZ - 0.004f * hRef)
                {
                    float gluteY = lowY - (0.050f + 0.008f * curves) * hRef;
                    float rearMask = SmoothStep(spineZ - 0.004f * hRef, spineZ - 0.052f * hRef, v0.Z);
                    float gluteX = 0.062f * hRef * (1f + 0.48f * MathF.Max(0f, hipsAmt));
                    float gluteRx = 0.118f * hRef * (1f + 0.42f * MathF.Max(0f, hipsAmt));
                    float gluteRy = 0.125f * hRef * (1f + 0.15f * MathF.Max(0f, glutesAmt));
                    float dx = (v0.X - side0 * gluteX) / gluteRx;
                    float dy = (v0.Y - gluteY) / gluteRy;
                    float r2 = dx * dx + dy * dy;
                    if (r2 < 1.44f)
                    {
                        float gFall = MathF.Pow(1f - r2 / 1.44f, 1.52f) * rearMask * sw;
                        float cleftGate = 0.52f + 0.48f * SmoothStep(0.004f * hRef, 0.032f * hRef, absX0);
                        float lowerRound = 1f + 0.20f * SmoothStep(0.12f, -0.45f, dy) * (1f - SmoothStep(-0.58f, -0.98f, dy));
                        float dzRear = -glutesAmt * 0.054f * hRef * gFall * cleftGate * lowerRound;
                        float dxOut = side0 * glutesAmt * 0.013f * hRef * gFall * SmoothStep(0.02f * hRef, 0.09f * hRef, absX0);
                        float dyLift = glutesAmt * 0.005f * hRef * gFall * SmoothStep(-0.5f, 0.5f, dy);
                        // Gentle under-glute tuck where the lower buttock meets the upper hamstring
                        float foldBand = (1f - SmoothStep(0.004f * hRef, 0.028f * hRef, MathF.Abs(v0.Y - (lowY - 0.146f * hRef))))
                            * SmoothStep(0.010f * hRef, 0.045f * hRef, absX0) * (1f - SmoothStep(0.095f * hRef, 0.155f * hRef, absX0));
                        float foldTuck = MathF.Max(0f, glutesAmt) * 0.010f * hRef * foldBand * rearMask * sw;
                        v = new V(v.X + dxOut, v.Y + dyLift, v.Z + dzRear + foldTuck);
                        if (gFall > 0.12f) hipSubVerts.Add(i);
                    }
                }

                bodyPart.Vertices[i] = v;
            }

            // Spatially-welded volume-preserving Taubin smoothing across sculpted bust & curvy hips/glutes (zero UV seam splits!)
            if (bustSubVerts.Count > 20)
                TaubinSmoothSubset(bodyPart, bustSubVerts, iterations: 2, lambda: 0.22f, mu: -0.23f);
            if (hipSubVerts.Count > 30 && (hipsAmt > 0.16f || glutesAmt > 0.18f))
                TaubinSmoothSubset(bodyPart, hipSubVerts, iterations: 2, lambda: 0.18f, mu: -0.19f);

            if (MathF.Abs(calvesAmt) > 0f)
            {
                ShapeCalf(bodyPart, lKnee, lAnkle, bIdx["leftLowerLeg"], calvesAmt);
                ShapeCalf(bodyPart, rKnee, rAnkle, bIdx["rightLowerLeg"], calvesAmt);
            }
            if (curves > 0f)
            {
                ShapeLeg(bodyPart, lHip, lKnee, lAnkle, lLegSet, curves);
                ShapeLeg(bodyPart, rHip, rKnee, rAnkle, rLegSet, curves);
            }
            if (MathF.Abs(armThick - 1f) > 1e-4f)
            {
                ShapeArmThickness(bodyPart, boneWorld, bIdx["leftUpperArm"], bIdx["leftLowerArm"], bIdx["leftHand"], armThick);
                ShapeArmThickness(bodyPart, boneWorld, bIdx["rightUpperArm"], bIdx["rightLowerArm"], bIdx["rightHand"], armThick);
            }
            ShapeArm(bodyPart, boneWorld, bIdx["leftUpperArm"], bIdx["leftLowerArm"], bIdx["leftHand"]);
            ShapeArm(bodyPart, boneWorld, bIdx["rightUpperArm"], bIdx["rightLowerArm"], bIdx["rightHand"]);
            if (spec.HasSculpt)
                Hourglass.Sculpt(bodyPart, boneWorld, bIdx, spec);
            RecomputeWeldedSmoothNormals(bodyPart);
        }
    }

    static void ShapeArmThickness(Surface skin, V[] joints, int upper, int lower, int hand, float scale)
    {
        V sh = joints[upper], el = joints[lower], wr = joints[hand];
        V uVec = el - sh, lVec = wr - el;
        float uLen = uVec.Length(), lLen = lVec.Length();
        if (uLen < 1e-4f || lLen < 1e-4f) return;
        V uDir = uVec / uLen, lDir = lVec / lLen;
        float side = MathF.Sign(el.X - sh.X);
        float delta = scale - 1f;

        for (int i = 0; i < skin.Vertices.Length; i++)
        {
            V p = skin.Vertices[i];
            if (p.X * side <= MathF.Abs(sh.X) * 0.75f) continue;
            float w = WeightOf(skin, i, upper, lower);
            if (w <= 0.05f) continue;

            float alongUpper = V.Dot(p - sh, uDir);
            V axis, dir;
            float taper;
            if (alongUpper <= uLen)
            {
                float t = Math.Clamp(alongUpper / uLen, 0f, 1f);
                axis = sh + uDir * (t * uLen);
                dir = uDir;
                taper = SmoothStep(0.02f, 0.24f, t);
            }
            else
            {
                float alongLower = V.Dot(p - el, lDir);
                float t = Math.Clamp(alongLower / lLen, 0f, 1f);
                if (t > 0.96f) continue;
                axis = el + lDir * (t * lLen);
                dir = lDir;
                // Keep forearm soft and proportional while tapering gently into the wrist
                taper = float.Lerp(0.92f, 0.28f, SmoothStep(0.55f, 0.96f, t));
            }

            V radial = (p - axis) - dir * V.Dot(p - axis, dir);
            skin.Vertices[i] = p + radial * (delta * taper * w);
        }
    }

    static float SoftMinAbsX(float candSigned, float origAbs, float floor)
    {
        float limit = MathF.Min(origAbs, floor);
        float d = candSigned - limit;
        float smooth = limit + 0.5f * (d + MathF.Sqrt(d * d + 0.000009f));
        return MathF.Max(limit * 0.5f, smooth);
    }

    /// <summary>Gives a straight leg its rhythm: a slim knee, a calf that is full high at the back, and a fine ankle.</summary>
    static void ShapeLeg(Surface skin, V hip, V knee, V ankle, HashSet<int> leg, float amount)
    {
        static float Bell(float x) => MathF.Exp(-x * x);
        float span = knee.Y - ankle.Y, thigh = hip.Y - knee.Y, side = MathF.Sign(knee.X);
        if (span < 1e-4f || thigh < 1e-4f) return;
        for (int i = 0; i < skin.Vertices.Length; i++)
        {
            V p = skin.Vertices[i];
            // Down from the knee in shin lengths; above it the thigh, below 0.
            float t = (knee.Y - p.Y) / span;
            if (p.X * side <= 0 || t < -.75f || t > 1.02f) continue;
            float w = WeightInSet(skin, i, leg) * amount * SmoothStep(-.75f, -.45f, t) * SmoothStep(1.02f, .92f, t);
            if (w <= 0f) continue;
            V axis = t < 0 ? V.Lerp(knee, hip, Math.Clamp(-t * span / thigh, 0f, 1f)) : V.Lerp(knee, ankle, t);
            float outX = (p.X - axis.X) * side, outZ = p.Z - axis.Z;
            float outer = SmoothStep(-.02f, .02f, outX), back = SmoothStep(.015f, -.025f, outZ);
            float slim = -.085f * Bell((t - .02f) / .17f) - .13f * Bell((t - .84f) / .20f);
            // The outer calf peaks higher than the inner one, which gives the shin its slant.
            float calf = float.Lerp(.115f * Bell((t - .37f) / .16f), .10f * Bell((t - .30f) / .16f), outer);
            float wide = slim + calf, deep = slim * .8f + .10f * Bell((t - .32f) / .17f) * back + .055f * Bell((t + .03f) / .10f) * (1f - back) * Bell(outX / .03f);
            float x = axis.X + (p.X - axis.X) * (1f + wide * w);
            skin.Vertices[i] = p with { X = side * MathF.Max(MathF.Min(.005f, p.X * side), x * side), Z = axis.Z + outZ * (1f + deep * w) };
        }
    }

    static void ShapeCalf(Surface skin, V knee, V ankle, int shin, float amount)
    {
        float span = knee.Y - ankle.Y;
        if (span < 1e-4f) return;
        for (int i = 0; i < skin.Vertices.Length; i++)
        {
            V p = skin.Vertices[i];
            float t = (knee.Y - p.Y) / span;
            if (t <= .14f || t >= .82f || p.X * knee.X <= 0 || WeightOf(skin, i, shin) <= .5f) continue;

            // The muscle peaks high on the shin and tapers slowly into the Achilles tendon.
            V axis = V.Lerp(knee, ankle, t);
            float swell = amount * SmoothStep(.14f, .35f, t) * SmoothStep(.82f, .35f, t);
            float depth = (p.Z - axis.Z) / span;
            // Keep the shin ridge (+Z) and ease off near the midline on already thick legs.
            float clearance = SmoothStep(.005f, .022f, MathF.Abs(p.X));
            p.X += (p.X - axis.X) * swell * SmoothStep(.04f, -.06f, depth) * clearance;
            p.Z += (p.Z - axis.Z) * swell * SmoothStep(0f, -.08f, depth);
            skin.Vertices[i] = p;
        }
    }

    static void ShapeArm(Surface skin, V[] joints, int upper, int lower, int hand)
    {
        V elbow = joints[lower], wrist = joints[hand];
        float length = V.Distance(elbow, wrist);
        if (length < 1e-4f) return;
        float side = MathF.Sign(wrist.X - elbow.X);

        for (int i = 0; i < skin.Vertices.Length; i++)
        {
            V p = skin.Vertices[i];
            // Signed distance along the outstretched arm in forearm lengths.
            float t = side * (p.X - elbow.X) / length;
            if (t <= -.60f || t >= .80f) continue;
            int start = 4 * i;
            int a = -1, b = -1, free = -1;
            for (int k = start; k < start + 4; k++)
            {
                if (skin.Weights[k] == 0) free = k;
                else if (skin.Bones[k] == upper) a = k;
                else if (skin.Bones[k] == lower) b = k;
            }
            if (a < 0 && b < 0) continue;

            // The inside (+Z) needs a longer transition to avoid folding through
            // itself. Keep any chest or hand contribution in its original slot.
            float front = (p.Z - elbow.Z) / length;
            if (t < .60f)
            {
                float width = .24f + .40f * SmoothStep(-.12f, .12f, front);
                float blend = SmoothStep(-width, width, t);
                float amount = SmoothStep(.60f, .32f, MathF.Abs(t));
                float oldLower = b < 0 ? 0 : skin.Weights[b];
                float total = oldLower + (a < 0 ? 0 : skin.Weights[a]);
                float next = oldLower + amount * (total * blend - oldLower);
                if (a < 0 && next < total) a = free;
                if (b < 0 && next > 0) b = free;
                if (a >= 0 && b >= 0)
                {
                    skin.Bones[a] = (ushort)upper;
                    skin.Bones[b] = (ushort)lower;
                    skin.Weights[a] = total - next;
                    skin.Weights[b] = next;
                }
            }

            // Define the back of the elbow and the fuller muscle just below it.
            // Use position alone so texture seams get the same displacement.
            float tip = SmoothStep(.18f, 0, MathF.Abs(t)) * SmoothStep(0, -.13f, front);
            float belly = SmoothStep(.02f, .32f, t) * SmoothStep(.80f, .32f, t);
            V axis = V.Lerp(elbow, wrist, t);
            p.Y += (p.Y - axis.Y) * .10f * belly;
            p.Z += (p.Z - axis.Z) * .07f * belly - .018f * length * tip;
            skin.Vertices[i] = p;
        }
    }

    static float SmoothStep(float e0, float e1, float x)
    {
        float t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    // Split selected triangles into four and split their neighbors along shared edges,
    // including edges duplicated at UV seams.
    static void SubdivideRegion(Surface s, float yMin, float yMax, float maxAbsX, float minZ)
    {
        int triCount = s.Indices.Length / 3;
        var flagged = new bool[triCount];
        int flagCount = 0;
        for (int t = 0; t < triCount; t++)
        {
            int ia = s.Indices[t * 3], ib = s.Indices[t * 3 + 1], ic = s.Indices[t * 3 + 2];
            V c = (s.Vertices[ia] + s.Vertices[ib] + s.Vertices[ic]) * (1f / 3f);
            if (c.Y >= yMin && c.Y <= yMax && MathF.Abs(c.X) <= maxAbsX && c.Z >= minZ)
            {
                flagged[t] = true;
                flagCount++;
            }
        }
        if (flagCount == 0) return;

        var verts = new List<V>(s.Vertices);
        var norms = new List<V>(s.Normals);
        var uvs = new List<Vector2>(s.Uv);
        var bones = new List<ushort>(s.Bones);
        var weights = new List<float>(s.Weights);

        // Key edges by spatial endpoint positions (rounded to 0.1mm) so UV seams stay welded cleanly!
        static (int, int, int) PosKey(V p) => ((int)MathF.Round(p.X * 10000f), (int)MathF.Round(p.Y * 10000f), (int)MathF.Round(p.Z * 10000f));
        static ((int, int, int), (int, int, int)) SpatialEdgeKey(V a, V b)
        {
            var ka = PosKey(a); var kb = PosKey(b);
            return ka.CompareTo(kb) <= 0 ? (ka, kb) : (kb, ka);
        }

        // Mark all spatial edges belonging to flagged triangles as split edges
        var splitSpatial = new HashSet<((int, int, int), (int, int, int))>();
        for (int t = 0; t < triCount; t++)
        {
            if (!flagged[t]) continue;
            int ia = s.Indices[t * 3], ib = s.Indices[t * 3 + 1], ic = s.Indices[t * 3 + 2];
            splitSpatial.Add(SpatialEdgeKey(verts[ia], verts[ib]));
            splitSpatial.Add(SpatialEdgeKey(verts[ib], verts[ic]));
            splitSpatial.Add(SpatialEdgeKey(verts[ic], verts[ia]));
        }

        var midCache = new Dictionary<(int, int), int>();
        int GetMidpoint(int a, int b)
        {
            var key = a < b ? (a, b) : (b, a);
            if (midCache.TryGetValue(key, out int m)) return m;
            m = verts.Count;
            midCache[key] = m;
            verts.Add((verts[a] + verts[b]) * 0.5f);
            V n = norms[a] + norms[b];
            norms.Add(n.LengthSquared() > 1e-8f ? V.Normalize(n) : V.UnitZ);
            uvs.Add((uvs[a] + uvs[b]) * 0.5f);

            // Merge & renormalize 4-bone weights from both endpoints
            var mix = new (int bn, float wt)[8];
            int used = 0;
            for (int end = 0; end < 2; end++)
            {
                int src = end == 0 ? a : b;
                for (int k = 0; k < 4; k++)
                {
                    float w = weights[src * 4 + k] * 0.5f;
                    if (w <= 1e-6f) continue;
                    int bn = bones[src * 4 + k];
                    bool merged = false;
                    for (int j = 0; j < used; j++)
                        if (mix[j].bn == bn) { mix[j].wt += w; merged = true; break; }
                    if (!merged && used < 8) mix[used++] = (bn, w);
                }
            }
            for (int p = 0; p < used - 1; p++)
                for (int q = p + 1; q < used; q++)
                    if (mix[q].wt > mix[p].wt) (mix[p], mix[q]) = (mix[q], mix[p]);
            float sum = 0f;
            int keep = Math.Min(4, used);
            for (int k = 0; k < keep; k++) sum += mix[k].wt;
            float inv = sum > 1e-6f ? 1f / sum : 1f;
            for (int k = 0; k < 4; k++)
            {
                bones.Add(k < keep ? (ushort)mix[k].bn : (ushort)0);
                weights.Add(k < keep ? mix[k].wt * inv : 0f);
            }
            return m;
        }

        var newIdx = new List<int>(s.Indices.Length + flagCount * 9);
        for (int t = 0; t < triCount; t++)
        {
            int ia = s.Indices[t * 3], ib = s.Indices[t * 3 + 1], ic = s.Indices[t * 3 + 2];
            bool sab = splitSpatial.Contains(SpatialEdgeKey(verts[ia], verts[ib]));
            bool sbc = splitSpatial.Contains(SpatialEdgeKey(verts[ib], verts[ic]));
            bool sca = splitSpatial.Contains(SpatialEdgeKey(verts[ic], verts[ia]));
            int splits = (sab ? 1 : 0) + (sbc ? 1 : 0) + (sca ? 1 : 0);

            if (splits == 0)
            {
                newIdx.Add(ia); newIdx.Add(ib); newIdx.Add(ic);
            }
            else if (splits == 3)
            {
                int mab = GetMidpoint(ia, ib), mbc = GetMidpoint(ib, ic), mca = GetMidpoint(ic, ia);
                newIdx.Add(ia); newIdx.Add(mab); newIdx.Add(mca);
                newIdx.Add(mab); newIdx.Add(ib); newIdx.Add(mbc);
                newIdx.Add(mca); newIdx.Add(mbc); newIdx.Add(ic);
                newIdx.Add(mab); newIdx.Add(mbc); newIdx.Add(mca);
            }
            else if (splits == 1)
            {
                int v0, v1, v2;
                if (sab) { v0 = ia; v1 = ib; v2 = ic; }
                else if (sbc) { v0 = ib; v1 = ic; v2 = ia; }
                else { v0 = ic; v1 = ia; v2 = ib; }
                int m01 = GetMidpoint(v0, v1);
                newIdx.Add(v0); newIdx.Add(m01); newIdx.Add(v2);
                newIdx.Add(m01); newIdx.Add(v1); newIdx.Add(v2);
            }
            else
            {
                int v0, v1, v2;
                if (!sbc) { v0 = ia; v1 = ib; v2 = ic; }
                else if (!sca) { v0 = ib; v1 = ic; v2 = ia; }
                else { v0 = ic; v1 = ia; v2 = ib; }
                int m01 = GetMidpoint(v0, v1), m20 = GetMidpoint(v2, v0);
                newIdx.Add(v0); newIdx.Add(m01); newIdx.Add(m20);
                newIdx.Add(m01); newIdx.Add(v1); newIdx.Add(v2);
                newIdx.Add(m01); newIdx.Add(v2); newIdx.Add(m20);
            }
        }

        s.Vertices = verts.ToArray();
        s.Normals = norms.ToArray();
        s.Uv = uvs.ToArray();
        s.Bones = bones.ToArray();
        s.Weights = weights.ToArray();
        s.Indices = newIdx.ToArray();
    }

    // Spatially-welded Taubin smoothing so UV-seam vertices move identically and never tear open
    static void TaubinSmoothSubset(Surface s, List<int> subset, int iterations, float lambda, float mu)
    {
        static (int, int, int) PosKey(V p) => ((int)MathF.Round(p.X * 10000f), (int)MathF.Round(p.Y * 10000f), (int)MathF.Round(p.Z * 10000f));
        var keyToGroup = new Dictionary<(int, int, int), int>(s.Vertices.Length);
        var vertGroup = new int[s.Vertices.Length];
        var groupVerts = new List<List<int>>();
        var groupPos = new List<V>();
        for (int i = 0; i < s.Vertices.Length; i++)
        {
            var key = PosKey(s.Vertices[i]);
            if (!keyToGroup.TryGetValue(key, out int g))
            {
                g = groupVerts.Count;
                keyToGroup[key] = g;
                groupVerts.Add([]);
                groupPos.Add(s.Vertices[i]);
            }
            vertGroup[i] = g;
            groupVerts[g].Add(i);
        }

        var activeGroups = new HashSet<int>();
        foreach (int i in subset) activeGroups.Add(vertGroup[i]);
        var adj = new Dictionary<int, HashSet<int>>(activeGroups.Count);
        foreach (int g in activeGroups) adj[g] = [];
        for (int t = 0; t + 2 < s.Indices.Length; t += 3)
        {
            int ga = vertGroup[s.Indices[t]], gb = vertGroup[s.Indices[t + 1]], gc = vertGroup[s.Indices[t + 2]];
            if (activeGroups.Contains(ga)) { if (gb != ga) adj[ga].Add(gb); if (gc != ga) adj[ga].Add(gc); }
            if (activeGroups.Contains(gb)) { if (ga != gb) adj[gb].Add(ga); if (gc != gb) adj[gb].Add(gc); }
            if (activeGroups.Contains(gc)) { if (ga != gc) adj[gc].Add(ga); if (gb != gc) adj[gc].Add(gb); }
        }

        var next = new Dictionary<int, V>(activeGroups.Count);
        void Step(float factor)
        {
            next.Clear();
            foreach (int g in activeGroups)
            {
                var nbs = adj[g];
                if (nbs.Count < 3) continue;
                V p = groupPos[g];
                // Smoothly fade near centerline so cleavage & gluteal cleft stay crisp without a hard ridge
                float centerFade = SmoothStep(0.008f, 0.024f, MathF.Abs(p.X));
                if (centerFade <= 0.01f) continue;
                V avg = V.Zero;
                foreach (int nb in nbs) avg += groupPos[nb];
                avg /= nbs.Count;
                next[g] = p + (avg - p) * (factor * centerFade);
            }
            foreach (var (g, np) in next) groupPos[g] = np;
        }
        for (int it = 0; it < iterations; it++)
        {
            Step(lambda);
            Step(mu);
        }
        foreach (int g in activeGroups)
        {
            V p = groupPos[g];
            foreach (int vi in groupVerts[g]) s.Vertices[vi] = p;
        }
    }

    static void PaintAnatomicalBustShading(Surface body, V[] boneWorld, Dictionary<string, int> bIdx, BodySpec spec, int skinRgb, int shadowRgb)
    {
        if (body.Pixels == null || body.W < 64 || body.H < 64 || body.Uv.Length != body.Vertices.Length) return;
        float chestY = boneWorld[bIdx["chest"]].Y;
        float upperChestY = boneWorld[bIdx["upperChest"]].Y;
        float neckY = boneWorld[bIdx["neck"]].Y;
        float lowY = boneWorld[bIdx["hips"]].Y;
        float spineZ = boneWorld[bIdx["spine"]].Z;
        float bustAmt = Math.Clamp(spec.Bust, 1.0f, 2.4f) - 1.0f;
        float cleav = Math.Clamp(spec.Cleavage, 0f, 1f);
        float glutesAmt = Math.Clamp(spec.Glutes, 1.0f, 1.7f) - 1.0f;
        float curves = Math.Clamp(spec.Curves, 0f, 1f);

        // Find sculpted bust peak height
        float by = upperChestY + 0.02f;
        float bestZ = -10f;
        for (int i = 0; i < body.Vertices.Length; i++)
        {
            V pv = body.Vertices[i];
            if (pv.Y >= chestY && pv.Y <= neckY - 0.025f && pv.X >= 0.028f && pv.X <= 0.145f && pv.Z > bestZ)
            { bestZ = pv.Z; by = pv.Y; }
        }

        // Compute gentle warm skin shadow tint (ensuring fair skin ALWAYS stays r >= 165, r >= g >= b)
        var (sr, sg, sb) = RecipeColor.Unpack(skinRgb);
        var (shr, shg, shb) = RecipeColor.Unpack(shadowRgb);
        int warmCreaseRgb = RecipeColor.Pack(
            Math.Max(sr > 210 ? 174 : 64, (int)(sr * 0.62f + shr * 0.38f)),
            Math.Max(sr > 210 ? 136 : 44, (int)(sg * 0.58f + shg * 0.42f)),
            Math.Max(sr > 210 ? 124 : 34, (int)(sb * 0.56f + shb * 0.44f)), 255);

        // Compute per-vertex shading weights (cleavage + underbust + optional subtle under-glute contour)
        var vWeight = new float[body.Vertices.Length];
        for (int i = 0; i < body.Vertices.Length; i++)
        {
            V v = body.Vertices[i];
            float absX = MathF.Abs(v.X);
            float w = 0f;
            if (v.Z >= spineZ + 0.025f && v.Y >= chestY - 0.055f && v.Y <= neckY - 0.015f)
            {
                float cleavW = (1f - SmoothStep(0.002f, 0.026f, absX)) *
                               (1f - SmoothStep(0.010f, 0.064f, MathF.Abs(v.Y - (by + 0.004f)))) *
                               cleav * MathF.Min(1f, bustAmt + 0.2f) * 0.22f;
                float underW = (1f - SmoothStep(0.006f, 0.028f, MathF.Abs(v.Y - (by - 0.054f)))) *
                               SmoothStep(0.012f, 0.036f, absX) * (1f - SmoothStep(0.088f, 0.138f, absX)) *
                               MathF.Min(1f, bustAmt) * 0.16f;
                w = MathF.Max(cleavW, underW);
            }
            if (curves > 0.35f && glutesAmt > 0.15f && v.Z < spineZ - 0.03f && v.Y >= lowY - 0.175f && v.Y <= lowY - 0.105f)
            {
                float gluteFoldW = (1f - SmoothStep(0.004f, 0.020f, MathF.Abs(v.Y - (lowY - 0.142f)))) *
                                   SmoothStep(0.008f, 0.032f, absX) * (1f - SmoothStep(0.095f, 0.150f, absX)) *
                                   MathF.Min(1f, glutesAmt) * curves * 0.14f;
                w = MathF.Max(w, gluteFoldW);
            }
            vWeight[i] = w;
        }

        // Rasterize vertex weights smoothly across UV triangles (eliminates 5px polka-dot stippling!)
        int tw = body.W, th = body.H;
        var weightBuf = new float[tw * th];
        for (int t = 0; t + 2 < body.Indices.Length; t += 3)
        {
            int ia = body.Indices[t], ib = body.Indices[t + 1], ic = body.Indices[t + 2];
            float wa = vWeight[ia], wb = vWeight[ib], wc = vWeight[ic];
            if (wa <= 0.004f && wb <= 0.004f && wc <= 0.004f) continue;

            Vector2 ua = new(body.Uv[ia].X * tw, body.Uv[ia].Y * th);
            Vector2 ub = new(body.Uv[ib].X * tw, body.Uv[ib].Y * th);
            Vector2 uc = new(body.Uv[ic].X * tw, body.Uv[ic].Y * th);
            float area = (ub.X - ua.X) * (uc.Y - ua.Y) - (uc.X - ua.X) * (ub.Y - ua.Y);
            if (MathF.Abs(area) < 1e-4f) continue;
            float invArea = 1f / area;

            int minX = Math.Clamp((int)MathF.Floor(MathF.Min(ua.X, MathF.Min(ub.X, uc.X))) - 1, 0, tw - 1);
            int maxX = Math.Clamp((int)MathF.Ceiling(MathF.Max(ua.X, MathF.Max(ub.X, uc.X))) + 1, 0, tw - 1);
            int minY = Math.Clamp((int)MathF.Floor(MathF.Min(ua.Y, MathF.Min(ub.Y, uc.Y))) - 1, 0, th - 1);
            int maxY = Math.Clamp((int)MathF.Ceiling(MathF.Max(ua.Y, MathF.Max(ub.Y, uc.Y))) + 1, 0, th - 1);

            for (int py = minY; py <= maxY; py++)
            {
                float y = py + 0.5f;
                for (int px = minX; px <= maxX; px++)
                {
                    float x = px + 0.5f;
                    float ba = ((ub.X - x) * (uc.Y - y) - (uc.X - x) * (ub.Y - y)) * invArea;
                    float bb = ((uc.X - x) * (ua.Y - y) - (ua.X - x) * (uc.Y - y)) * invArea;
                    float bc = 1f - ba - bb;
                    if (ba < -0.04f || bb < -0.04f || bc < -0.04f) continue;
                    float ca = Math.Clamp(ba, 0f, 1f), cb = Math.Clamp(bb, 0f, 1f), cc = Math.Clamp(bc, 0f, 1f);
                    float s = ca + cb + cc;
                    float w = s > 1e-5f ? (wa * ca + wb * cb + wc * cc) / s : 0f;
                    int idx = py * tw + px;
                    if (w > weightBuf[idx]) weightBuf[idx] = w;
                }
            }
        }
        for (int i = 0; i < weightBuf.Length; i++)
        {
            float w = weightBuf[i];
            if (w <= 0.005f) continue;
            int bg = body.Pixels[i] & 0xffffff;
            body.Pixels[i] = RecipeColor.WithAlpha(RecipeColor.Lerp(bg, warmCreaseRgb & 0xffffff, w), 255);
        }
    }

    internal static void RecomputeWeldedSmoothNormals(Surface s)
    {
        var acc = new Dictionary<(int, int, int), V>(s.Vertices.Length);
        static (int, int, int) Key(V p) => ((int)MathF.Round(p.X * 10000f), (int)MathF.Round(p.Y * 10000f), (int)MathF.Round(p.Z * 10000f));
        var idx = s.Indices;
        for (int i = 0; i + 2 < idx.Length; i += 3)
        {
            int a = idx[i], b = idx[i + 1], c = idx[i + 2];
            V n = V.Cross(s.Vertices[b] - s.Vertices[a], s.Vertices[c] - s.Vertices[a]);
            var ka = Key(s.Vertices[a]); var kb = Key(s.Vertices[b]); var kc = Key(s.Vertices[c]);
            acc[ka] = acc.TryGetValue(ka, out var va) ? va + n : n;
            acc[kb] = acc.TryGetValue(kb, out var vb) ? vb + n : n;
            acc[kc] = acc.TryGetValue(kc, out var vc) ? vc + n : n;
        }
        for (int i = 0; i < s.Vertices.Length; i++)
        {
            if (acc.TryGetValue(Key(s.Vertices[i]), out var sum) && sum.LengthSquared() > 1e-12f)
                s.Normals[i] = V.Normalize(sum);
            else if (s.Normals[i].LengthSquared() > 1e-6f)
                s.Normals[i] = V.Normalize(s.Normals[i]);
            else
                s.Normals[i] = V.UnitY;
        }
    }

    internal static void RecomputeSmoothNormals(Surface s)
    {
        var acc = new V[s.Vertices.Length];
        var idx = s.Indices;
        for (int i = 0; i < idx.Length; i += 3)
        {
            int a = idx[i], b = idx[i + 1], c = idx[i + 2];
            V n = V.Cross(s.Vertices[b] - s.Vertices[a], s.Vertices[c] - s.Vertices[a]);
            acc[a] += n; acc[b] += n; acc[c] += n;
        }
        for (int i = 0; i < acc.Length; i++)
        {
            float lenSq = acc[i].LengthSquared();
            s.Normals[i] = lenSq > 1e-12f ? acc[i] / MathF.Sqrt(lenSq) : (s.Normals[i].LengthSquared() > 1e-6f ? V.Normalize(s.Normals[i]) : V.UnitY);
        }
    }

    static float WeightOf(Surface s, int v, int b0, int b1 = -1, int b2 = -1)
    {
        float sum = 0;
        for (int k = 0; k < 4; k++)
        {
            int b = s.Bones[v * 4 + k];
            if (b == b0 || b == b1 || b == b2) sum += s.Weights[v * 4 + k];
        }
        return sum;
    }

    static float WeightInSet(Surface s, int v, HashSet<int> set)
    {
        float sum = 0;
        for (int k = 0; k < 4; k++)
            if (set.Contains(s.Bones[v * 4 + k])) sum += s.Weights[v * 4 + k];
        return sum;
    }
}
