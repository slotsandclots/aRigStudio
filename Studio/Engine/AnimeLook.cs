using System.Reflection;

namespace Studio;

// Carries the editor's anime shading into exported files. A game engine lights a glTF character
// like any other object, so the Unreal and Unity exports also store what the editor's shader
// needs: one row of settings per part ("the look table"), which row each point of the mesh uses
// (a second set of texture coordinates), and the scene's light. The kit for each engine
// (GameKits/) reads those and applies a copy of the shader in AnimeShader.cs.
// Programs that know nothing about it ignore the extra data and show the character as before.
public sealed class AnimeLook
{
    // Texels in one row of the table; the first ten are used. A power of two, for old hardware.
    public const int Columns = 16;
    public const int Version = 1;

    readonly List<byte[]> rows = [];
    readonly List<string> names = [];

    // The row for a part, added the first time it is asked for. Parts that look alike share one.
    public int Row(Surface part) => Row(part.Name, Encode(part));

    int Row(string name, byte[] row)
    {
        int at = rows.FindIndex(r => r.AsSpan().SequenceEqual(row));
        if (at >= 0) return at;
        rows.Add(row); names.Add(name);
        return rows.Count - 1;
    }

    // Ten RGBA values, read back by ARigDecode in GameKits/Shared/aRigAnime.hlsl.
    public static byte[] Encode(Surface part)
    {
        var row = Encode(AnimeShader.Prepare(part));
        // The editor draws the threads of nets and lace crisper than their picture (Picture.cs).
        if (part.Alpha != "OPAQUE" && (part.Name.Contains("fishnet", StringComparison.OrdinalIgnoreCase) || part.Name.Contains("lace", StringComparison.OrdinalIgnoreCase)))
            row[9 * 4 + 2] = 255;
        return row;
    }

    public static byte[] Encode(in AnimeShader.PreparedMaterial m)
    {
        var row = new byte[Columns * 4];
        static byte B(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255), 0, 255);
        void Set(int column, float r, float g, float b, float a)
        {
            row[column * 4] = B(r); row[column * 4 + 1] = B(g); row[column * 4 + 2] = B(b); row[column * 4 + 3] = B(a);
        }
        void Tone(int column, V c, float a) => Set(column, c.X, c.Y, c.Z, a);
        Set(0, m.Roughness, m.Specular / 2, m.Metallic, m.Rim / 1.5f);
        Tone(1, m.RimColor, 0);
        row[7] = (byte)((int)MathF.Round(m.ShadowShift * 250) + 128);
        Tone(2, m.ShadowTint, m.HasExplicitShadowTint ? 1 : 0);
        Set(3, m.HairRing / 1.5f, m.Emissive / 3, m.Clearcoat, m.ClearcoatRoughness);
        Tone(4, m.HairRingColor, m.Sheen);
        Tone(5, m.HairRingSecondary, m.HasSecondaryRing ? 1 : 0);
        Tone(6, m.SheenColor, m.Iridescence);
        Tone(7, m.SssColor, m.Sss);
        Set(8, m.Anisotropy, m.IsSkin ? 1 : 0, m.RenderLayer == 1 ? 1 : 0, m.ReceiveShadow ? 1 : 0);
        Set(9, m.RenderLayer == 2 ? m.OverHairAlpha : 0, m.Outline ? 1 : 0, 0, 0);
        return row;
    }

    // Marks a material as one the kits should shade. row is used where a mesh has no rows of its own.
    public static void Mark(JsonNode material, int row) =>
        (material["extras"] ??= new JsonObject())["animeLook"] = new JsonObject { ["row"] = row };

    // Adds the table and the light to the file.
    public void Write(JsonNode g, RenderSettings? render)
    {
        if (rows.Count == 0) return;
        var rs = render ?? new RenderSettings();
        var light = AnimeShader.GetLight(rs.Light, rs.LightAzimuth);
        static JsonArray Three(V v) => new(v.X, v.Y, v.Z);
        (g["asset"]!["extras"] ??= new JsonObject())["animeLook"] = new JsonObject
        {
            ["version"] = Version,
            // The plain look has no anime shading to carry over, so it exports as the anime one.
            ["look"] = rs.Look == RenderLook.Soft ? "soft" : "anime",
            ["columns"] = Columns,
            ["parts"] = new JsonArray([.. names.Select(n => (JsonNode)n)]),
            ["rows"] = new JsonArray([.. rows.Select(r => (JsonNode)Convert.ToHexString(r))]),
            // Directions are seen from the camera: x right, y up, z towards the viewer.
            ["light"] = new JsonObject
            {
                ["keyDir"] = Three(light.KeyDir), ["keyColor"] = Three(light.KeyColor), ["rimDir"] = Three(light.RimDir), ["rimColor"] = Three(light.RimColor),
                ["rimStrength"] = light.RimStrength, ["ambient"] = Three(light.Ambient), ["shadowDepth"] = light.ShadowDepth,
                ["skyColor"] = Three(light.SkyColor), ["bounceColor"] = Three(light.BounceColor)
            },
            ["hairSheen"] = rs.HairSheen, ["sss"] = rs.Sss, ["bounce"] = rs.BounceStrength, ["environment"] = rs.EnvironmentIntensity,
            ["outline"] = new JsonObject { ["on"] = rs.Outlines, ["width"] = Math.Clamp(rs.OutlineWidth, .2f, 4), ["color"] = Three(AnimeShader.UnpackRgb(rs.OutlineColor)) }
        };
    }

    // The built-in characters keep the mesh and materials they came with, so their rows are added
    // to the finished file. Call Attach before materials are merged and MarkAll after.
    public void Attach(JsonNode g, MemoryStream bin, Rig rig, int builtInMeshes)
    {
        var accessors = g["accessors"]!.AsArray();
        var views = g["bufferViews"]!.AsArray();
        for (int m = 0; m < builtInMeshes; m++)
            foreach (var part in g["meshes"]![m]!["primitives"]!.AsArray())
            {
                if (part!["material"] is not { } id) continue;
                int row = RowOf(g["materials"]![Rig.Index(id)]!["name"]!.ToString(), rig);
                var where = new Vector2[Rig.Index(accessors[Rig.Index(part["attributes"]!["POSITION"])]!["count"])];
                Array.Fill(where, new(row, 0));
                bin.Position = bin.Length;
                while ((bin.Length & 3) != 0) bin.WriteByte(0);
                var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(where.AsSpan());
                part["attributes"]!["TEXCOORD_1"] = accessors.Count;
                accessors.Add(new JsonObject { ["bufferView"] = views.Count, ["type"] = "VEC2", ["componentType"] = 5126, ["count"] = where.Length });
                views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = (int)bin.Length, ["byteLength"] = bytes.Length, ["target"] = 34962 });
                bin.Write(bytes);
            }
    }

    int RowOf(string name, Rig rig) =>
        rig.Parts.Find(p => p.Name == name) is { } part ? Row(part) : Row(name, Encode(AnimeShader.PrepareProp(name)));

    // Objects the user added have no rows on their mesh; the row on their material serves them.
    public void MarkAll(JsonNode g, Rig rig)
    {
        foreach (var m in g["materials"]!.AsArray())
            if (m!["extras"]?["animeLook"] == null)
                Mark(m, RowOf(m["extras"]?["merged"]?[0]?.ToString() ?? m["name"]?.ToString() ?? "", rig));
    }

    // The folder written next to an Unreal or Unity export. It holds that engine's kit.
    public static string KitFolder(ExportProfile profile) => "aRigStudio anime look (" + profile.Label + ")";

    // Writes the engine's kit beside an exported file and returns its folder, or null if this
    // export has none.
    public static string? WriteKit(string exported, ExportProfile profile, Rig rig, Func<string, string>? outputPath = null)
    {
        if (!profile.MergeMaterials || rig.Parts.Count == 0) return null;
        string beside = Path.GetDirectoryName(Path.GetFullPath(exported))!;
        string folder = (profile == ExportProfiles.Unity ? UnityKitNear(beside) : null) ?? Path.Combine(beside, KitFolder(profile));
        foreach (var (name, bytes) in KitFiles(profile))
        {
            string path = Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar));
            if (outputPath != null) path = outputPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path))
            {
                if (File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) continue;
                // An older kit, or one someone changed: put the current one in, and keep every one of theirs.
                string kept = path + ".bak";
                for (int n = 2; File.Exists(kept); n++) kept = path + ".bak" + n;
                File.Move(path, kept);
            }
            File.WriteAllBytes(path, bytes);
        }
        return folder;
    }

    // Writes the kit and says so in a sentence, or says why it could not. By then the character is
    // already saved, so a kit file that is locked or read-only must not look like a failed export.
    public static string WriteKitAndTell(string exported, ExportProfile profile, Rig rig, Func<string, string>? outputPath = null)
    {
        try
        {
            return WriteKit(exported, profile, rig, outputPath) is not { } kit ? ""
                : " The folder \"" + Path.GetRelativePath(Path.GetDirectoryName(Path.GetFullPath(exported))!, kit) + "\" brings the anime shading into the engine.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return " The character is saved, but the anime shading kit could not be written: " + e.Message;
        }
    }

    // A Unity project can hold only one copy of the kit's script. If this export lands in a project
    // that has one, that copy is brought up to date instead of adding a second.
    static string? UnityKitNear(string folder)
    {
        for (var at = new DirectoryInfo(folder); at?.Parent != null; at = at.Parent)
            if (at.Name.Equals("Assets", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(at.Parent.FullName, "ProjectSettings")))
            {
                string? script = Directory.EnumerateFiles(at.FullName, "aRigAnimeSetup.cs", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint })
                    .Order(StringComparer.Ordinal).FirstOrDefault();
                if (script == null) return null;
                string editor = Path.GetDirectoryName(script)!, kit = Path.GetDirectoryName(editor)!;
                if (Path.GetFileName(editor) == "Editor" && File.Exists(Path.Combine(kit, "aRigAnime.shader")) && File.Exists(Path.Combine(kit, "aRigAnime.hlsl")) &&
                    !kit.Equals(at.FullName, StringComparison.OrdinalIgnoreCase)) return kit;
                // Its files were moved apart, so there is no folder that is only ours to write to.
                throw new IOException("this Unity project already has parts of the kit in \"" + Path.GetRelativePath(at.Parent.FullName, script) + "\". Delete those and export again for the current ones.");
            }
        return null;
    }

    public static IEnumerable<(string Name, byte[] Bytes)> KitFiles(ExportProfile profile)
    {
        var from = Assembly.GetExecutingAssembly();
        string own = "GameKits/" + (profile == ExportProfiles.Unreal ? "Unreal" : "Unity") + "/", shared = "GameKits/Shared/";
        foreach (string resource in from.GetManifestResourceNames().Order(StringComparer.Ordinal))
        {
            string path = resource.Replace('\\', '/');
            if (!path.StartsWith(own, StringComparison.Ordinal) && !path.StartsWith(shared, StringComparison.Ordinal)) continue;
            using var stream = from.GetManifestResourceStream(resource)!;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            yield return (path[(path.StartsWith(own, StringComparison.Ordinal) ? own : shared).Length..], copy.ToArray());
        }
    }
}
