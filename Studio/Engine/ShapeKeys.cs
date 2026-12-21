using System.Text.Json.Serialization;

namespace Studio;

public partial class Prop
{
    // Custom authored Shape Keys (Morph Targets): named per-vertex delta arrays persisted in .arig
    // and exported as native glTF 2.0 morph targets into Blender, Unity, and Unreal!
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, V[]>? ShapeKeys { get; set; }

    // Active shape key currently being sculpted or vertex-edited (null = editing Basis mesh).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ActiveShapeKey { get; set; }

    public static string ShapeKeyParam(string propId, string keyName) => $"m/{propId}/{keyName}";

    public string[] ShapeKeyNames() =>
        ShapeKeys == null ? [] : ShapeKeys.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();

    public V[] AddShapeKey(string name)
    {
        string clean = name.Trim();
        if (string.IsNullOrWhiteSpace(clean))
            throw new InvalidOperationException("Enter a name for the shape key (e.g. Smile, Blink, Curvy).");
        ShapeKeys ??= new Dictionary<string, V[]>(StringComparer.Ordinal);
        if (!ShapeKeys.TryGetValue(clean, out var arr) || arr.Length != Points.Count)
        {
            arr = new V[Points.Count];
            ShapeKeys[clean] = arr;
        }
        return arr;
    }

    public bool RemoveShapeKey(string name)
    {
        if (ShapeKeys == null) return false;
        bool removed = ShapeKeys.Remove(name);
        if (ActiveShapeKey == name) ActiveShapeKey = null;
        if (ShapeKeys.Count == 0) ShapeKeys = null;
        return removed;
    }

    public void ResetShapeKey(string name)
    {
        if (ShapeKeys != null && ShapeKeys.TryGetValue(name, out var arr))
            Array.Clear(arr);
    }

    // Applies a delta either to the currently active Shape Key (preserving Basis!) or directly to Basis Points.
    public void ApplyVertexDelta(int index, V delta)
    {
        if (index < 0 || index >= Points.Count) return;
        if (!string.IsNullOrEmpty(ActiveShapeKey))
        {
            var keyArr = AddShapeKey(ActiveShapeKey);
            keyArr[index] += delta;
        }
        else
        {
            Points[index] += delta;
        }
    }

    // Evaluates Basis + weighted sum of all Shape Keys from Scene.Values["m/<propId>/<key>"]!
    // When ActiveShapeKey is set during Sculpt/Edit preview, forces that key to weight 1.0 so edits are visible immediately.
    public V[] EvaluateShapeKeys(Scene scene, bool includeActivePreview = false)
    {
        var result = Points.ToArray();
        if (ShapeKeys == null || ShapeKeys.Count == 0) return result;
        foreach (var (name, deltas) in ShapeKeys)
        {
            if (deltas.Length != result.Length) continue;
            float w = includeActivePreview && string.Equals(ActiveShapeKey, name, StringComparison.Ordinal)
                ? 1f
                : scene.Get(ShapeKeyParam(Id, name), 0f);
            if (MathF.Abs(w) < 1e-5f) continue;
            for (int i = 0; i < result.Length; i++)
                result[i] += deltas[i] * w;
        }
        return result;
    }

    // Drops any optional per-vertex / per-face arrays whose length no longer matches the mesh,
    // guaranteeing no prop is ever left in a half-valid state after any edit or file load.
    internal void SanitizeAfterTopologyChange()
    {
        if (Mask != null && Mask.Length != Points.Count)
            Mask = null;

        if (ShapeKeys != null)
        {
            foreach (string k in ShapeKeys.Keys.ToArray())
                if (ShapeKeys[k] == null || ShapeKeys[k].Length != Points.Count)
                    ShapeKeys.Remove(k);
            if (ShapeKeys.Count == 0)
            {
                ShapeKeys = null;
                ActiveShapeKey = null;
            }
            else if (ActiveShapeKey != null && !ShapeKeys.ContainsKey(ActiveShapeKey))
            {
                ActiveShapeKey = null;
            }
        }
        else
        {
            ActiveShapeKey = null;
        }

        if (FaceUvs != null)
        {
            bool valid = FaceUvs.Count == Faces.Count;
            if (valid)
            {
                for (int i = 0; i < Faces.Count; i++)
                    if (FaceUvs[i] == null || FaceUvs[i].Length != Faces[i].Length) { valid = false; break; }
            }
            if (!valid) ClearPaintTexture();
        }
    }

    internal void SyncShapeKeysAfterTopologyChange() => SanitizeAfterTopologyChange();
}
