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

    public static Rig LoadBase(BodySpec? body = null, FaceSpec? face = null, string? vrmPath = null)
    {
        body ??= new BodySpec();
        face ??= new FaceSpec();

        string path = FindBaseVrm(vrmPath);
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 20 || BitConverter.ToUInt32(bytes, 0) != 0x46546C67u)
            throw new InvalidDataException("Invalid VRM/GLB header.");

        int jsonLen = BitConverter.ToInt32(bytes, 12);
        var gltf = JsonNode.Parse(bytes.AsSpan(20, jsonLen))!;
        int binOffset = 20 + jsonLen;
        int binLen = BitConverter.ToInt32(bytes, binOffset);
        byte[] bin = bytes.AsSpan(binOffset + 8, binLen).ToArray();

        var nodes = gltf["nodes"]!.AsArray();
        var parentNode = new int[nodes.Count];
        Array.Fill(parentNode, -1);
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i]?["children"] is JsonArray ch)
                foreach (var c in ch)
                    parentNode[Rig.Index(c)] = i;
        }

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
            var bv = gltf["bufferViews"]![bvIdx]!;
            int off = bv["byteOffset"]?.GetValue<int>() ?? 0;
            int len = Rig.Index(bv["byteLength"]);
            return Png.Read(bin.AsSpan(off, len));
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
        float skinSpec = Math.Clamp(body.SkinSpecular, 0f, 1.2f);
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
                        CleanBodySkinTexture(tex.pixels, mean, targetSkinRgb, MaleBody.Wanted(body));
                        bodySurf.Pixels = tex.pixels;
                        bodySurf.W = tex.w;
                        bodySurf.H = tex.h;
                    }
                    bodySurf.Style = new MaterialStyle
                    {
                        Roughness = skinRough,
                        Specular = skinSpec,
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
                            FaceFinish.PaintIris(tex.pixels, tex.w, tex.h, eyeRgb, face.Eyes.Glow is { } glow ? RecipeColor.Parse(glow, eyeRgb) : null, Math.Clamp(face.Eyes.Depth, 0, 1));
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
                    rig.Parts.Add(surf);
                }
            }
        }

        FaceFinish.SizeIris(rig, Math.Clamp(face.Eyes.IrisSize, .8f, 1.3f));
        FaceFinish.RestMouth(rig, Math.Clamp(face.Smile, -1, 1));
        FaceFinish.OpenMouth(rig);

        // Apply recipe body proportion scaling & smooth anatomical shaping BEFORE hair & garments
        body.CheckHourglass();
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
        float headScale = Math.Clamp(spec.Head, 0.78f, 1.18f);
        float shoulderScale = Math.Clamp(spec.Shoulders, 0.85f, 1.18f);
        float targetHeight = Math.Clamp(spec.Height, 1.35f, 2.05f);
        float waistAmt = Math.Clamp(spec.Waist, 0.68f, 1.25f) - 1f;
        float bustAmt = Math.Clamp(spec.Bust, 0.70f, 2.20f) - 1f;
        float cleavage = Math.Clamp(spec.Cleavage, 0f, 1f);
        float bustLift = Math.Clamp(spec.BustLift, -0.5f, 0.5f);
        float hipsAmt = Math.Clamp(spec.Hips, 0.80f, 1.55f) - 1f;
        float thighsAmt = Math.Clamp(spec.Thighs, 0.80f, 1.50f) - 1f;
        float calvesAmt = Math.Clamp(spec.Calves, 0.80f, 1.20f) - 1f;
        float glutesAmt = Math.Clamp(spec.Glutes, 0.80f, 1.55f) - 1f;
        float legThick = Math.Clamp(spec.LegThickness, 0.85f, 1.20f);
        float curves = Math.Clamp(spec.Curves, 0f, 1f);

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

            var lArmSet = lArmBones.Select(n => bIdx[n]).ToHashSet();
            var rArmSet = rArmBones.Select(n => bIdx[n]).ToHashSet();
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

        // 5) True Curvy Anime Anatomy Sculpting: localized bust subdivision, dual-lobe bust & deep cleavage,
        //    narrow hourglass waist, wide curved hips, rounded rear glutes, and tapered plush thighs!
        if (rig.Parts.Find(p => p.Name == "skin_body") is { } bodyPart)
        {
            float lowY = boneWorld[bIdx["hips"]].Y;
            float spineY = boneWorld[bIdx["spine"]].Y;
            float chestY = boneWorld[bIdx["chest"]].Y;
            float upperChestY = boneWorld[bIdx["upperChest"]].Y;
            float neckY = boneWorld[bIdx["neck"]].Y;
            float spineZ = boneWorld[bIdx["spine"]].Z;

            // Subdivide front bust & cleavage triangles cleanly (T-junction-free!) when sculpting curvy busts
            // so large curved lobes & deep cleavage valleys are 100% buttery-smooth with ZERO low-poly faceting!
            if (bustAmt > 0.25f || cleavage > 0.25f || spec.Hourglass > 0)
                SubdivideRegion(bodyPart, chestY - 0.045f, neckY - 0.012f, 0.148f, spineZ + 0.012f);

            var torsoSet = new HashSet<int> { bIdx["hips"], bIdx["spine"], bIdx["chest"], bIdx["upperChest"] };
            var seatSet = new HashSet<int> { bIdx["hips"], bIdx["spine"], bIdx["leftUpperLeg"], bIdx["rightUpperLeg"] };
            var lLegSet = new HashSet<int> { bIdx["leftUpperLeg"], bIdx["leftLowerLeg"] };
            var rLegSet = new HashSet<int> { bIdx["rightUpperLeg"], bIdx["rightLowerLeg"] };

            V lHip = boneWorld[bIdx["leftUpperLeg"]], lKnee = boneWorld[bIdx["leftLowerLeg"]], lAnkle = boneWorld[bIdx["leftFoot"]];
            V rHip = boneWorld[bIdx["rightUpperLeg"]], rKnee = boneWorld[bIdx["rightLowerLeg"]], rAnkle = boneWorld[bIdx["rightFoot"]];

            // Measure natural left/right breast lobe centers directly on skin_body before sculpting
            float peakX = 0.056f, peakY = upperChestY + (neckY - upperChestY) * 0.14f, peakZ = spineZ + 0.10f;
            float bestZ = -10f;
            for (int i = 0; i < bodyPart.Vertices.Length; i++)
            {
                V pv = bodyPart.Vertices[i];
                if (pv.Y >= chestY && pv.Y <= neckY - 0.025f && pv.X >= 0.028f && pv.X <= 0.105f && pv.Z > bestZ)
                {
                    bestZ = pv.Z;
                    peakX = pv.X;
                    peakY = pv.Y;
                    peakZ = pv.Z;
                }
            }
            float bx = Math.Clamp(peakX, 0.046f, 0.068f);
            float by = Math.Clamp(peakY, chestY + 0.03f, neckY - 0.045f);
            float bustZoneHalfY = Math.Max(0.065f, (neckY - chestY) * 0.56f);

            var bustSubVerts = new List<int>();
            for (int i = 0; i < bodyPart.Vertices.Length; i++)
            {
                var v = bodyPart.Vertices[i];
                float tw = WeightInSet(bodyPart, i, torsoSet);
                float sw = WeightInSet(bodyPart, i, seatSet);

                // A) True Dual-Lobe Anatomical Bust & Deep Cleavage Sculptor
                if (tw > 0.01f && (Math.Abs(bustAmt) > 1e-4f || cleavage > 0.01f) && v.Z > spineZ - 0.008f)
                {
                    float side = v.X >= 0f ? 1f : -1f;
                    float absX = MathF.Abs(v.X);
                    float frontMask = SmoothStep(spineZ - 0.006f, spineZ + 0.048f, v.Z);
                    float yBand = 1f - SmoothStep(0.020f, bustZoneHalfY * 1.15f, MathF.Abs(v.Y - by));

                    if (frontMask > 0f && yBand > 0f)
                    {
                        float rxLobe = 0.064f + 0.016f * MathF.Max(0f, bustAmt);
                        float ryUp = 0.064f + 0.014f * MathF.Max(0f, bustAmt);
                        float ryDn = 0.058f + 0.018f * MathF.Max(0f, bustAmt);

                        float dx = (v.X - side * bx) / rxLobe;
                        float dy = (v.Y - by) / (v.Y >= by ? ryUp : ryDn);
                        float r2 = dx * dx + dy * dy;
                        float falloff = r2 < 1.38f ? MathF.Pow(1f - r2 / 1.38f, 1.60f) : 0f;

                        // Strictly anchor sternum at x==0 so lobes swell dramatically on BOTH sides creating real 3D cleavage!
                        float valleyWidth = 0.029f - 0.010f * cleavage;
                        float sternumGate = SmoothStep(0.002f, MathF.Max(0.014f, valleyWidth), absX);

                        if (falloff > 0.001f)
                        {
                            if (bustAmt > 0f)
                            {
                                // Plush forward globe projection (+Z)
                                float dz = bustAmt * 0.072f * falloff * sternumGate * frontMask * tw;
                                // Rounded lateral overhang on outer slope + gentle medial squeeze inward toward cleavage!
                                float outerFrac = SmoothStep(-0.05f, 0.85f, dx * side);
                                float innerFrac = SmoothStep(-0.05f, 0.85f, -dx * side);
                                float dOutX = side * bustAmt * 0.030f * falloff * outerFrac * frontMask * tw;
                                float dInX = -side * cleavage * MathF.Min(1.0f, bustAmt) * 0.018f * falloff * innerFrac * SmoothStep(0.006f, 0.028f, absX) * frontMask * tw;
                                float newX = v.X + dOutX + dInX;
                                // Prevent medial vertices from ever crossing centerline x==0
                                if (side > 0f && newX < 0.004f && v.X > 0.004f) newX = 0.004f;
                                if (side < 0f && newX > -0.004f && v.X < -0.004f) newX = -0.004f;

                                // Natural rounded upper push-up curve + curved underbust fullness/weight
                                float upperFrac = SmoothStep(-0.15f, 0.75f, dy);
                                float lowerFrac = SmoothStep(0.15f, -0.75f, dy);
                                float dY = (0.013f * (0.45f + bustLift) * upperFrac - 0.015f * (1f - bustLift * 0.55f) * lowerFrac)
                                    * bustAmt * falloff * sternumGate * frontMask * tw;

                                v = new V(newX, v.Y + dY, v.Z + dz);
                                bustSubVerts.Add(i);
                            }
                            else
                            {
                                // Smaller bust reduction
                                float dz = bustAmt * 0.045f * falloff * sternumGate * frontMask * tw;
                                v = new V(v.X, v.Y, v.Z + dz);
                            }
                        }

                        // Gently recess center sternum crease so deep anime cleavage reads crisply in 3/4 & bust views!
                        if (cleavage > 0.05f && bustAmt > 0.05f && absX < 0.026f)
                        {
                            float centerValley = 1f - SmoothStep(0.001f, 0.025f, absX);
                            float vCrease = 1f - SmoothStep(0.010f, 0.062f, MathF.Abs(v.Y - (by + 0.005f)));
                            float recess = 0.011f * cleavage * MathF.Min(1.1f, bustAmt) * centerValley * vCrease * frontMask * tw;
                            v = v with { Z = v.Z - recess };
                        }
                    }
                }

                // B) Crisp Narrow Hourglass Waist Taper
                if (tw > 0.01f && Math.Abs(waistAmt) > 1e-4f)
                {
                    float waistCentre = float.Lerp(spineY, chestY, 0.50f);
                    float waistReach = Math.Max(0.085f, (upperChestY - lowY) * 0.54f);
                    float near = 1f - Math.Abs(v.Y - waistCentre) / waistReach;
                    if (near > 0f)
                    {
                        float sm = near * near * (3f - 2f * near) * tw;
                        float sx = 1f + waistAmt * sm;
                        float sz = 1f + waistAmt * sm * 0.78f;
                        v = new V(v.X * sx, v.Y, spineZ + (v.Z - spineZ) * sz);
                    }
                }

                // C) Wide Curved Hourglass Hips (silky-smooth asymmetric vertical blend flowing straight into plush upper thighs!)
                if (sw > 0.01f && Math.Abs(hipsAmt) > 1e-4f)
                {
                    float hipCentre = lowY - (spineY - lowY) * (0.42f - 0.34f * curves);
                    float hipReachUp = Math.Max(0.11f, (spineY - lowY) * 2.35f) * (1f + 0.25f * curves);
                    float hipReachDn = Math.Max(0.18f, (lowY - lKnee.Y) * 0.56f) * (1f + 0.45f * curves);
                    float dy = v.Y - hipCentre;
                    float near = 1f - MathF.Abs(dy) / (dy >= 0f ? hipReachUp : hipReachDn);
                    if (near > 0f)
                    {
                        float sm = near * near * (3f - 2f * near) * sw;
                        v = new V(v.X * (1f + hipsAmt * sm * 0.86f), v.Y, spineZ + (v.Z - spineZ) * (1f + hipsAmt * sm * 0.48f));
                    }
                }

                // D) Rounded Rear Glutes (strictly rear-facing hemispheres, subtly preserving center gluteal contour!)
                if (sw > 0.01f && Math.Abs(glutesAmt) > 1e-4f && v.Z < spineZ - 0.005f)
                {
                    float gluteY = lowY - 0.042f;
                    float rearMask = SmoothStep(spineZ - 0.005f, spineZ - 0.055f, v.Z);
                    float side = v.X >= 0f ? 1f : -1f;
                    float absX = MathF.Abs(v.X);
                    float dx = (v.X - side * 0.062f) / 0.115f;
                    float dy = (v.Y - gluteY) / 0.120f;
                    float r2 = dx * dx + dy * dy;
                    if (r2 < 1.38f)
                    {
                        float gFall = MathF.Pow(1f - r2 / 1.38f, 1.55f) * rearMask * sw;
                        float cleftGate = 0.55f + 0.45f * SmoothStep(0.004f, 0.032f, absX);
                        float dzRear = -glutesAmt * 0.052f * gFall * cleftGate;
                        float dxOut = side * glutesAmt * 0.012f * gFall * SmoothStep(0.02f, 0.09f, absX);
                        float dyLift = glutesAmt * 0.006f * gFall * SmoothStep(-0.5f, 0.5f, dy);
                        v = new V(v.X + dxOut, v.Y + dyLift, v.Z + dzRear);
                    }
                }

                // E) Tapered Plush Thighs (full upper/mid-thigh tapering gracefully to slender knees & ankles!)
                //    + legacy uniform LegThickness support
                if (Math.Abs(thighsAmt) > 1e-4f || Math.Abs(legThick - 1f) > 1e-4f)
                {
                    float lw = WeightInSet(bodyPart, i, lLegSet);
                    float rw = WeightInSet(bodyPart, i, rLegSet);
                    if (lw > 0.12f || rw > 0.12f)
                    {
                        bool isLeft = lw >= rw;
                        float legSign = isLeft ? 1f : -1f;
                        V topP = isLeft ? lHip : rHip, midP = isLeft ? lKnee : rKnee, botP = isLeft ? lAnkle : rAnkle;
                        if (v.Y < topP.Y + 0.05f && v.Y > botP.Y)
                        {
                            V axisP = v.Y >= midP.Y
                                ? V.Lerp(midP, topP, Math.Clamp((v.Y - midP.Y) / Math.Max(0.01f, topP.Y - midP.Y), 0f, 1f))
                                : V.Lerp(botP, midP, Math.Clamp((v.Y - botP.Y) / Math.Max(0.01f, midP.Y - botP.Y), 0f, 1f));
                            float w = Math.Max(lw, rw);

                            // Smooth continuous thigh bell flowing straight into the outer hip (ZERO hip-thigh shelf!)
                            float thighEnv = 0f;
                            if (v.Y > midP.Y + 0.035f)
                            {
                                float fUp = (v.Y - (midP.Y + 0.035f)) / Math.Max(0.05f, (topP.Y + 0.02f) - (midP.Y + 0.035f));
                                thighEnv = SmoothStep(0f, 0.58f, fUp) * (1f - 0.15f * SmoothStep(0.95f, 1.18f, fUp));
                            }
                            float s = 1f + (legThick - 1f) * w + thighsAmt * thighEnv * w * 0.88f;
                            float nx = axisP.X + (v.X - axisP.X) * s;
                            float nz = axisP.Z + (v.Z - axisP.Z) * (1f + (legThick - 1f) * w + thighsAmt * thighEnv * w * 0.82f);
                            // Keep inner thighs cleanly separated (zero thigh-to-thigh intersection!)
                            if (legSign > 0f && v.X > 0.005f && nx < 0.005f) nx = 0.005f;
                            if (legSign < 0f && v.X < -0.005f && nx > -0.005f) nx = -0.005f;
                            v = new V(nx, v.Y, nz);
                        }
                    }
                }

                bodyPart.Vertices[i] = v;
            }

            // Gentle volume-preserving Taubin smoothing strictly across the sculpted bust interior for silky anime curves!
            if (bustSubVerts.Count > 20)
                TaubinSmoothSubset(bodyPart, bustSubVerts, iterations: 2, lambda: 0.24f, mu: -0.25f);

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
            ShapeArm(bodyPart, boneWorld, bIdx["leftUpperArm"], bIdx["leftLowerArm"], bIdx["leftHand"]);
            ShapeArm(bodyPart, boneWorld, bIdx["rightUpperArm"], bIdx["rightLowerArm"], bIdx["rightHand"]);
            if (spec.Hourglass > 0)
            {
                // Refine the waist, pelvis and upper leg before shaping.
                SubdivideRegion(bodyPart, float.Lerp(lKnee.Y, lHip.Y, .15f), chestY - .046f, .3f, float.NegativeInfinity);
                Hourglass.Sculpt(bodyPart, boneWorld, bIdx, spec.Hourglass);
            }
            RecomputeWeldedSmoothNormals(bodyPart);
        }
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
                // Rotate so (v0, v1) is the single split edge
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
                // 2 split edges: rotate so (v1, v2) is the single UN-split edge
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

    static void TaubinSmoothSubset(Surface s, List<int> subset, int iterations, float lambda, float mu)
    {
        var active = new HashSet<int>(subset);
        var adj = new Dictionary<int, HashSet<int>>(subset.Count);
        foreach (int i in subset) adj[i] = [];
        for (int t = 0; t + 2 < s.Indices.Length; t += 3)
        {
            int a = s.Indices[t], b = s.Indices[t + 1], c = s.Indices[t + 2];
            if (active.Contains(a)) { adj[a].Add(b); adj[a].Add(c); }
            if (active.Contains(b)) { adj[b].Add(a); adj[b].Add(c); }
            if (active.Contains(c)) { adj[c].Add(a); adj[c].Add(b); }
        }
        var next = new Dictionary<int, V>(subset.Count);
        void Step(float factor)
        {
            next.Clear();
            foreach (int i in subset)
            {
                var nbs = adj[i];
                if (nbs.Count < 3) continue;
                V p = s.Vertices[i];
                // Keep exact sternum valley vertices anchored so cleavage crease stays crisp!
                if (MathF.Abs(p.X) < 0.015f) continue;
                V avg = V.Zero;
                foreach (int nb in nbs) avg += s.Vertices[nb];
                avg /= nbs.Count;
                next[i] = p + (avg - p) * factor;
            }
            foreach (var (i, np) in next) s.Vertices[i] = np;
        }
        for (int it = 0; it < iterations; it++)
        {
            Step(lambda);
            Step(mu);
        }
    }

    static void PaintAnatomicalBustShading(Surface body, V[] boneWorld, Dictionary<string, int> bIdx, BodySpec spec, int skinRgb, int shadowRgb)
    {
        if (body.Pixels == null || body.W < 64 || body.H < 64) return;
        float chestY = boneWorld[bIdx["chest"]].Y;
        float upperChestY = boneWorld[bIdx["upperChest"]].Y;
        float neckY = boneWorld[bIdx["neck"]].Y;
        float spineZ = boneWorld[bIdx["spine"]].Z;
        float bustAmt = Math.Clamp(spec.Bust, 1.0f, 2.2f) - 1.0f;
        float cleav = Math.Clamp(spec.Cleavage, 0f, 1f);

        // Find sculpted bust peak height
        float by = upperChestY + 0.02f;
        float bestZ = -10f;
        for (int i = 0; i < body.Vertices.Length; i++)
        {
            V pv = body.Vertices[i];
            if (pv.Y >= chestY && pv.Y <= neckY - 0.025f && pv.X >= 0.028f && pv.X <= 0.12f && pv.Z > bestZ)
            { bestZ = pv.Z; by = pv.Y; }
        }

        // Compute gentle warm tint (ensuring fair skin ALWAYS stays r >= 165, r >= g >= b!)
        var (sr, sg, sb) = RecipeColor.Unpack(skinRgb);
        var (shr, shg, shb) = RecipeColor.Unpack(shadowRgb);
        int warmCreaseRgb = RecipeColor.Pack(
            Math.Max(sr > 210 ? 172 : 64, (int)(sr * 0.60f + shr * 0.40f)),
            Math.Max(sr > 210 ? 132 : 44, (int)(sg * 0.56f + shg * 0.44f)),
            Math.Max(sr > 210 ? 120 : 34, (int)(sb * 0.54f + shb * 0.46f)), 255);

        // Paint subtle crevice & underbust softness around front bust triangle UV neighborhoods
        var weightBuf = new float[body.W * body.H];
        for (int i = 0; i < body.Vertices.Length; i++)
        {
            V v = body.Vertices[i];
            if (v.Z < spineZ + 0.03f || v.Y < chestY - 0.04f || v.Y > neckY - 0.02f) continue;
            float absX = MathF.Abs(v.X);
            // Center cleavage crevice softness
            float cleavW = (1f - SmoothStep(0.002f, 0.024f, absX)) *
                           (1f - SmoothStep(0.012f, 0.062f, MathF.Abs(v.Y - (by + 0.006f)))) *
                           cleav * MathF.Min(1f, bustAmt + 0.2f) * 0.24f;
            // Subtle underbust fold shadow
            float underW = (1f - SmoothStep(0.005f, 0.026f, MathF.Abs(v.Y - (by - 0.052f)))) *
                           SmoothStep(0.012f, 0.035f, absX) * (1f - SmoothStep(0.085f, 0.125f, absX)) *
                           MathF.Min(1f, bustAmt) * 0.16f;
            float w = MathF.Max(cleavW, underW);
            if (w <= 0.015f) continue;

            int cx = Math.Clamp((int)(body.Uv[i].X * body.W), 2, body.W - 3);
            int cy = Math.Clamp((int)(body.Uv[i].Y * body.H), 2, body.H - 3);
            const int rad = 5;
            for (int dy = -rad; dy <= rad; dy++)
            {
                int py = cy + dy;
                if (py < 0 || py >= body.H) continue;
                for (int dx = -rad; dx <= rad; dx++)
                {
                    int px = cx + dx;
                    if (px < 0 || px >= body.W) continue;
                    float fall = MathF.Max(0f, 1f - MathF.Sqrt(dx * dx + dy * dy) / (rad + 0.5f));
                    int idx = py * body.W + px;
                    float nw = w * fall;
                    if (nw > weightBuf[idx]) weightBuf[idx] = nw;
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
