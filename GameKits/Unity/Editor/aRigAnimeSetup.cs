// Gives characters exported from aRigStudio the editor's anime shading.
//
// When a GLB made with "For Unity" is imported, this reads the shading data inside it, makes the
// materials in a folder beside it, and makes a prefab named "... (anime)" that uses them. The
// imported model itself is left as it is.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace aRigStudio.UnityKit
{
    public sealed class ARigAnimeSetup : AssetPostprocessor
    {
        const string Menu = "Assets/aRigStudio/";
        const string ShaderName = "aRigStudio/Anime";

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            foreach (string path in imported)
            {
                if (!path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)) continue;
                var file = Glb.Open(path, out _);
                if (file == null) continue;
                // Unity may still be busy with the shader or the model, so wait until it is done.
                EditorApplication.delayCall += () => Try(path, file, false);
            }
        }

        [MenuItem(Menu + "Set up the anime look")]
        static void SetUpSelected() => EachSelected(false);

        [MenuItem(Menu + "Reset the anime look to the exported file")]
        static void ResetSelected() => EachSelected(true);

        [MenuItem(Menu + "Set up the anime look", true)]
        [MenuItem(Menu + "Reset the anime look to the exported file", true)]
        static bool AnySelected() => SelectedFiles().Any();

        static IEnumerable<string> SelectedFiles() =>
            Selection.assetGUIDs.Select(AssetDatabase.GUIDToAssetPath).Where(p => p.EndsWith(".glb", StringComparison.OrdinalIgnoreCase));

        static void EachSelected(bool reset)
        {
            foreach (string path in SelectedFiles().ToArray())
            {
                var file = Glb.Open(path, out string problem);
                if (file == null) Debug.LogWarning("aRigStudio: " + path + ": " + problem);
                else Try(path, file, reset);
            }
        }

        static void Try(string path, Glb file, bool reset)
        {
            try { SetUp(path, file, reset); }
            catch (Exception e) { Debug.LogError("aRigStudio: could not set up the anime look for " + path + ". " + e); }
        }

        static void SetUp(string path, Glb file, bool reset)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (model == null)
            {
                Debug.LogWarning("aRigStudio: Unity could not open " + path + ". Install the glTFast package (com.unity.cloud.gltfast), then right-click the file and choose Reimport.");
                return;
            }
            var shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                Debug.LogWarning("aRigStudio: the shader \"" + ShaderName + "\" is missing. Put the whole \"aRigStudio anime look\" folder in your project, then right-click " + path + " and choose aRigStudio > Set up the anime look.");
                return;
            }

            string parent = Path.GetDirectoryName(path).Replace('\\', '/'), name = Path.GetFileNameWithoutExtension(path);
            string folder = parent + "/" + name + " anime look";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(parent, name + " anime look");
            var table = SaveTable(folder + "/Look table.asset", file.Look);

            var made = new Dictionary<string, Material>();
            var before = model.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().ToArray();
            foreach (var data in file.Materials)
            {
                if (data.extras == null || data.extras.animeLook == null || data.extras.animeLook.row < 0 || string.IsNullOrEmpty(data.name)) continue;
                var original = before.FirstOrDefault(m => m.name == data.name);
                if (original == null) continue;
                string at = folder + "/" + Safe(data.name) + ".mat";
                var material = AssetDatabase.LoadAssetAtPath<Material>(at);
                bool fresh = material == null;
                if (fresh) material = new Material(shader) { name = data.name };
                material.shader = shader;
                FromFile(material, data, original, table, file.RowsOnMesh(data));
                // Settings you changed yourself survive a new export, until you ask for a reset.
                if (fresh || reset) Settings(material, file.Look);
                if (fresh) AssetDatabase.CreateAsset(material, at);
                else EditorUtility.SetDirty(material);
                made[data.name] = material;
            }
            if (made.Count == 0)
            {
                Debug.LogWarning("aRigStudio: none of the materials in " + path + " were found on the imported model, so nothing was changed.");
                return;
            }

            string prefab = parent + "/" + name + " (anime).prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(prefab) == null)
            {
                var copy = (GameObject)PrefabUtility.InstantiatePrefab(model);
                try { Dress(copy, made); PrefabUtility.SaveAsPrefabAsset(copy, prefab); }
                finally { UnityEngine.Object.DestroyImmediate(copy); }
            }
            else
            {
                var open = PrefabUtility.LoadPrefabContents(prefab);
                try { Dress(open, made); PrefabUtility.SaveAsPrefabAsset(open, prefab); }
                finally { PrefabUtility.UnloadPrefabContents(open); }
            }
            AssetDatabase.SaveAssets();
            Debug.Log("aRigStudio: \"" + name + " (anime)\" is ready next to " + path + ". Drag it into your scene.");
        }

        static void Dress(GameObject character, Dictionary<string, Material> made)
        {
            foreach (var part in character.GetComponentsInChildren<Renderer>(true))
                part.sharedMaterials = part.sharedMaterials.Select(m => m != null && made.TryGetValue(m.name, out var anime) ? anime : m).ToArray();
        }

        static string Safe(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '/' || c == '\\' ? '_' : c));

        // The numbers behind each part's look, one part per row. They are numbers, not colours, so
        // the texture is neither colour corrected, blended, shrunk nor compressed.
        static Texture2D SaveTable(string path, Look look)
        {
            var wanted = new Texture2D(look.columns, look.rows.Length, TextureFormat.RGBA32, false, true)
                { name = "Look table", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            wanted.SetPixelData(look.rows.SelectMany(Bytes).ToArray(), 0);
            wanted.Apply(false, false);
            var old = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (old == null) { AssetDatabase.CreateAsset(wanted, path); return wanted; }
            EditorUtility.CopySerialized(wanted, old);
            UnityEngine.Object.DestroyImmediate(wanted);
            EditorUtility.SetDirty(old);
            return old;
        }

        static IEnumerable<byte> Bytes(string hex)
        {
            for (int i = 0; i + 1 < hex.Length; i += 2) yield return Convert.ToByte(hex.Substring(i, 2), 16);
        }

        static void FromFile(Material m, MaterialData data, Material original, Texture2D table, bool rowsOnMesh)
        {
            Texture picture = null;
            foreach (string slot in new[] { "baseColorTexture", "_BaseColorTexture", "_BaseMap", "_MainTex" })
                if (picture == null && original.HasProperty(slot)) picture = original.GetTexture(slot);
            if (picture != null) m.SetTexture("_BaseMap", picture);
            var tint = data.pbrMetallicRoughness != null ? data.pbrMetallicRoughness.baseColorFactor : null;
            m.SetVector("_BaseFactor", tint != null && tint.Length == 4 ? new Vector4(tint[0], tint[1], tint[2], tint[3]) : Vector4.one);
            m.SetTexture("_LookTable", table);
            m.SetFloat("_Row", data.extras.animeLook.row);
            m.SetFloat("_HasRows", rowsOnMesh ? 1 : 0);

            bool blend = data.alphaMode == "BLEND", cutout = data.alphaMode == "MASK";
            m.SetFloat("_UseCutoff", cutout ? 1 : 0);
            m.SetFloat("_Opaque", blend ? 0 : 1);
            m.SetFloat("_Cutoff", data.alphaCutoff > 0 ? data.alphaCutoff : .5f);
            m.SetFloat("_Cull", (float)(data.doubleSided ? CullMode.Off : CullMode.Back));
            m.SetFloat("_SrcBlend", (float)(blend ? BlendMode.SrcAlpha : BlendMode.One));
            m.SetFloat("_DstBlend", (float)(blend ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
            m.SetFloat("_ZWrite", blend ? 0 : 1);
            bool hair = table.GetPixel(8, data.extras.animeLook.row).b > .5f;
            m.SetFloat("_StencilRef", hair ? 8 : 0);
            m.renderQueue = (int)(blend ? RenderQueue.Transparent : cutout ? RenderQueue.AlphaTest : RenderQueue.Geometry);
            m.SetOverrideTag("RenderType", blend ? "Transparent" : cutout ? "TransparentCutout" : "Opaque");
            // See-through parts have no outline and cast no shadow.
            m.SetShaderPassEnabled("ShadowCaster", !blend);
            m.SetShaderPassEnabled("DepthOnly", !blend);
            m.SetShaderPassEnabled("DepthNormalsOnly", !blend);
        }

        static void Settings(Material m, Look look)
        {
            void Three(string name, float[] v) { if (v != null && v.Length == 3) m.SetVector(name, new Vector4(v[0], v[1], v[2], 1)); }
            Three("_KeyDir", look.light.keyDir); Three("_KeyColor", look.light.keyColor);
            Three("_RimDir", look.light.rimDir); Three("_RimColor", look.light.rimColor);
            Three("_Ambient", look.light.ambient); Three("_SkyColor", look.light.skyColor); Three("_BounceColor", look.light.bounceColor);
            m.SetFloat("_RimStrength", look.light.rimStrength); m.SetFloat("_ShadowDepth", look.light.shadowDepth);
            m.SetFloat("_Soft", look.look == "soft" ? 1 : 0);
            m.SetFloat("_HairSheen", look.hairSheen); m.SetFloat("_SkinGlow", look.sss);
            m.SetFloat("_Bounce", look.bounce); m.SetFloat("_Reflections", look.environment);
            m.SetFloat("_InkOn", look.outline.on && m.GetFloat("_Opaque") > .5f ? 1 : 0); m.SetFloat("_InkWidth", look.outline.width);
            Three("_InkColor", look.outline.color);
            m.SetFloat("_InkMax", .006f); m.SetFloat("_FollowSceneLight", 1); m.SetFloat("_SceneLightColor", 0); m.SetFloat("_ReceiveShadows", 0);
            m.SetVector("_Brightness", Vector4.one);
        }

        // The parts of the file this needs, in the shape Unity's JSON reader wants them.
#pragma warning disable 649
        [Serializable] sealed class Root { public AssetData asset; public MaterialData[] materials; public MeshData[] meshes; }
        [Serializable] sealed class AssetData { public AssetExtras extras; }
        [Serializable] sealed class AssetExtras { public Look animeLook; }
        [Serializable] sealed class MeshData { public PartData[] primitives; }
        [Serializable] sealed class PartData { public int material = -1; public Attributes attributes; }
        [Serializable] sealed class Attributes { public int TEXCOORD_1; }
        [Serializable] sealed class MaterialData
        {
            public string name, alphaMode = "OPAQUE";
            public float alphaCutoff = .5f;
            public bool doubleSided;
            public Pbr pbrMetallicRoughness;
            public MaterialExtras extras;
        }
        [Serializable] sealed class Pbr { public float[] baseColorFactor; }
        [Serializable] sealed class MaterialExtras { public Mark animeLook; }
        [Serializable] sealed class Mark { public int row = -1; }
        [Serializable] sealed class Look
        {
            public int version, columns;
            public string look;
            public string[] rows;
            public LightData light;
            public float hairSheen, sss, bounce, environment;
            public Outline outline;
        }
        [Serializable] sealed class LightData { public float[] keyDir, keyColor, rimDir, rimColor, ambient, skyColor, bounceColor; public float rimStrength, shadowDepth; }
        [Serializable] sealed class Outline { public bool on; public float width; public float[] color; }
#pragma warning restore 649

        sealed class Glb
        {
            public Look Look;
            public MaterialData[] Materials;
            MeshData[] meshes;

            public static Glb Open(string path, out string problem)
            {
                problem = "this file does not carry the anime look. Export the character again with \"For Unity\".";
                string json;
                try
                {
                    using (var reader = new BinaryReader(File.OpenRead(path)))
                    {
                        if (reader.ReadUInt32() != 0x46546C67) return null;
                        reader.ReadUInt32(); reader.ReadUInt32();
                        int length = reader.ReadInt32();
                        if (reader.ReadUInt32() != 0x4E4F534A) return null;
                        json = Encoding.UTF8.GetString(reader.ReadBytes(length));
                    }
                }
                catch (IOException e) { problem = e.Message; return null; }
                if (!json.Contains("\"animeLook\"")) return null;
                var root = JsonUtility.FromJson<Root>(json);
                var look = root.asset != null && root.asset.extras != null ? root.asset.extras.animeLook : null;
                if (look == null || look.rows == null || look.rows.Length == 0) return null;
                if (look.version != 1)
                {
                    problem = "this file comes from a different version of aRigStudio than the kit in this project. Use the kit saved beside the file.";
                    Debug.LogWarning("aRigStudio: " + path + ": " + problem);
                    return null;
                }
                return new Glb { Look = look, Materials = root.materials ?? new MaterialData[0], meshes = root.meshes ?? new MeshData[0] };
            }

            // Objects you added to the character have no rows on their mesh, only on their material.
            public bool RowsOnMesh(MaterialData material)
            {
                int index = Array.IndexOf(Materials, material);
                var parts = meshes.SelectMany(m => m.primitives).Where(p => p.material == index).ToArray();
                // Number 0 is always another list, so 0 means the mesh has no rows.
                return parts.Length > 0 && parts.All(p => p.attributes.TEXCOORD_1 > 0);
            }
        }
    }
}
