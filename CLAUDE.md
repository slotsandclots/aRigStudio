# aRigStudio

The active application is the standalone C# Windows editor in Studio. See Studio/README.md for build and regression instructions. The user prefers plain English and expects the assistant to handle the technical work.

Keep the editor engine-neutral. Studio/Characters contains the exact embedded GLBs used by existing .arig projects. Do not replace them without a migration plan. Use original assets or assets whose terms permit inclusion in a character creation tool. Preserve the provenance record in vendor/vroid-base-female.

The former browser prototype was retired. Legacy-generator-backup.zip contains its source, package lock and historical notes. The original recipes in characters and exports are reference assets. The desktop app requires neither Node nor a browser server.

Blender is the back end for props, cloth, UVs, baking and terrain (Noble's decision, Dec 21). Call a separately installed Blender; never copy Blender source into this repository, because it is GPL. The editor must still open, edit and export characters when Blender is not installed. See Docs/DesignPlan.md, "Props, worlds and Blender". Prop recipes live in props/ (format in props/README.md); the Blender scripts and their GPL licence live in Blender/. In a cloud session, run `sh scripts/get-blender.sh` once before build-prop.
