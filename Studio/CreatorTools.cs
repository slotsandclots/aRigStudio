namespace Studio;

// The three hands-on character tools share this small frame. Each one lives in its own files:
//   drawn hair            Engine/DrawnHair.cs, Engine/BatchDrawHair.cs, DrawHairPanel.cs
//   painted layers        Engine/PaintLayers.cs, Engine/BatchPaintLayers.cs, PaintLayersPanel.cs
//   authored expressions  Engine/OwnExpressions.cs, Engine/BatchExpressions.cs, ExpressionPanel.cs

// A tool that takes over the mouse in the view while its panel is open.
interface IViewTool
{
    // True when the tool uses this press. Otherwise the view orbits and pans as usual.
    bool Down(Point at, MouseButtonEventArgs e);
    void Move(Point at, MouseEventArgs e);
    void Up(Point at);
    void Overlay(DrawingContext dc);
}

public partial class Editor
{
    Action? creatorPanel;
    IViewTool? viewTool;
    bool toolStroke;

    partial void DrawHairButton(Panel host);
    partial void PaintLayersButton(Panel host);
    partial void ExpressionButton(Panel host);

    void CreatorButtons()
    {
        if (!HasCharacter) return;
        var row = Row();
        DrawHairButton(row); PaintLayersButton(row); ExpressionButton(row);
    }

    // The panel is drawn again on every refresh, so it must read what it shows from the scene.
    void OpenCreatorPanel(Action panel, IViewTool? tool = null)
    {
        Stop();
        creatorPanel = panel; viewTool = tool;
        View.Overlay = tool == null ? null : tool.Overlay;
        Inspect(); InspectorScroll.ScrollToTop(); Draw();
    }

    void CloseCreatorPanel()
    {
        EndToolStroke(last);
        creatorPanel = null; viewTool = null;
        View.Overlay = null; View.Hover = null;
    }

    // A press that a tool takes is its own until the left button comes up, or until something else takes the
    // mouse away, such as a message box or another window. Every stroke is finished exactly once.
    bool BeginToolStroke(Point at, MouseButtonEventArgs e)
    {
        if (viewTool is not { } tool) return false;
        Safe(() => toolStroke = tool.Down(at, e));
        if (toolStroke && Mouse.Captured != View) EndToolStroke(at);
        return toolStroke;
    }
    void MoveToolStroke(Point at, MouseEventArgs e)
    {
        bool fine = false;
        Safe(() => { viewTool?.Move(at, e); fine = true; });
        if (!fine) EndToolStroke(at);
    }
    void EndToolStroke(Point at)
    {
        if (!toolStroke) return;
        toolStroke = false; View.ReleaseMouseCapture();
        Safe(() => viewTool?.Up(at));
    }
}
