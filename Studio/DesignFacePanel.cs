namespace Studio;

public partial class Editor
{
    bool designingFace;

    void SetDesignFace(FaceSpec next)
    {
        rig.ShapeDesignFace(next);
        scene.Design!.Face = next;
    }

    void FrameDesignFace(float angle)
    {
        Stop();
        var head = rig.World["head"];
        View.Center = V.Transform(new V(0, .07f, 0), head);
        View.Zoom = 5.35f;
        View.Spin = angle;
        View.Tilt = 0;
        Draw();
    }

    void DesignFacePanel(CharacterRecipe design)
    {
        Heading.Text = "Face shape";
        var views = Row();
        B(views, "‹  Character", () =>
        {
            designingFace = false;
            Inspect(); InspectorScroll.ScrollToTop(); Fit();
        });
        B(views, "Front", () => FrameDesignFace(0));
        B(views, "¾", () => FrameDesignFace(-.68f));
        B(views, "Side", () => FrameDesignFace(-MathF.PI / 2));
        B(Row(), "Model study…", OpenModelStudy);
        if (!design.Face.FemaleHead && !design.Face.MaleHead)
            B(Row(), "Portrait details…", () => { Stop(); PortraitDetails(design); });
        var face = design.Face;
        Section(Inspector, "Eyes");
        void Shape(string title, float current, Func<FaceSpec, float, FaceSpec> edit) =>
            Slide(title, "portrait", -1, 1, 0, v => SetDesignFace(edit(design.Face, v)), current);
        Shape("Outer tilt", face.EyeTilt, (f, v) => f with { EyeTilt = v });
        Shape("Eye opening", face.EyeOpening, (f, v) => f with { EyeOpening = v });
        Shape("Eye size", face.EyeSize, (f, v) => f with { EyeSize = v });
        Shape("Eye length", face.EyeLength, (f, v) => f with { EyeLength = v });
        Shape("Upper lid peak", face.LidArch, (f, v) => f with { LidArch = v });
        Shape("Lower lid", face.LowerLid, (f, v) => f with { LowerLid = v });
        Section(Inspector, "Eyebrows");
        Shape("Brow tilt", face.BrowTilt, (f, v) => f with { BrowTilt = v });
        Shape("Brow arch", face.BrowArch, (f, v) => f with { BrowArch = v });
        Shape("Brow thickness", face.BrowThickness, (f, v) => f with { BrowThickness = v });
        Shape("Brow height", face.BrowHeight, (f, v) => f with { BrowHeight = v });
        Section(Inspector, "Jaw and cheeks");
        Shape("Face length", face.FaceLength, (f, v) => f with { FaceLength = v });
        Shape("Jaw width", face.JawWidth, (f, v) => f with { JawWidth = v });
        Shape("Cheek fullness", face.Cheeks, (f, v) => f with { Cheeks = v });
        Shape("Chin length", face.ChinLength, (f, v) => f with { ChinLength = v });
        Shape("Chin roundness", face.ChinRoundness, (f, v) => f with { ChinRoundness = v });
        Shape("Chin depth", face.ChinDepth, (f, v) => f with { ChinDepth = v });
        Section(Inspector, "Nose and mouth");
        Shape("Nose depth", face.NoseDepth, (f, v) => f with { NoseDepth = v });
        Shape("Nose bridge", face.NoseBridge, (f, v) => f with { NoseBridge = v });
        Shape("Nose height", face.NoseHeight, (f, v) => f with { NoseHeight = v });
        Shape("Nose width", face.NoseWidth, (f, v) => f with { NoseWidth = v });
        Shape("Mouth width", face.MouthWidth, (f, v) => f with { MouthWidth = v });
        Shape("Mouth height", face.MouthHeight, (f, v) => f with { MouthHeight = v });
        Shape("Lip fullness", face.LipFullness, (f, v) => f with { LipFullness = v });
        Shape("Mouth depth", face.MouthDepth, (f, v) => f with { MouthDepth = v });
        Shape("Mouth curve", face.MouthCurve, (f, v) => f with { MouthCurve = v });
        Section(Inspector, "Starting shapes");
        void Apply(FaceSpec next)
        {
            if (design.Face != next) Change(() => SetDesignFace(next));
        }
        var row = Row();
        B(row, "Soft", () => Apply(design.Face with { EyeTilt = -.25f, EyeOpening = .36f, JawWidth = -.24f, ChinLength = -.43f, ChinDepth = -.14f,
            ChinRoundness = .85f, Cheeks = .53f, NoseDepth = -.16f, LipFullness = .34f }));
        B(row, "Angular", () => Apply(design.Face with { EyeTilt = .68f, EyeOpening = -.65f, JawWidth = .36f, ChinLength = .42f, ChinDepth = .48f,
            ChinRoundness = -.2f, Cheeks = -.38f, NoseDepth = .48f, LipFullness = -.15f }));
        B(row, "Reset", () => Apply(design.Face.NeutralShape()));
        Hint("Orbit to check the profile. Double-click a slider to reset it. The new shape follows every expression and pose.");
    }
}
