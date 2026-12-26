namespace Studio;

public sealed partial class Rig
{
    internal (int Skin, int Mouth)[] LipPairs = [];

    internal void JoinMouthLining()
    {
        if (LipPairs.Length == 0) return;
        var skin = Parts.Single(p => p.Name == "face_skin");
        var mouth = Parts.Single(p => p.Name == "face_mouth");
        foreach (var (i, j) in LipPairs)
        {
            mouth.Original[j] = mouth.Vertices[j] = skin.Vertices[i];
            for (int m = 0; m < mouth.Morphs.Length; m++)
                mouth.Morphs[m][j] = skin.Morphs[m][i];
        }
        LipPairs = [];
    }

    // Keep only the face surfaces. Replaying from unstyled originals
    // avoids accumulated drift and rebuilding every garment on each drag.
    sealed class FaceSource(Surface part)
    {
        readonly V[] points = part.Original.ToArray();
        readonly V[] normals = part.OriginalNormals.ToArray();
        readonly V[][] shapes = part.Morphs.Select(s => s.ToArray()).ToArray();

        public void Restore()
        {
            points.CopyTo(part.Original, 0);
            normals.CopyTo(part.OriginalNormals, 0);
            part.Restore();
            for (int i = 0; i < shapes.Length; i++)
                shapes[i].CopyTo(part.Morphs[i], 0);
        }
    }
    FaceSource[]? neutralFace;

    internal void ShapeDesignFace(FaceSpec face)
    {
        if (!Procedural) throw new InvalidOperationException("Select a recipe character first.");
        // A head of its own has none of the shared face's points for these settings to move.
        if (OwnTracking != null) return;
        ForgetOwnExpressions();
        neutralFace ??= Parts.Where(p => p.MaterialGroup == "Face" && p.Name is not ("face_eye_iris" or "face_eye_highlight"))
            .Select(p => new FaceSource(p)).ToArray();
        foreach (var source in neutralFace) source.Restore();
        FaceSculpt.Apply(this, face);
        EyeShape.Apply(this, face);
        BrowShape.Apply(this, face);
    }
}
