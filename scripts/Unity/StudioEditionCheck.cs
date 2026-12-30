// Copy this file into Assets/Editor in a Unity project with the exported
// anime kit and the four Studio edition GLBs. See Docs/ImportTests.md.
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class StudioEditionCheck
{
    [MenuItem("Tools/aRigStudio/Check Studio editions")]
    public static void Run()
    {
        foreach (string name in new[] { "Vesper", "Celeste", "Lyra", "Nyx" })
            Check(name);
    }

    static void Check(string name)
    {
        string path = "Assets/" + name + "-unity";
        void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(name + " — " + reason);
        }

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path + " (anime).prefab");
        Require(prefab, "Set up the anime look first, then retry.");
        var clip = AssetDatabase.LoadAllAssetsAtPath(path + ".glb").OfType<AnimationClip>()
            .FirstOrDefault(c => c.name == "Face study");
        Require(clip && Mathf.Abs(clip.length - 5) < .05f, "Expected a five-second Face study.");

        var actor = UnityEngine.Object.Instantiate(prefab);
        var mesh = new Mesh();
        try
        {
            var skin = actor.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Require(skin.Length >= 2, "Check the skin and face meshes.");
            var face = skin.FirstOrDefault(s => s.sharedMesh.blendShapeCount == 56);
            Require(face, "Expected 56 facial blend shapes.");
            var bones = actor.GetComponentsInChildren<Transform>(true);
            var head = bones.FirstOrDefault(t => t.name == "Head");
            Require(head && bones.Any(t => t.name == "LeftHand"), "Check Unity bone names.");
            var materials = skin.SelectMany(s => s.sharedMaterials).ToArray();
            Require(materials.Length > 0 && materials.All(m => m && m.shader && m.shader.name == "aRigStudio/Anime"),
                "Check the anime material assignments.");

            clip.SampleAnimation(actor, 0);
            Quaternion rest = head.localRotation;
            face.BakeMesh(mesh);
            var before = mesh.vertices;
            // Hold the skeleton at rest when baking so a head turn alone
            // cannot make a broken expression pass the movement check.
            var local = bones.Select(t => (t.localPosition, t.localRotation, t.localScale)).ToArray();
            float turn = 0, weight = 0, displacement = 0;
            foreach (int frame in new[] { 30, 36, 69 })
            {
                clip.SampleAnimation(actor, frame / 24f);
                turn = Mathf.Max(turn, Quaternion.Angle(rest, head.localRotation));
                for (int i = 0; i < face.sharedMesh.blendShapeCount; ++i)
                {
                    float maximum = face.sharedMesh.GetBlendShapeFrameWeight(i, 0);
                    if (maximum > 0) weight = Mathf.Max(weight, face.GetBlendShapeWeight(i) / maximum);
                }
                for (int i = 0; i < bones.Length; ++i)
                {
                    bones[i].localPosition = local[i].localPosition;
                    bones[i].localRotation = local[i].localRotation;
                    bones[i].localScale = local[i].localScale;
                }
                face.BakeMesh(mesh);
                var after = mesh.vertices;
                for (int i = 0; i < before.Length; ++i)
                    displacement = Mathf.Max(displacement, Vector3.Distance(before[i], after[i]));
            }
            Debug.Log($"Studio check {name} | {materials.Length} materials | head {turn:F2} degrees | peak blend {weight:F2} | displacement {displacement:F5}");
            Require(turn > 1 && weight > .8f && displacement > .0001f, "Animation did not drive the rig and face.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(mesh);
            UnityEngine.Object.DestroyImmediate(actor);
        }
    }
}
