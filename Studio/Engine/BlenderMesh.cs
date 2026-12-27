using System.Text.Json;

namespace Studio;

public enum CutKind { Subtract, Union, Intersect }

// Cutting, joining and simplifying meshes with the Blender the user installed (Blender/edit_mesh.py).
//
// Blender only works out the new shape. It says which old face every new face was part of, and
// everything else an object carries is put back here: old points keep their data and place exactly,
// new points on an old face take their share of that face, and points on the tool's faces take what
// is nearest on the target.
//
// A cut happens on what the scene shows: shape keys and the pose of a bound object count. New points
// are then taken back through their joints to where they belong in the unposed mesh, so a bound
// object can be cut in any pose and stays bound.
public static class BlenderMesh
{
    internal delegate (int Code, List<string> Lines) Runner(string[] settings);
    internal sealed record Shape(float[] Points, int[][] Faces);
    internal sealed record Job(string Operation, Shape Target, Shape? Tool = null, bool Closed = false, float Share = 1);
    // "From" is an old face for each new one: the target's faces first, then the tool's.
    internal sealed record Outcome(float[] Points, int[][] Faces, int[] From);
    static readonly JsonSerializerOptions Names = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    const int LargestPicture = 4096;

    static InvalidOperationException Problem(string why) => new(why);
    static Runner With(string blender, string? baseDir)
    {
        string script = BlenderBridge.Script("edit_mesh.py", baseDir);
        return settings => BlenderBridge.Run(blender, script, settings, TimeSpan.FromMinutes(3));
    }

    // Changes "target" in place using the shape of "tool". Both are read as they stand in the scene now.
    // The tool is not changed or removed.
    public static string Cut(Scene scene, Rig rig, Prop target, Prop tool, CutKind kind, string blender, string? baseDir = null) =>
        Cut(scene, rig, target, tool, kind, With(blender, baseDir));
    // The same work with the change held back until "Apply", for a window that is drawing meanwhile.
    public static (string Say, Action Apply) PlanCut(Scene scene, Rig rig, Prop target, Prop tool, CutKind kind, string blender, string? baseDir = null) =>
        PlanCut(scene, rig, target, tool, kind, With(blender, baseDir));
    public static (string Say, Action Apply) PlanSimplify(Prop target, float share, string blender, string? baseDir = null) => PlanSimplify(target, share, With(blender, baseDir));
    static string Do((string Say, Action Apply) plan) { plan.Apply(); return plan.Say; }
    internal static string Cut(Scene scene, Rig rig, Prop target, Prop tool, CutKind kind, Runner run) => Do(PlanCut(scene, rig, target, tool, kind, run));
    internal static string Simplify(Prop target, float share, Runner run) => Do(PlanSimplify(target, share, run));

    // Leaves about "share" (0.02 to 1) of the triangles.
    public static string Simplify(Prop target, float share, string blender, string? baseDir = null) => Simplify(target, share, With(blender, baseDir));

    // ---- Simplify ----

    static (string, Action) PlanSimplify(Prop target, float share, Runner run)
    {
        if (!(share is >= .02f and <= 1)) throw Problem("Choose how much to keep, from 2 to 100 percent.");
        if (share > .9995f) throw Problem("Keeping 100 percent would change nothing. Choose a smaller share.");
        int before = Triangles(target.Faces);
        bool closed = Closed(target.Faces);
        var made = Ask(new("simplify", Send(target.Points, target.Faces), Share: share), run);
        int after = Triangles(made.Faces);
        if (after == 0) throw Problem($"Nothing would be left of \"{target.Name}\". Keep a larger share.");
        if (after >= before) throw Problem($"\"{target.Name}\" can't be made simpler than it is.");
        if (closed && !Closed(made.Faces)) throw Problem($"Making \"{target.Name}\" this simple would tear it open. Keep a larger share.");
        var draft = Draft(target);
        (draft.Points, var place) = Used(Read(made.Points), made.Faces);
        draft.Faces = made.Faces.Select(f => Array.ConvertAll(f, i => place[i])).ToList();
        new SurfaceCarry(target).Give(draft);
        draft.Check();
        return ($"Simplified \"{target.Name}\": {before:N0} triangles before, {Triangles(draft.Faces):N0} after.", () => Take(target, draft));
    }

    // ---- Cut ----

    static (string, Action) PlanCut(Scene scene, Rig rig, Prop target, Prop tool, CutKind kind, Runner run)
    {
        if (target == tool || target.Id == tool.Id) throw Problem("Choose two different objects.");
        if (!rig.World.ContainsKey(target.Id) || !rig.World.ContainsKey(tool.Id)) rig.Update(scene);

        if (kind == CutKind.Union && tool.Portrait != null)
            throw Problem($"\"{tool.Name}\" has a face of its own, which would be lost. Choose it as the first object, or attach one to the other instead.");
        if (kind == CutKind.Union && target.Portrait != null && LooksDiffer(scene, target, tool))
            throw Problem($"\"{target.Name}\" has a painted face, so all of it can only have one other colour. Give both objects the same colour first, or attach one to the other instead.");

        // Both shapes in one space: the target's own, so its points are sent just as they are stored.
        // A bound target has no place of its own and is cut where its joints hold it.
        var shown = target.EvaluateShapeKeys(scene);
        var toTarget = M.Identity;
        if (target.Skin != null) shown = shown.Select((v, i) => V.Transform(v, rig.ForPoint(target, i))).ToArray();
        else if (!M.Invert(rig.World[target.Id], out toTarget)) throw Problem($"\"{target.Name}\" is squashed flat by its scale, so it can't be cut.");
        var seen = new Prop { Name = target.Name, Points = [.. shown], Faces = target.Faces };
        var toolShape = tool.EvaluateShapeKeys(scene);
        var knife = new Prop
        {
            Name = tool.Name, Points = toolShape.Select((v, i) => V.Transform(v, rig.ForPoint(tool, i) * toTarget)).ToList(),
            Faces = tool.Faces.Select(f => (int[])f.Clone()).ToList(), FaceUvs = tool.FaceUvs?.Select(u => (Vector2[])u.Clone()).ToList()
        };
        if (seen.Points.Concat(knife.Points).Any(v => !(v.Length() < 1e5f))) throw Problem("These objects are too large or too far apart in scale to cut. Bring their scales closer together.");

        bool closed = Closed(target.Faces);
        if (!Closed(tool.Faces)) throw Problem(NotClosed(tool) + " Only a closed shape has an inside to cut or fuse with.");
        if (!closed && kind == CutKind.Union) throw Problem(NotClosed(target) + " Only closed shapes can be fused. Join puts open ones in one object.");
        var (low, high) = (seen.Points.Aggregate(V.Min), seen.Points.Aggregate(V.Max));
        float size = V.Distance(low, high), gap = size * 1e-6f;
        V near = knife.Points.Aggregate(V.Min), far = knife.Points.Aggregate(V.Max);
        string apart = $"\"{target.Name}\" and \"{tool.Name}\" don't touch, so there is nothing to {(kind == CutKind.Union ? "fuse" : kind == CutKind.Subtract ? "cut" : "keep")}. Move them so they overlap.";
        if (near.X > high.X + gap || near.Y > high.Y + gap || near.Z > high.Z + gap || far.X < low.X - gap || far.Y < low.Y - gap || far.Z < low.Z - gap) throw Problem(apart);

        // A mirrored object, or one modelled inside out, shows its inside to Blender. Turn it round for the cut.
        bool turned = closed && Inside(seen) < 0;
        if (Inside(knife) < 0) knife.FlipFaces(Enumerable.Range(0, knife.Faces.Count));
        if (Math.Abs(Inside(knife)) < 1e-18 || closed && Math.Abs(Inside(seen)) < 1e-18) throw Problem("A flat object has no inside, so it can't be cut or fused. Give it some thickness first.");
        var made = Ask(new(kind.ToString().ToLowerInvariant(), Send(seen.Points, turned ? seen.Faces.Select(f => f.Reverse().ToArray()) : seen.Faces),
            Send(knife.Points, knife.Faces), closed), run);
        if (made.From.Length != made.Faces.Length || made.From.Any(o => o < 0 || o >= seen.Faces.Count + knife.Faces.Count)) throw Problem("Blender's answer does not say where the new faces came from.");

        // Target faces first and in their old order, so an untouched mesh stays as it was. An open object
        // is a thin sheet: it is cut, but the tool leaves no walls on it.
        var points = Read(made.Points);
        var order = Enumerable.Range(0, made.Faces.Length).Where(i => closed || made.From[i] < seen.Faces.Count).OrderBy(i => made.From[i]).ToArray();
        int[][] faces = [.. order.Select(i => made.Faces[i])];
        int[] from = [.. order.Select(i => made.From[i])];
        int split = from.Count(o => o < seen.Faces.Count);
        if (faces.Length == 0) throw Problem(kind == CutKind.Intersect ? apart : $"Nothing would be left of \"{target.Name}\", because \"{tool.Name}\" covers all of it.");
        if (closed && !Closed(faces)) throw Problem("Blender could not make a closed shape from these two. Edges that only just touch cause this: move one of them slightly and try again.");
        double Area(IReadOnlyList<V> at, IEnumerable<int[]> all) => all.Sum(f => (double)Cross(at, f).Length() / 2);
        double whole = Area(seen.Points, seen.Faces), left = Area(points, faces.Take(split));
        bool untouched = Math.Abs(whole - left) < whole * 1e-5;
        double knifeWhole = Area(knife.Points, knife.Faces);
        bool toolWhole = Math.Abs(knifeWhole - Area(points, faces.Skip(split))) < knifeWhole * 1e-5;
        if (untouched && split == faces.Length)
            throw Problem(kind == CutKind.Subtract ? apart : kind == CutKind.Union ? $"\"{tool.Name}\" is completely inside \"{target.Name}\", so fusing them would change nothing."
                : $"\"{target.Name}\" is completely inside \"{tool.Name}\", so all of it would be kept.");
        if (kind == CutKind.Union && untouched && toolWhole) throw Problem(apart);

        var draft = Draft(target);
        var carry = new MeshCarry(draft);
        var surface = new SurfaceCarry(seen);
        var (corner, at) = Points(scene, rig, target, seen, surface, carry, points, faces, from, split, gap);

        // Where every corner sits on the painted picture.
        bool blend = kind == CutKind.Union && target.Portrait == null && split < faces.Length && LooksDiffer(scene, target, tool);
        var pictured = target;
        if (blend && !target.HasPaintTexture)
        {
            pictured = new Prop { Points = target.Points, Faces = target.Faces, FaceUvs = target.FaceUvs };
            pictured.InitTexturePaint(512, Colour(scene, target), "box");
        }
        var uvs = carry.Uvs || blend ? Enumerable.Range(0, faces.Length).Select(i =>
        {
            if (i < split) return faces[i].Select((v, k) => corner[i][k] is >= 0 and var c ? pictured.FaceUvs![from[i]][c] : Blend(pictured.FaceUvs![from[i]], Within(seen, from[i], points[v]))).ToArray();
            // One dot of the picture for the whole face. Spreading a face over the picture could run it
            // across pieces that belong to the far side of the object.
            var spot = surface.Nearest(faces[i].Aggregate(V.Zero, (sum, v) => sum + points[v]) / faces[i].Length);
            return Enumerable.Repeat(blend ? default : Blend(pictured.FaceUvs![spot.Face], [(spot.A, spot.Share.X), (spot.B, spot.Share.Y), (spot.C, spot.Share.Z)]), faces[i].Length).ToArray();
        }).ToList() : null;
        var final = faces.ToList();
        (int[] Pixels, int W, int H)? picture = blend ? Join(pictured, knife, tool, Colour(scene, tool), points, final, uvs!, split) : null;

        for (int i = 0; i < final.Count; i++)
        {
            final[i] = Array.ConvertAll(final[i], v => at[v]);
            if (!turned) continue;
            Array.Reverse(final[i]); if (uvs != null) Array.Reverse(uvs[i]);
        }
        // An untouched face also starts at the same corner as before.
        for (int i = 0; i < split; i++)
        {
            var was = target.Faces[from[i]]; int first = Array.IndexOf(final[i], was[0]);
            if (first < 1 || was.Length != final[i].Length) continue;
            final[i] = [.. final[i][first..], .. final[i][..first]];
            if (uvs != null) uvs[i] = [.. uvs[i][first..], .. uvs[i][..first]];
        }
        carry.Finish(final, carry.Uvs ? uvs : null);
        if (picture is { } p)
        {
            if (!target.HasPaintTexture) draft.PaintBaseColor = Colour(scene, target);
            (draft.FaceUvs, draft.PaintPixels, draft.PaintWidth, draft.PaintHeight) = (uvs, p.Pixels, p.W, p.H);
            draft.SyncPaintPng();
        }
        draft.Check();
        int before = target.Faces.Count;
        bool newlyPainted = blend && !target.HasPaintTexture;
        if (closed) draft = Tidied(target, draft);
        return (kind switch
        {
            CutKind.Subtract => $"Cut \"{tool.Name}\" out of \"{target.Name}\"",
            CutKind.Union => $"Fused \"{tool.Name}\" with \"{target.Name}\"",
            _ => $"Kept only the part of \"{target.Name}\" inside \"{tool.Name}\""
        } + $": {before:N0} faces before, {draft.Faces.Count:N0} after." +
            (kind == CutKind.Subtract && untouched && toolWhole ? " The cut is a hollow inside it, so it can't be seen from outside." : "") +
            (newlyPainted ? " Its colours are now a painted picture, so change them with the paint tools." : "") +
            (kind == CutKind.Union && Left(tool) is { } lost ? $" The {lost} of \"{tool.Name}\" did not come along; Join keeps them." : ""), () => Take(target, draft));
    }

    // What the second object loses when both become one closed surface.
    static string? Left(Prop tool)
    {
        var lost = new[] { tool.ShapeKeys?.Count > 0 ? "shape keys" : null, tool.Skin != null ? "joint weights" : null, tool.Mask?.Any(m => m > 0) == true ? "sculpt mask" : null }.OfType<string>().ToArray();
        return lost.Length == 0 ? null : string.Join(" and ", lost);
    }
    // Two cutting lines can meet a hair apart and leave doubled points and slivers, which later edits
    // trip over. Tidy those away, unless the object already had some of its own: those are not ours to touch.
    static Prop Tidied(Prop target, Prop draft)
    {
        // The mesh can be tiny and scaled up, so what counts as a hair depends on its size.
        float hair = Math.Min(.0001f, V.Distance(target.Points.Aggregate(V.Min), target.Points.Aggregate(V.Max)) * 1e-4f);
        if (target.Look(hair) is not { Merged: 0, Removed: 0, Flipped: 0 } || draft.Look(hair) is { Merged: 0, Removed: 0 }) return draft;
        var tidy = Draft(draft);
        tidy.Points = [.. draft.Points]; tidy.Faces = [.. draft.Faces.Select(f => (int[])f.Clone())];
        try { tidy.CleanUp(hair); } catch (InvalidOperationException) { return draft; }
        return Closed(tidy.Faces) && tidy.Faces.Count > 0 ? tidy : draft;
    }

    static string NotClosed(Prop p) => Closed(p.Faces, false) ? $"Some faces of \"{p.Name}\" point inwards and others outwards. Flip the ones that are inside out first."
        : $"\"{p.Name}\" is not closed: it has an open edge or a hole.";

    // Finds the old point behind every new one, or adds it. "Corner" gives, for each target face, which
    // corner of the old face each new corner is, or -1. "At" is the place of each new point in the carry.
    static (int[][] Corner, int[] At) Points(Scene scene, Rig rig, Prop target, Prop seen, SurfaceCarry surface, MeshCarry carry, List<V> points, int[][] faces, int[] from, int split, float gap)
    {
        var at = new int[points.Count]; Array.Fill(at, -1);
        var home = new int[points.Count]; Array.Fill(home, -1);
        var corner = new int[split][];
        var taken = new HashSet<int>();
        // Exact matches go first, so a new point a hair away can't take an old point's place.
        foreach (float reach in new[] { 0, gap })
            for (int i = 0; i < split; i++)
            {
                var old = seen.Faces[from[i]];
                corner[i] ??= Enumerable.Repeat(-1, faces[i].Length).ToArray();
                for (int k = 0; k < faces[i].Length; k++)
                {
                    int v = faces[i][k];
                    if (home[v] < 0) home[v] = from[i];
                    if (corner[i][k] >= 0) continue;
                    int c = Array.FindIndex(old, o => V.Distance(seen.Points[o], points[v]) <= reach);
                    if (c < 0) continue;
                    corner[i][k] = c;
                    if (at[v] < 0 && taken.Add(old[c])) at[v] = old[c];
                }
            }
        var normals = new V[points.Count];
        for (int i = split; i < faces.Length; i++) { V n = Cross(points, faces[i]); foreach (int v in faces[i]) normals[v] += n; }

        var keys = (target.ShapeKeys ?? []).Select(k => (Deltas: k.Value, Amount: scene.Get(Prop.ShapeKeyParam(target.Id, k.Key), 0f)))
            .Where(k => k.Deltas.Length == target.Points.Count && MathF.Abs(k.Amount) >= 1e-5f).ToArray();
        var one = target.Skin is { } skin ? new Prop { Skin = new Skin { Names = skin.Names, Inverse = skin.Inverse } } : null;
        foreach (int v in faces.SelectMany(f => f).Distinct().Order())
        {
            if (at[v] >= 0) continue;
            (int Point, float Share)[] mix;
            if (home[v] >= 0) mix = Within(seen, home[v], points[v]).Select(m => (seen.Faces[home[v]][m.Corner], m.Share)).ToArray();
            else
            {
                var s = surface.Nearest(points[v], normals[v].LengthSquared() > 0 ? V.Normalize(normals[v]) : default); var f = seen.Faces[s.Face];
                mix = [(f[s.A], s.Share.X), (f[s.B], s.Share.Y), (f[s.C], s.Share.Z)];
            }
            V place = points[v];
            if (one != null)
            {
                var joints = new Dictionary<int, float>();
                foreach (var (i, share) in mix)
                    if (share > 0) foreach (var (joint, w) in target.Skin!.Weights[i].ToMix()) joints[joint] = joints.GetValueOrDefault(joint) + w * share;
                one.Skin!.Weights = [Influence.From(joints)];
                // Undo the pose, so the joints carry the point back to where it was cut.
                if (!M.Invert(rig.ForPoint(one, 0), out var back)) throw Problem($"The pose folds \"{target.Name}\" flat where it would be cut. Straighten the joints there and try again.");
                place = V.Transform(place, back);
            }
            foreach (var (deltas, amount) in keys) foreach (var (i, share) in mix) place -= deltas[i] * (amount * share);
            at[v] = carry.Add(mix, place, home[v] < 0);
        }
        return (corner, at);
    }

    // The corners of one old face that surround a place on it, with their shares.
    static (int Corner, float Share)[] Within(Prop mesh, int face, V p)
    {
        var f = mesh.Faces[face]; float best = float.MaxValue;
        (int, float)[] found = [(0, 1)];
        foreach (var (a, b, c) in Polygon.Triangles(mesh, face))
        {
            V pa = mesh.Points[f[a]], pb = mesh.Points[f[b]], pc = mesh.Points[f[c]];
            if (V.Cross(pb - pa, pc - pa).LengthSquared() == 0) continue;
            var (spot, share) = Prop.ClosestPtBary(p, pa, pb, pc);
            float d = V.DistanceSquared(p, spot);
            if (d < best) (best, found) = (d, [(a, share.X), (b, share.Y), (c, share.Z)]);
        }
        return found;
    }
    static Vector2 Blend(Vector2[] uv, (int Corner, float Share)[] mix) => mix.Aggregate(Vector2.Zero, (sum, m) => sum + uv[m.Corner] * m.Share);

    // ---- One picture for two joined objects ----

    static int Colour(Scene scene, Prop p) => Convert.ToInt32(scene.Colors.GetValueOrDefault(p.Id, "94B8EB"), 16);
    static bool LooksDiffer(Scene scene, Prop a, Prop b) => a.HasPaintTexture || b.HasPaintTexture || Colour(scene, a) != Colour(scene, b);

    // Puts the tool's faces on a picture of their own below the target's, so each keeps its look. The
    // target's faces stay on the same dots, though their places are now measured on a taller picture.
    static (int[] Pixels, int W, int H) Join(Prop target, Prop knife, Prop tool, int colour, List<V> points, List<int[]> faces, List<Vector2[]> uvs, int split)
    {
        target.EnsurePaintLoaded();
        if (tool.HasPaintTexture)
        {
            tool.EnsurePaintLoaded();
            (knife.PaintPixels, knife.PaintWidth, knife.PaintHeight, knife.PaintBaseColor) = (tool.PaintPixels, tool.PaintWidth, tool.PaintHeight, tool.PaintBaseColor);
        }
        else { knife.FaceUvs = null; knife.InitTexturePaint(256, colour, "box"); }
        var (own, place) = Used(points, faces.Skip(split));
        var back = new int[own.Count];
        for (int i = 0; i < place.Length; i++) if (place[i] >= 0) back[place[i]] = i;
        var piece = new Prop { Points = own, Faces = faces.Skip(split).Select(f => Array.ConvertAll(f, i => place[i])).ToList() };
        new SurfaceCarry(knife).Give(piece);

        int w1 = target.PaintWidth, h1 = target.PaintHeight, w2 = piece.PaintWidth, h2 = piece.PaintHeight, w = Math.Max(w1, w2), h = h1 + h2;
        var pixels = new int[w * h];
        Array.Fill(pixels, RecipeColor.WithAlpha(target.PaintBaseColor, 255), 0, w * h1);
        Array.Fill(pixels, RecipeColor.WithAlpha(knife.PaintBaseColor, 255), w * h1, w * h2);
        for (int y = 0; y < h1; y++) Array.Copy(target.PaintPixels!, y * w1, pixels, y * w, w1);
        for (int y = 0; y < h2; y++) Array.Copy(piece.PaintPixels!, y * w2, pixels, (h1 + y) * w, w2);
        Vector2[] Move(Vector2[] uv, int pw, int ph, int down) =>
            Array.ConvertAll(uv, u => (Vector2.Clamp(u, default, Vector2.One) * new Vector2(pw - 1, ph - 1) + new Vector2(0, down)) / new Vector2(w - 1, h - 1));
        for (int i = 0; i < split; i++) uvs[i] = Move(uvs[i], w1, h1, 0);
        // Laying the piece out can split a bent face in two.
        faces.RemoveRange(split, faces.Count - split); uvs.RemoveRange(split, uvs.Count - split);
        faces.AddRange(piece.Faces.Select(f => Array.ConvertAll(f, i => back[i])));
        uvs.AddRange(piece.FaceUvs!.Select(u => Move(u, w2, h2, h1)));
        // Joining many painted objects one after another must not grow the picture for ever.
        while (w > LargestPicture || h > LargestPicture)
        {
            int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2); var half = new int[nw * nh];
            for (int y = 0; y < nh; y++) for (int x = 0; x < nw; x++) half[y * nw + x] = pixels[y * 2 * w + x * 2];
            (pixels, w, h) = (half, nw, nh);
        }
        return (pixels, w, h);
    }

    // ---- Talking to Blender ----

    static Outcome Ask(Job job, Runner run)
    {
        string work = Path.Combine(Path.GetTempPath(), "arig-mesh-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string input = Path.Combine(work, "input.json"), output = Path.Combine(work, "output.json");
            File.WriteAllBytes(input, JsonSerializer.SerializeToUtf8Bytes(job, Names));
            var (code, lines) = run([input, output]);
            BlenderBridge.Expect(code, lines, output, "new shape");
            Outcome? made;
            try { made = JsonSerializer.Deserialize<Outcome>(File.ReadAllBytes(output), Names); }
            catch (JsonException e) { throw Problem("Blender's answer could not be read. " + e.Message); }
            if (made?.Points == null || made.Faces == null || made.From == null || made.Points.Length % 3 != 0 || made.Points.Any(v => !float.IsFinite(v)) ||
                made.Faces.Any(f => f == null || f.Length < 3 || f.Any(i => i < 0 || i >= made.Points.Length / 3))) throw Problem("Blender's answer is not a complete shape.");
            return made;
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
    static Shape Send(IReadOnlyList<V> points, IEnumerable<int[]> faces) => new([.. points.SelectMany(p => new[] { p.X, p.Y, p.Z })], [.. faces]);
    static List<V> Read(float[] n) => Enumerable.Range(0, n.Length / 3).Select(i => new V(n[i * 3], n[i * 3 + 1], n[i * 3 + 2])).ToList();

    // ---- Small measurements ----

    static int Triangles(IEnumerable<int[]> faces) => faces.Sum(f => f.Length - 2);
    // Twice the face's area, pointing the way it faces.
    static V Cross(IReadOnlyList<V> at, int[] f)
    {
        V sum = default;
        for (int k = 2; k < f.Length; k++) sum += V.Cross(at[f[k - 1]] - at[f[0]], at[f[k]] - at[f[0]]);
        return sum;
    }
    // The volume of a closed shape. It is below zero when the faces look inwards.
    internal static double Inside(Prop p)
    {
        // Measured from one of its own points, or a small object far away would lose its digits.
        double sum = 0; V o = p.Points[p.Faces[0][0]];
        foreach (var f in p.Faces) for (int k = 2; k < f.Length; k++) sum += V.Dot(p.Points[f[0]] - o, V.Cross(p.Points[f[k - 1]] - o, p.Points[f[k]] - o)) / 6d;
        return sum;
    }
    // Every edge joins two faces and, unless "sameWay" is false, they agree on which side is out.
    internal static bool Closed(IEnumerable<int[]> faces, bool sameWay = true)
    {
        var edges = new Dictionary<(int, int), (int Count, int Way)>();
        foreach (var f in faces)
            for (int k = 0; k < f.Length; k++)
            {
                int a = f[k], b = f[(k + 1) % f.Length]; var key = a < b ? (a, b) : (b, a);
                var (count, way) = edges.GetValueOrDefault(key);
                edges[key] = (count + 1, way + (a < b ? 1 : -1));
            }
        return edges.Count > 0 && edges.Values.All(e => e.Count == 2 && (e.Way == 0 || !sameWay));
    }
    // The points that faces use, and where each went. Unused ones go to -1.
    static (List<V> Points, int[] Place) Used(List<V> points, IEnumerable<int[]> faces)
    {
        var place = new int[points.Count]; Array.Fill(place, -1); var kept = new List<V>();
        foreach (int i in faces.SelectMany(f => f)) if (place[i] < 0) { place[i] = kept.Count; kept.Add(points[i]); }
        return (kept, place);
    }

    // All the work is done on a copy that shares what it only reads, so any failure leaves the target alone.
    static Prop Draft(Prop p) => new()
    {
        Name = p.Name, Points = p.Points, Faces = p.Faces, Mask = p.Mask, Portrait = p.Portrait, FaceAnchors = p.FaceAnchors, FaceBasis = p.FaceBasis, Blueprint = p.Blueprint,
        Skin = p.Skin == null ? null : new Skin { Names = p.Skin.Names, Inverse = p.Skin.Inverse, Weights = p.Skin.Weights },
        ShapeKeys = p.ShapeKeys?.ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal), ActiveShapeKey = p.ActiveShapeKey,
        FaceUvs = p.FaceUvs, PaintPng = p.PaintPng, PaintPixels = p.PaintPixels, PaintWidth = p.PaintWidth, PaintHeight = p.PaintHeight, PaintBaseColor = p.PaintBaseColor
    };
    static void Take(Prop p, Prop draft)
    {
        (p.Points, p.Faces, p.Mask, p.Partners) = (draft.Points, draft.Faces, draft.Mask, null);
        (p.Portrait, p.FaceAnchors, p.FaceBasis) = (draft.Portrait, draft.FaceAnchors, draft.FaceBasis);
        if (p.Skin != null) p.Skin.Weights = draft.Skin!.Weights;
        (p.ShapeKeys, p.ActiveShapeKey) = (draft.ShapeKeys, draft.ActiveShapeKey);
        (p.FaceUvs, p.PaintPng, p.PaintPixels, p.PaintWidth, p.PaintHeight, p.PaintBaseColor) = (draft.FaceUvs, draft.PaintPng, draft.PaintPixels, draft.PaintWidth, draft.PaintHeight, draft.PaintBaseColor);
    }
}
