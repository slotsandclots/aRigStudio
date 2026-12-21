namespace Studio;

public sealed partial class Session
{
    // The object chosen with "object select", or the last one when none was chosen (BatchObjects.cs).
    Prop NeedProp(string what)
    {
        var p = Target() ?? throw Problem($"Add a mesh or figure first before using {what}.");
        NeedUnlocked(p);
        if (Scene.WhyHidden(p) is { } why) throw Problem(why + " Show it before editing it.");
        return p;
    }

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
                bool force = w.Skip(1).Any(a => Same(a, "force"));
                string? sizeArg = w.Skip(1).FirstOrDefault(a => !Same(a, "force"));
                float voxel = sizeArg != null ? Number(sizeArg) : 0.022f;
                if (p.HasPaintTexture && !force)
                    throw Problem($"\"{p.Name}\" has a painted texture that remesh will clear. Run \"remesh {(sizeArg ?? "0.022")} force\" to clear the painting and continue.");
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
                bool force = w.Skip(1).Any(a => Same(a, "force"));
                if (p.HasPaintTexture && !force)
                    throw Problem($"\"{p.Name}\" has a painted texture that mirror-x will clear. Run \"mirror-x force\" to clear the painting and continue.");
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
                bool force = w.Skip(1).Any(a => Same(a, "force"));
                string? thickArg = w.Skip(1).FirstOrDefault(a => !Same(a, "force"));
                float thickness = thickArg != null ? Number(thickArg) : 0.008f;
                if (p.HasPaintTexture && !force)
                    throw Problem($"\"{p.Name}\" has a painted texture that solidify will clear. Run \"solidify {(thickArg ?? "0.008")} force\" to clear the painting and continue.");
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
                Scene.NeedBindable(p);
                Remember();
                // Transferring detaches the object, so note the group it had through its parent first.
                string? group = Scene.GroupOf(p)?.Id;
                int n = WeightPaint.TransferFromCharacter(p, Rig, Rig.World[p.Id]);
                p.Group = group;
                foreach (var d in Scene.AllPoses())
                    foreach (string k in d.Keys.Where(k => k.Contains(p.Id)).ToArray()) d.Remove(k);
                Rig.Update(Scene);
                Say($"Transferred character weights onto {n} vertices of \"{p.Name}\".");
                handled = true;
                return;
            }
            case "unwrap":
            {
                var p = NeedProp("unwrap");
                string proj = w.Length >= 2 ? w[1] : "frontback";
                Remember();
                p.UnwrapUvs(proj);
                Say($"Unwrapped \"{p.Name}\" UVs ({proj}, {p.FaceUvs?.Count ?? 0} faces).");
                handled = true;
                return;
            }
            case "texpaint-init":
            {
                var p = NeedProp("texpaint-init");
                int sz = w.Length >= 2 ? (int)Number(w[1]) : 512;
                int rgb = w.Length >= 3 ? RecipeColor.Parse(w[2], 0xD8DCE4) : 0xD8DCE4;
                string proj = w.Length >= 4 ? w[3] : "frontback";
                Remember();
                p.InitTexturePaint(sz, rgb, proj);
                Say($"Initialized {sz}x{sz} 3D texture paint canvas on \"{p.Name}\".");
                handled = true;
                return;
            }
            case "texpaint-dab":
            {
                var p = NeedProp("texpaint-dab");
                if (w.Length < 8) throw Problem("Write it like this: texpaint-dab <mode> <hex> <x> <y> <z> <radius> <strength>");
                string tpMode = w[1];
                int rgb = RecipeColor.Parse(w[2], 0xFF4060);
                V center = new(Number(w[3]), Number(w[4]), Number(w[5]));
                float rad = Number(w[6]), str = Number(w[7]);
                Remember();
                int n = TexturePaint.PaintDab(p, center, rad, rgb, str, tpMode, true, Rig.Posed[p.Id]);
                Say($"Painted {n} texels on \"{p.Name}\" ({tpMode} #{rgb:X6}).");
                handled = true;
                return;
            }
            case "shapekey-add":
            {
                var p = NeedProp("shapekey-add");
                if (w.Length < 2) throw Problem("Write it like this: shapekey-add Smile");
                Remember();
                p.AddShapeKey(w[1]);
                p.ActiveShapeKey = w[1];
                Scene.Values[Prop.ShapeKeyParam(p.Id, w[1])] = 1f;
                Rig.Update(Scene);
                Say($"Added shape key \"{w[1]}\" on \"{p.Name}\".");
                handled = true;
                return;
            }
            case "shapekey-edit":
            {
                var p = NeedProp("shapekey-edit");
                if (w.Length < 2) throw Problem("Write it like this: shapekey-edit Smile   (or: shapekey-edit basis)");
                Remember();
                p.ActiveShapeKey = Same(w[1], "basis") ? null : w[1];
                if (p.ActiveShapeKey != null) p.AddShapeKey(p.ActiveShapeKey);
                Say(p.ActiveShapeKey == null ? $"Switched \"{p.Name}\" to Basis editing." : $"Editing shape key \"{p.ActiveShapeKey}\".");
                handled = true;
                return;
            }
            case "shapekey-set":
            {
                var p = NeedProp("shapekey-set");
                if (w.Length < 3) throw Problem("Write it like this: shapekey-set Smile 0.8");
                float val = Math.Clamp(Number(w[2]), 0f, 1f);
                Remember();
                Scene.Values[Prop.ShapeKeyParam(p.Id, w[1])] = val;
                Posed();
                Say($"Set shape key \"{w[1]}\" to {val:0.##}.");
                handled = true;
                return;
            }
            case "shapekey-reset":
            {
                var p = NeedProp("shapekey-reset");
                if (w.Length < 2) throw Problem("Write it like this: shapekey-reset Smile");
                Remember();
                p.ResetShapeKey(w[1]);
                Rig.Update(Scene);
                Say($"Reset shape key \"{w[1]}\".");
                handled = true;
                return;
            }
            case "shapekey-remove":
            {
                var p = NeedProp("shapekey-remove");
                if (w.Length < 2) throw Problem("Write it like this: shapekey-remove Smile");
                Remember();
                Scene.RemoveShapeKey(p, w[1]);
                Rig.Update(Scene);
                Say($"Removed shape key \"{w[1]}\".");
                handled = true;
                return;
            }
        }
    }
}
