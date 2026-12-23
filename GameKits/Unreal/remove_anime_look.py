# Takes the aRigStudio anime look off again. Select the character's Skeletal Mesh in the Content
# Browser, then Tools > Execute Python Script > this file. The mesh gets back the materials it had
# before; the folder the look made stays until you delete it.

import importlib.util
import os

# Only needed if Unreal says it cannot find apply_anime_look.py. Keep the r in front.
KIT_FOLDER = r""

path = os.path.join(KIT_FOLDER or os.path.dirname(os.path.abspath(globals().get("__file__", ""))), "apply_anime_look.py")
spec = importlib.util.spec_from_file_location("arig_apply_anime_look", path)
kit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(kit)
kit.run(kit.remove_from, "Removing the anime look")
