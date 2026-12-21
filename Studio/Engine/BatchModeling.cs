namespace Studio;

public sealed partial class Session
{
    Prop NeedProp(string what) =>
        Scene.Props.LastOrDefault()
        ?? throw Problem($"Add a mesh or figure first before using {what}.");

    partial void RunModelingCommand(string[] w, string rest, ref bool handled)
    {
        string cmd = w[0].ToLowerInvariant();
        switch (cmd)
        {
            case "prop":
            {
                if (w.Length < 2) throw Problem("Write it like this: prop cube   (cube, sphere, cylinder, cone, plane)");
                string kind = char.ToUpper(w[1][0]) + w[1][1..].ToLowerInvariant();
                if (kind is not ("Cube" or "Sphere" or "Cylinder" or "Cone" or "Plane"))
                    throw Problem($"Unknown primitive \"{w[1]}\". Use: cube, sphere, cylinder, cone, or plane.");
                Remember();
                var prop = Prop.Primitive(kind);
                Scene.Props.Add(prop);
                Rig.Update(Scene);
                Say($"Added {kind} mesh ({prop.Points.Count} pts, {prop.Faces.Count} faces).");
                handled = true;
                return;
            }
            case "remesh":
            {
                var p = NeedProp("remesh");
                float voxel = w.Length >= 2 ? Number(w[1]) : 0.022f;
                Remember();
                p.VoxelRemesh(voxel);
                Rig.Update(Scene);
                Say($"Voxel remeshed \"{p.Name}\" at {voxel * 1000f:0.#}mm ({p.Points.Count} pts, {p.Faces.Count} quads).");
                handled = true;
                return;
            }
            case "subdivide-local":
            {
                var p = NeedProp("subdivide-local");
                Remember();
                int count = w.Length >= 2 && Same(w[1], "unmasked")
                    ? p.SubdivideUnmasked()
                    : p.SubdivideFaces(w.Skip(1).Select(s => (int)Number(s)));
                Rig.Update(Scene);
                Say($"Locally subdivided {count} faces on \"{p.Name}\" ({p.Points.Count} pts, {p.Faces.Count} faces).");
                handled = true;
                return;
            }
            case "loopcut":
            {
                var p = NeedProp("loopcut");
                int face = w.Length >= 2 ? (int)Number(w[1]) : 0;
                int edge = w.Length >= 3 ? (int)Number(w[2]) : 0;
                float slide = w.Length >= 4 ? Number(w[3]) : 0.5f;
                Remember();
                int cuts = p.LoopCut(face, edge, slide);
                Rig.Update(Scene);
                Say($"Loop cut across {cuts} quads on \"{p.Name}\" ({p.Faces.Count} faces total).");
                handled = true;
                return;
            }
            case "bevel":
            {
                var p = NeedProp("bevel");
                if (w.Length < 3) throw Problem("Write it like this: bevel 0.2 0 [1 2...]");
                float width = Number(w[1]);
                var faces = w.Skip(2).Select(s => (int)Number(s)).ToArray();
                Remember();
                p.BevelFaces(faces, width, 0.01f);
                Rig.Update(Scene);
                Say($"Beveled {faces.Length} faces on \"{p.Name}\" ({p.Faces.Count} faces total).");
                handled = true;
                return;
            }
            case "extrude-faces":
            {
                var p = NeedProp("extrude-faces");
                if (w.Length < 4) throw Problem("Write it like this: extrude-faces <dist> <inset> <face1> [face2...]");
                float dist = Number(w[1]), inset = Number(w[2]);
                var faces = w.Skip(3).Select(s => (int)Number(s)).ToArray();
                Remember();
                p.ExtrudeFaces(faces, dist, inset);
                Rig.Update(Scene);
                Say($"Extruded {faces.Length} faces on \"{p.Name}\" ({p.Faces.Count} faces total).");
                handled = true;
                return;
            }
            case "mirror-x":
            {
                var p = NeedProp("mirror-x");
                Remember();
                p.MirrorX();
                Rig.Update(Scene);
                Say($"Mirrored \"{p.Name}\" across X=0 ({p.Points.Count} pts, {p.Faces.Count} faces).");
                handled = true;
                return;
            }
            case "solidify":
            {
                var p = NeedProp("solidify");
                float thickness = w.Length >= 2 ? Number(w[1]) : 0.008f;
                Remember();
                p.Solidify(thickness);
                Rig.Update(Scene);
                Say($"Solidified \"{p.Name}\" ({thickness * 1000f:0.#}mm thick, {p.Faces.Count} faces).");
                handled = true;
                return;
            }
            case "shrinkwrap":
            {
                var p = NeedProp("shrinkwrap");
                if (Rig.Parts.Count == 0) throw Problem("Load a character first before using shrinkwrap.");
                float offset = w.Length >= 2 ? Number(w[1]) : 0.004f;
                Remember();
                var bodyTargets = Rig.Parts.Where(s => s.Name == "skin_body").ToList();
                if (bodyTargets.Count == 0) bodyTargets = Rig.Parts;
                int n = p.ShrinkwrapTo(bodyTargets, Rig.World[p.Id], offset, null, 1);
                Rig.Update(Scene);
                Say($"Shrinkwrapped {n} vertices of \"{p.Name}\" onto character (+{offset * 1000f:0.#}mm).");
                handled = true;
                return;
            }
            case "mask":
            {
                var p = NeedProp("mask");
                if (w.Length < 2) throw Problem("Use: mask clear|invert|blur|grow|shrink");
                Remember();
                switch (w[1].ToLowerInvariant())
                {
                    case "clear": p.ClearMask(); break;
                    case "invert": p.InvertMask(); break;
                    case "blur": p.BlurMask(2); break;
                    case "grow": p.GrowMask(false); break;
                    case "shrink": p.GrowMask(true); break;
                    default: throw Problem("Use: mask clear|invert|blur|grow|shrink");
                }
                Say($"Updated sculpt mask on \"{p.Name}\" ({w[1]}).");
                handled = true;
                return;
            }
            case "sculpt-dab":
            {
                var p = NeedProp("sculpt-dab");
                if (w.Length < 7) throw Problem("Write it like this: sculpt-dab <brush> <x> <y> <z> <radius> <strength>");
                string brush = w[1];
                V center = new(Number(w[2]), Number(w[3]), Number(w[4]));
                float rad = Number(w[5]), str = Number(w[6]);
                Remember();
                int n = SculptEngine.ApplyDab(p, center, V.UnitZ * 0.02f, brush, rad, str, true, false);
                Rig.Update(Scene);
                Say($"Applied {brush} brush dab to {n} vertices on \"{p.Name}\".");
                handled = true;
                return;
            }
            case "weight-paint":
            {
                var p = NeedProp("weight-paint");
                if (p.Skin == null) throw Problem("Bind the mesh to a skeleton before weight painting.");
                if (w.Length < 8) throw Problem("Write it like this: weight-paint <bone> <mode> <x> <y> <z> <radius> <strength> [target]");
                string bName = w[1], wpMode = w[2];
                V center = new(Number(w[3]), Number(w[4]), Number(w[5]));
                float rad = Number(w[6]), str = Number(w[7]);
                float target = w.Length >= 9 ? Number(w[8]) : 1f;
                Remember();
                int n = WeightPaint.PaintDab(p, bName, center, rad, str, target, wpMode, true, Rig.Posed[p.Id]);
                Rig.Update(Scene);
                Say($"Weight-painted {n} vertices for \"{bName}\" ({wpMode}).");
                handled = true;
                return;
            }
            case "weight-transfer":
            {
                var p = NeedProp("weight-transfer");
                Remember();
                int n = WeightPaint.TransferFromCharacter(p, Rig, Rig.World[p.Id]);
                foreach (var d in Scene.Keys.Values.Append(Scene.Values))
                    foreach (string k in d.Keys.Where(k => k.Contains(p.Id)).ToArray()) d.Remove(k);
                Rig.Update(Scene);
                Say($"Transferred character weights onto {n} vertices of \"{p.Name}\".");
                handled = true;
                return;
            }
        }
    }
}
