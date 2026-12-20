# aRigStudio

A standalone Windows editor for creating, sculpting, rigging and animating 3D game assets. Built with C# and WPF on .NET 10.

## Start creating

Choose **Create from scratch**. Try Classic, Dancer or Fighter, fine-tune **Frame** and **Body shape**, then click **Build figure**. Use **Edit face** to adjust the jaw, cheeks, chin, nose and lips in 3D. Design eyes, brows, blush and a mouth in the same panel. These painted details follow the sculpture and travel with the GLB export. Each design has one fixed expression.

Return to **Brushes** to sculpt the mesh. Add a fitted skeleton and drag a hand or foot to try a pose. Press **I** to record a key and **Space** to play the animation.

Save editable projects as `.arig` files. Import OBJ geometry and export GLB files with supported materials, joint weights and animation. Unity and Unreal are the primary targets. Engine-specific import and retargeting still need testing.

- [Quick start](Studio/Quick%20start.txt)
- [No-mouse mode: change a character from a list of instructions and get pictures from every side](Docs/NoMouseMode.md)
- [Build and test instructions](Studio/README.md)
- [Character base and license information](Studio/Characters/LICENSE-NOTE.md)

The active source and embedded characters are in `Studio/`. The original character recipes and source base are preserved in `characters/` and `vendor/`. Build output, local settings and retired generator backups stay outside version control.
