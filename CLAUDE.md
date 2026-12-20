# aRigStudio

The active application is the standalone C# Windows editor in Studio. See Studio/README.md for build and regression instructions. The user prefers plain English and expects the assistant to handle the technical work.

Keep the editor engine-neutral. Studio/Characters contains the exact embedded GLBs used by existing .arig projects. Do not replace them without a migration plan. Use original assets or assets whose terms permit inclusion in a character creation tool. Preserve the provenance record in vendor/vroid-base-female.

The former browser prototype was retired. Legacy-generator-backup.zip contains its source, package lock and historical notes. The original recipes in characters and exports are reference assets. The desktop app requires neither Node nor a browser server.

## Resources

Treat RESOURCE_INDEX.md as your baseline, not a cage. Before building any new system, check the index and read only the one to three relevant files or sections for the task. If a local resource is outdated or weak, or you know a better approach or open-source tool online, do not force the local file. Pitch the upgrade to the user in plain English first, then write code.
