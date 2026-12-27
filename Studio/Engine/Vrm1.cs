namespace Studio;

// VRM 1.0, the newer avatar file. It is made from the finished 0.x block (Vrm.cs), so every number
// tuned there is kept in one place. What it adds is that a mood can hold back the blink: a smile
// that already shuts the eyes no longer gets a second pair of closed lids on top of it.
public static partial class Export
{
    static readonly Dictionary<string, string> newNames = new()
    {
        ["Joy"] = "happy", ["Angry"] = "angry", ["Sorrow"] = "sad", ["Fun"] = "relaxed", ["Surprised"] = "surprised", ["Neutral"] = "neutral",
        ["Blink"] = "blink", ["Blink_L"] = "blinkLeft", ["Blink_R"] = "blinkRight", ["A"] = "aa", ["I"] = "ih", ["U"] = "ou", ["E"] = "ee", ["O"] = "oh",
        ["LookUp"] = "lookUp", ["LookDown"] = "lookDown", ["LookLeft"] = "lookLeft", ["LookRight"] = "lookRight"
    };

    static void WriteVrm1(JsonNode g, JsonNode old, VrmInfo info, Func<IEnumerable<(int Shape, float Weight)>, float> shut)
    {
        var nodes = g["nodes"]!.AsArray();
        int NodeOfMesh(int mesh) => Enumerable.Range(0, nodes.Count).First(i => nodes[i]!["mesh"] is { } m && Rig.Index(m) == mesh);
        g["extensionsUsed"] = J(new[] { "KHR_materials_unlit", "VRMC_materials_mtoon", "VRMC_springBone", "VRMC_vrm" });
        g["extensions"] = new JsonObject
        {
            ["VRMC_vrm"] = new JsonObject
            {
                ["specVersion"] = "1.0",
                ["meta"] = NewMeta(g, old["meta"]!, info),
                ["humanoid"] = new JsonObject
                {
                    ["humanBones"] = new JsonObject(old["humanoid"]!["humanBones"]!.AsArray().Select(b =>
                        KeyValuePair.Create(NewBone(b!["bone"]!.ToString()), (JsonNode?)J(new { node = Rig.Index(b["node"]) }))))
                },
                ["firstPerson"] = new JsonObject
                {
                    ["meshAnnotations"] = J(Enumerable.Range(0, nodes.Count).Where(i => nodes[i]!["mesh"] != null).Select(i => new { node = i, type = "auto" }))
                },
                ["lookAt"] = NewLook(old["firstPerson"]!),
                ["expressions"] = NewExpressions(old["blendShapeMaster"]!["blendShapeGroups"]!.AsArray(), NodeOfMesh, shut)
            },
            ["VRMC_springBone"] = NewSprings(nodes, old["secondaryAnimation"]!)
        };
        NewMaterials(g["materials"]!.AsArray(), old["materialProperties"]!.AsArray());
    }

    static JsonNode NewMeta(JsonNode g, JsonNode old, VrmInfo info)
    {
        static string Or(string text, string other) => string.IsNullOrWhiteSpace(text) ? other : text;
        // The same terms as the 0.x file, in 1.0's words. "Allow" becomes personal profit, as in
        // UniVRM's own conversion, because 0.x never said anything about companies.
        var meta = J(new
        {
            name = Or(info.Title, "Avatar"), version = info.Version, authors = new[] { Or(info.Author, "Unknown") },
            licenseUrl = "https://vrm.dev/licenses/1.0/", thumbnailImage = Rig.Index(g["textures"]![Rig.Index(old["texture"])]!["source"]),
            avatarPermission = "onlySeparatelyLicensedPerson", commercialUsage = "personalProfit", creditNotation = "required", modification = "prohibited",
            allowExcessivelyViolentUsage = false, allowExcessivelySexualUsage = false, allowPoliticalOrReligiousUsage = false,
            allowAntisocialOrHateUsage = false, allowRedistribution = false
        });
        if (info.Contact != "") meta["contactInformation"] = info.Contact;
        return meta;
    }

    // Only the thumb is counted differently: 1.0 starts at the bone inside the palm.
    static string NewBone(string name) =>
        name.EndsWith("ThumbProximal", StringComparison.Ordinal) ? name.Replace("Proximal", "Metacarpal") :
        name.EndsWith("ThumbIntermediate", StringComparison.Ordinal) ? name.Replace("Intermediate", "Proximal") : name;

    static JsonNode NewLook(JsonNode old)
    {
        JsonNode Range(string name) => J(new { inputMaxValue = old[name]!["xRange"]!.GetValue<float>(), outputScale = old[name]!["yRange"]!.GetValue<float>() });
        var eyes = old["firstPersonBoneOffset"]!;
        return new JsonObject
        {
            ["type"] = "bone",
            ["offsetFromHeadBone"] = J(new[] { 0, eyes["y"]!.GetValue<float>(), 0 }),
            ["rangeMapHorizontalInner"] = Range("lookAtHorizontalInner"), ["rangeMapHorizontalOuter"] = Range("lookAtHorizontalOuter"),
            ["rangeMapVerticalDown"] = Range("lookAtVerticalDown"), ["rangeMapVerticalUp"] = Range("lookAtVerticalUp")
        };
    }

    // From how far the lids are shut a blink on top would push them through the cheek. A smile reads
    // about .6, because its lids meet higher up than a blink's; the other moods read .2 or less. A
    // half-shut look stays below this: holding back its blink would leave the eyes always open.
    const float LidsMostlyShut = .55f;

    static JsonNode NewExpressions(JsonArray clips, Func<int, int> nodeOfMesh, Func<IEnumerable<(int, float)>, float> shut)
    {
        JsonObject preset = [], custom = [];
        foreach (var clip in clips)
        {
            string name = clip!["name"]!.ToString();
            var binds = clip["binds"]!.AsArray().Select(b => (Mesh: Rig.Index(b!["mesh"]), Shape: Rig.Index(b["index"]), Weight: Rig.Index(b["weight"]) / 100f)).ToList();
            var made = new JsonObject
            {
                ["isBinary"] = false
            };
            // 1.0 allows no empty lists anywhere: a list with nothing in it is left out.
            if (binds.Count > 0) made["morphTargetBinds"] = J(binds.Select(b => new { node = nodeOfMesh(b.Mesh), index = b.Shape, weight = b.Weight }));
            bool standard = newNames.TryGetValue(name, out string? now);
            // Fades the blink out as the mood fades in, so that together they shut the eyes just once.
            // The tracking shapes and the blinks themselves are what gets held back, so they stay out.
            if (!(name.StartsWith("Blink", StringComparison.Ordinal) && standard) && !FaceTracking.Names.Contains(name) && shut(binds.Select(b => (b.Shape, b.Weight))) >= LidsMostlyShut)
                made["overrideBlink"] = "blend";
            if (standard) { preset[now!] = made; continue; }
            // A person may have called their own expression by one of the new standard names.
            if (newNames.Values.Contains(name, StringComparer.OrdinalIgnoreCase)) name += "_own";
            while (custom.ContainsKey(name)) name += "_";
            custom[name] = made;
        }
        return new JsonObject { ["preset"] = preset, ["custom"] = custom };
    }

    // How far a mix of shapes shuts the eyes: 0 is open, 1 is as shut as a blink. The eye that is
    // more shut counts. Measured now, while the shapes are at hand, for any character's face.
    static Func<IEnumerable<(int Shape, float Weight)>, float> LidsShut(Rig rig)
    {
        var faces = rig.Parts.Where(p => p.Morphs.Length > 0).Select(p => (Part: p, p.Morphs)).ToList();
        var eyes = new[] { "EYE_Close_L", "EYE_Close_R" }.Select(n => Array.IndexOf(rig.Expressions, n)).Where(i => i >= 0).ToArray();
        return mix =>
        {
            var used = mix.ToList();
            float most = 0;
            foreach (int eye in eyes)
            {
                float along = 0, whole = 0;
                foreach (var (_, morphs) in faces)
                    for (int v = 0; v < morphs[eye].Length; v++)
                    {
                        V close = morphs[eye][v];
                        if (close == V.Zero) continue;
                        whole += close.LengthSquared();
                        foreach (var (shape, weight) in used) if (shape < morphs.Length) along += weight * V.Dot(morphs[shape][v], close);
                    }
                if (whole > 0) most = MathF.Max(most, along / whole);
            }
            return most;
        };
    }

    static JsonNode NewSprings(JsonArray nodes, JsonNode old)
    {
        var colliders = new JsonArray(); var groups = new JsonArray(); var springs = new JsonArray();
        foreach (var group in old["colliderGroups"]!.AsArray())
        {
            int node = Rig.Index(group!["node"]);
            var mine = new List<int>();
            foreach (var c in group["colliders"]!.AsArray())
            {
                mine.Add(colliders.Count);
                var at = c!["offset"]!;
                // 0.x keeps these with x mirrored. 1.0 keeps them as the bone has them.
                colliders.Add(J(new { node, shape = new { sphere = new { offset = new[] { -at["x"]!.GetValue<float>(), at["y"]!.GetValue<float>(), at["z"]!.GetValue<float>() }, radius = c["radius"]!.GetValue<float>() } } }));
            }
            groups.Add(J(new { name = nodes[node]!["name"]!.ToString(), colliders = mine }));
        }
        // 0.x names the first bone and follows its children. 1.0 wants every joint, and turns a joint
        // only when another comes after it, so each chain gets a small extra tip, as 0.x imagines one.
        var taken = new HashSet<int>();
        foreach (var chain in old["boneGroups"]!.AsArray())
        {
            foreach (var first in chain!["bones"]!.AsArray()) Follow(Rig.Index(first), []);

            void Follow(int node, List<int> joints)
            {
                if (!taken.Add(node)) { Finish(joints); return; }
                joints.Add(node);
                // Objects hung on a chain ride along; only bones swing.
                var next = nodes[node]!["children"]?.AsArray().Select(c => Rig.Index(c)).Where(c => nodes[c]!["mesh"] == null).ToArray() ?? [];
                if (next.Length == 0) { joints.Add(Tip(node)); Finish(joints); return; }
                Follow(next[0], joints);
                foreach (int other in next.Skip(1)) Follow(other, []);
            }
            void Finish(List<int> joints)
            {
                if (joints.Count < 2) return;
                var spring = J(new
                {
                    name = chain["comment"]!.ToString(),
                    joints = joints.Select(n => new
                    {
                        node = n, hitRadius = chain["hitRadius"]!.GetValue<float>(), stiffness = chain["stiffiness"]!.GetValue<float>(),
                        gravityPower = chain["gravityPower"]!.GetValue<float>(), gravityDir = new[] { 0, -1, 0 }, dragForce = chain["dragForce"]!.GetValue<float>()
                    })
                });
                if (chain["colliderGroups"] is JsonArray { Count: > 0 } touching) spring["colliderGroups"] = J(touching.Select(c => Rig.Index(c)));
                springs.Add(spring);
            }
        }
        var made = new JsonObject { ["specVersion"] = "1.0" };
        foreach (var (name, list) in new[] { ("colliders", colliders), ("colliderGroups", groups), ("springs", springs) })
            if (list.Count > 0) made[name] = list;
        return made;

        int Tip(int node)
        {
            var v = Rig.ArrayOf(nodes[node]!["translation"]!);
            V along = new(v[0], v[1], v[2]);
            along = along.LengthSquared() > 1e-12f ? V.Normalize(along) * .07f : new(0, -.07f, 0);
            (nodes[node]!["children"] ??= new JsonArray()).AsArray().Add(nodes.Count);
            nodes.Add(J(new { name = nodes[node]!["name"] + "_end", translation = XYZ(along) }));
            return nodes.Count - 1;
        }
    }

    // The same shading, in 1.0's terms: colours are kept as light, widths in metres, and the step from
    // shade to light is measured from its middle.
    static void NewMaterials(JsonArray materials, JsonArray old)
    {
        static float[] Light(JsonNode color) => [.. Rig.ArrayOf(color).Take(3).Select(v => v <= .04045f ? v / 12.92f : MathF.Pow((v + .055f) / 1.055f, 2.4f))];
        static JsonNode Picture(JsonNode index) => J(new { index = Rig.Index(index) });
        int clear = old.Count(m => m!["renderQueue"]!.GetValue<int>() >= 3000), seen = 0;
        for (int i = 0; i < materials.Count; i++)
        {
            var (m, was) = (materials[i]!, old[i]!);
            JsonNode numbers = was["floatProperties"]!, colors = was["vectorProperties"]!, pictures = was["textureProperties"]!;
            float Number(string name) => numbers[name]!.GetValue<float>();
            float shift = Number("_ShadeShift"), toony = float.Lerp(Number("_ShadeToony"), 1, .5f + .5f * shift);
            bool blend = Number("_BlendMode") == 2;
            var made = J(new
            {
                specVersion = "1.0", transparentWithZWrite = false,
                // 1.0 sorts see-through materials by at most ten steps, the last one on top.
                renderQueueOffsetNumber = blend ? Math.Max(-9, ++seen - clear) : 0,
                shadeColorFactor = Light(colors["_ShadeColor"]!), shadingShiftFactor = -shift - (1 - toony), shadingToonyFactor = toony,
                giEqualizationFactor = 1 - Number("_IndirectLightIntensity"),
                matcapFactor = new[] { 1, 1, 1 }, rimLightingMixFactor = Number("_RimLightingMix"),
                parametricRimColorFactor = Light(colors["_RimColor"]!), parametricRimFresnelPowerFactor = Number("_RimFresnelPower"), parametricRimLiftFactor = Number("_RimLift"),
                outlineWidthMode = Number("_OutlineWidthMode") == 1 ? "worldCoordinates" : "none", outlineWidthFactor = .01f * Number("_OutlineWidth"),
                outlineColorFactor = Light(colors["_OutlineColor"]!), outlineLightingMixFactor = Number("_OutlineLightingMix")
            });
            if (pictures["_ShadeTexture"] is { } shade) made["shadeMultiplyTexture"] = Picture(shade);
            if (pictures["_SphereAdd"] is { } shine) made["matcapTexture"] = Picture(shine);
            if (pictures["_OutlineWidthTexture"] is { } width) made["outlineWidthMultiplyTexture"] = Picture(width);
            var tint = m["pbrMetallicRoughness"]!["baseColorFactor"]!;
            tint[3] = Rig.ArrayOf(colors["_Color"])[3];
            m["emissiveFactor"] = J(Light(colors["_EmissionColor"]!));
            if (pictures["_EmissionMap"] is { } glow) m["emissiveTexture"] = Picture(glow);
            m["extensions"]!["VRMC_materials_mtoon"] = made;
        }
    }
}
