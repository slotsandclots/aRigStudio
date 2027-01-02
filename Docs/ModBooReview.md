# ModBoo turns game animations into portraits

**ModBoo is worth trying for posing, outfit previews and camera work.** The [Silver Palace shortcut](https://modboo.app/sp/) opens the Silver Palace section of a free, unofficial browser studio. Its most useful feature lets you stop an existing animation at just the right moment, adjust a hand or expression, change the light and save the shot. The biggest limit appears when you want to keep working elsewhere. You can save a picture, a video of an existing motion or a single pose, but **the published export options do not include a complete character or an editable animation**. Even the new webcam feature leaves the tracked performance inside the viewer. For anyone developing character software, the strongest lesson is how ModBoo makes a polished shot accessible to a beginner. ([Product guide](https://modboo.app/en/guide/intro/), [supported files](https://modboo.app/en/guide/formats/), [webcam limitations](https://modboo.app/en/guide/mocap/))

*Reviewed January 1, 2027.* The [live viewer](https://modboo.app/sp/) reached its model selection prompt and displayed the first-run rights notice, editing panels and export control. The notice was left unaccepted. No model was loaded, camera activated or file exported. The findings below distinguish what the developer documents from independent evidence and proposed tests. Image quality, speed, tracking accuracy and compatibility with other programs remain untested.

## Where the characters come from

**ModBoo shows what a finished Silver Palace character can look like in a viewer. Its gallery gives us no evidence that ModBoo can create a character of that quality from scratch.** The developer describes an unofficial viewer with a selection of existing Silver Palace and Zenless Zone Zero characters. It also accepts some models supplied by the user. [About ModBoo](https://modboo.app/en/guide/intro/)

### Were the models extracted from the games?

There is direct evidence that ModBoo uses some game content. The available sources leave the origin of the full 3D models unresolved.

| What the developer documents | What that tells us |
|---|---|
| Built-in Silver Palace motions use the game’s own [physics](https://modboo.app/en/guide/physics/). Some motions include [camera data from the game](https://modboo.app/en/guide/motion/). | Part of the movement and framing people see comes from work done for the game. |
| The [FAQ](https://modboo.app/en/guide/faq/) identifies a built-in face-shadow texture as coming from a game. The [Silver Palace guide](https://modboo.app/en/guide/silver-palace/) says the separate face-shadow control used for Zenless Zone Zero is absent in Silver Palace. | This is evidence about a specific texture. It cannot establish where the Silver Palace character models came from. |
| Silver Palace characters automatically use [shading designed for that game](https://modboo.app/en/guide/silver-palace/). The [compatibility chart](https://modboo.app/en/guide/intro/) excludes this treatment for ordinary GLB imports. | Putting an aRigStudio export in ModBoo would give it a different visual treatment from the built-in cast. |
| The [developer](https://modboo.app/en/guide/intro/) says the viewer has no tools to extract or decrypt game files. | That describes the controls available to users. It leaves open how the developer obtained the built-in library. |

**Assessment.** The evidence is consistent with models derived from the games. I could not establish whether the original 3D geometry was extracted, converted, recreated or supplied separately, who obtained it, or what permission they had. Calling the models “ripped” would go beyond the evidence. Use the finished look as a reference for our own original artwork. See [publication and rights](#what-you-can-publish).

## How much better are the models?

The impression that Silver Palace looks much more polished is worth investigating. **We have no matched visual comparison that tells us how large the gap is.** The repository contains older Wren previews. I could not locate comparable finished views of the latest Celeste, Vesper, Nyx and Lyra Studio editions. The [Studio edition notes](https://github.com/slotsandclots/aRigStudio/pull/63) document work on facial proportions, eyes and hair. A list of improvements cannot establish how they look in motion.

Three things can make the same character appear very different on screen.

- **The model itself.** The side view reveals the nose, lips, chin and thickness of the hair. A back view reveals the layering of the hairstyle and how garments hang. These are useful places to judge the shapes the artist built.
- **Surfaces and lighting.** Painted eye details, skin tones, fabric texture and the way metal catches light can transform a close-up. A flattering face shadow or a longer camera lens can change the impression of a jaw without moving a single point on the model.
- **Movement and framing.** A timed blink, convincing cloth motion and a carefully framed turn can make a character feel more finished. Freeze the turn or watch it from the side and a different set of strengths and weaknesses may appear.

For aRigStudio, the first question is whether the perceived gap survives a simple lighting setup and a change of angle. The [character quality plan](./ModBooFeaturePlan.md#character-quality) gives each suspected difference a test. It uses Silver Palace as an art reference and ModBoo as a reference for how to present and inspect the work.

## Silver Palace gets a studio built around its characters

The shortcut selects **Silver Palace** in a viewer that also supports Zenless Zone Zero. You can start with a prepared character and an available outfit without installing either game, creating an account or finding a modification. The browser downloads models and motions as needed and keeps local copies for faster repeat visits. For a first look, use a recent desktop version of Chrome or Edge, choose a character and start with a simple backdrop. The developer also supports other modern browsers on Windows, macOS and Linux. ([Getting started](https://modboo.app/en/guide/start/), [model picker](https://modboo.app/en/guide/model/), [FAQ](https://modboo.app/en/guide/faq/))

ModBoo automatically sets up the way Silver Palace surfaces respond to light. You can change the main light, exposure and reflections, select a 3D street outside the detective agency, then try different times of day and weather. Rain there wets the character while the street stays dry. A separate character stage provides its own camera choices and disables weather and time controls. Silver Palace also leaves out the detailed surface editing and material preset export available elsewhere in the viewer. ([Silver Palace controls](https://modboo.app/en/guide/silver-palace/), [shading guide](https://modboo.app/en/guide/shader/))

The camera can follow a moving subject, frame the face or body, and switch between **18–85 mm lens presets** while keeping the character the same size. That makes it easy to judge how perspective changes a face. Save up to 20 scenes per game in the browser, then compare outfits under identical lighting. A separate Explore mode lets some characters walk, run, jump, ride and interact with objects. It requires a computer, at least 8 GB of memory and a large first download. There is no interactive Silver Palace combat in Explore, although the motion library includes combat clips. ([Camera and scenes](https://modboo.app/en/guide/view/), [Explore](https://modboo.app/en/guide/game/), [motion library](https://modboo.app/en/guide/motion/))

How smoothly it runs depends on your device. The viewer first tries WebGPU, a newer way for browsers to use the graphics hardware, and falls back to WebGL2. It can **automatically lower image resolution** to keep motion smooth. If two screenshots look different, check resolution and quality settings before judging the model. A simple backdrop and less background blur are sensible starting points on slower devices. The available documentation does not identify the underlying 3D software or establish an exact visual match to the game. ([Graphics settings](https://modboo.app/en/guide/settings/), [effects](https://modboo.app/en/guide/reshade/), [troubleshooting](https://modboo.app/en/guide/troubleshoot/))

### Clothing previews have a specific blind spot

You can isolate items such as gloves and inspect the pieces that make them up. To preview a compatible third-party Silver Palace outfit, the guide calls for a matching pair of `.utoc` and `.ucas` files. A `.pak` alone will not work. **ModBoo applies the original game's movement rules to changed outfits.** A cape added by the outfit creator can hang still in the viewer even if it moves correctly in the game. This makes the viewer useful for judging silhouette and color, with less certainty about how fabric will move. ([Layers](https://modboo.app/en/guide/layers/), [mod compatibility](https://modboo.app/en/guide/mod/))

The developer lists **29 Silver Palace outfits** with extra cloth correction for manual posing, webcam tracking or imported motion. It requires WebGPU. Changing body proportions or visible layers, enabling a mod or using a slow device can disable the correction. Large body edits can also push skin through clothing because the invisible boundaries that keep surfaces apart stay the same size. The prepared examples therefore tell us little about how an unrelated dress will behave on an original character. ([Clothing physics](https://modboo.app/en/guide/physics/), [body shaping](https://modboo.app/en/guide/body/))

## One paused frame is where the editing gets interesting

Imagine trying to capture a convincing landing. Find a jump, loop the landing, slow it to quarter speed and step forward until the heel touches down. Open **Pose & face** to freeze that frame. Drag the wrist or ankle and the connected joints bend with it. Switch to finer controls for the fingers, hair and clothing. Adjust one eyebrow while leaving the rest of the face under automatic control. **Save before resuming playback**, which clears the manual pose. The guide allows up to 50 locally saved poses per character. ([Motion controls](https://modboo.app/en/guide/motion/), [pose editing](https://modboo.app/en/guide/pose/), [facial expressions](https://modboo.app/en/guide/morph/))

**A photo supplies a pose for an existing character.** A single image often leaves it unclear which elbow is closer to the camera. ModBoo lets you correct joints on the picture, specify which way a limb bends, match the camera and overlay the reference to judge the result. Expression and gaze estimation from still images is limited to anime artwork. The lightest tracking options download roughly 6–31 MB. The most demanding option, SAM 3D, downloads about 1.1 GB and can use around 6 GB of working memory. Trying the lighter option first makes sense for an occasional portrait. ([Photo posing guide](https://modboo.app/en/guide/photo-pose/))

**Live webcam tracking entered beta on January 1, 2027.** The developer describes body and hand tracking, plus facial expressions at close range on compatible models. First use downloads about 150 MB. Hidden limbs can interrupt tracking and joints can shake. The manual explicitly rules out saving the performance as a motion file. The separate video exporter describes recording an existing playing motion. Direct recording of a live webcam performance could not be confirmed. ([Release notes](https://modboo.app/en/), [motion capture](https://modboo.app/en/guide/mocap/), [video export](https://modboo.app/en/guide/capture/))

## The file you bring determines what you can take away

The format matters even when two models look equally good on screen. A rig is the internal skeleton that lets an artist move a character. ModBoo expects a suitable rig for its posing tools. Its guides describe no general tool for adding one to a character. ([Feature comparison](https://modboo.app/en/guide/intro/), [file formats](https://modboo.app/en/guide/formats/))

| Starting point | What the guide supports | Main limitation |
|---|---|---|
| [Prepared Silver Palace character](https://modboo.app/en/guide/silver-palace/) | Game lighting, matching motions, scenes, posing and supported outfit features | Availability varies by character and outfit. No complete character export is listed. |
| [Your own PMX or PMD](https://modboo.app/en/guide/intro/), formats used by MikuMikuDance | Manual posing, pose from photo, compatible VMD motion files, webcam and physics with suitable model data | Bring the texture images and compatible motions. The prepared game animation library does not automatically transfer. |
| [Your own GLB or glTF](https://modboo.app/en/guide/intro/), common 3D exchange files | Viewing and image capture. A [Korean guide](https://modboo.app/ko/guide/motion/) also describes playing animations bundled in the file. | The feature chart excludes manual posing, photo posing, webcam tracking, imported VMD motion and physics. |

The most consequential distinction is between **a picture, a pose and a moving skeleton**. A transparent PNG can be saved at up to four times the display scale, subject to hardware. A WebM video records an existing motion at 30 frames per second with up to 1,920 pixels on the long edge. GIFs are limited to 20 seconds, 15 frames per second and 480 pixels on the long edge. These clips preserve the view from one camera. A VPD file stores a single pose and can omit details such as held cloth and automatic eye contact. VMD, the format that carries movement over time, appears on the input side. ([Capture limits](https://modboo.app/en/guide/capture/), [pose details](https://modboo.app/en/guide/pose/), [format list](https://modboo.app/en/guide/formats/))

For Blender, a plausible experiment is to open an original PMX character you own, adjust one frame of a walk, and save both a VPD pose and a PNG reference. Then load the original character and the pose into Blender with [MMD Tools](https://github.com/MMD-Blender/blender_mmd_tools). Compare the feet, fingers and clothing against the reference. Joint names and physics can differ. Even a perfect match would transfer only that instant. The documented files leave a gap for anyone expecting to carry the entire revised walk into [Unity](https://docs.unity.com/en-us/engine/6000.0/manual/get-started/first-time-user/key-concepts) or [Unreal](https://dev.epicgames.com/documentation/unreal-engine/fbx-animation-pipeline-in-unreal-engine).

## Free access comes with questions about support and rights

The developer calls ModBoo an **unofficial personal beta**. The published cost is **$0**, with optional Ko-fi support. No subscription, payment to unlock exports or trial deadline appeared in the reviewed materials. The site offers a [feedback form](https://modboo.app/en/feedback/) and [social account](https://x.com/ModBooApp). The public GitHub link on the form returned a 404 during review. A legal operator name, public source license and long-term support commitment could not be verified. ([FAQ](https://modboo.app/en/guide/faq/), [settings](https://modboo.app/en/guide/settings/))

There are signs of active maintenance. The [developer's updates](https://modboo.app/en/) describe Silver Palace improvements on December 29 and webcam tracking three days later. A [November 8, 2026 site snapshot](https://firstsited.com/launch/vkmy3n0h/3d-modboo) establishes an earlier public presence. A [December 30 Korean gaming guide](https://begchi.com/category/game/silver-palace/page/2) describes basic viewing and posing. Neither source tests the new webcam feature. Searches in English, Korean, Japanese and Chinese turned up little independent testing, no reliable user count and no reproducible performance comparison. That leaves reliability uncertain, particularly on phones where the developer warns the street scene can exhaust memory. ([Silver Palace troubleshooting](https://modboo.app/en/guide/silver-palace/))

### What stays in the browser

The developer says personal model files, photo references and camera frames are processed on the device. Models you supply need reopening after a refresh. **Measured body proportions, poses, scene settings and background images can remain in browser storage.** Clearing site data removes local records, so export important poses first. The in-app feedback option to include current state defaults to on, according to the guide. Sending feedback can share model information, recent activity, device details and errors. The separate public form had its browser-information box unchecked during review. No independent traffic audit or clear retention and training policy for submitted feedback was found. Use nonconfidential files for an initial trial and review attachments and diagnostics before sending them. ([Privacy claims](https://modboo.app/en/guide/faq/), [saved data and diagnostics](https://modboo.app/en/guide/settings/), [public feedback form](https://modboo.app/en/feedback/))

### What you can publish

**Keep Silver Palace characters out of a commercial game, store listing or aRigStudio trailer unless you obtain permission.** The viewer's opening notice places responsibility for permissions on the user. Elementa's [fan guidelines](https://silverpalace.elementagames.com/en-us/newsDetail?id=86) allow qualifying noncommercial creative work under conditions, require unofficial labeling and prohibit using derivative works to promote another product. Its [terms](https://silverpalace.elementagames.com/en-us/terms-of-service) reserve rights in the underlying material. Neither source specifically approves this viewer or establishes that a particular render qualifies as fan work. The publisher directs commercial inquiries to [service_global@elementagames.com](mailto:service_global@elementagames.com).

The [Zenless Zone Zero fan guide](https://www.hoyolab.com/article/30075725?lang=en-us) has separate rules. Its exceptions for some monetized gameplay videos do not expressly cover third-party viewer renders. For a commercial project, use original or properly licensed models, motions, textures and backgrounds. No general ModBoo policy settling commercial publication of outputs made entirely with original inputs was verified.

## Three alternatives cover different production needs

| If your goal is to… | Consider | What changes |
|---|---|---|
| Edit and reuse a motion | [Negi Standard](https://www.negi.dance/) | Free for one character per scene. Its timeline lets you set poses at different times, save the scene and export a VMD animation. Multiple actors require Premium. |
| Create an original anime character | [VRoid Studio](https://vroid.com/en/studio) | Free downloadable editor for faces, hair, clothing and proportions. Exports a reusable VRM character. ModBoo does not list direct VRM support. |
| Add a skeleton and movements to a humanoid | [Adobe Mixamo](https://helpx.adobe.com/creative-cloud/faq/mixamo-faq.html) | Free with an Adobe ID. Requires uploading your model. You can download the rigged result. [Unusual shapes and large accessories](https://helpx.adobe.com/creative-cloud/help/mixamo-rigging-animation.html) can cause problems. |

For the narrower task of designing Silver Palace hosiery, [Silk & Shade](https://silverpalacetools.com/silk-shade) advertises an editor for 11 characters and a texture package for its companion application. Pricing was unclear. These comparisons reflect documented capabilities. No identical-character quality test was performed.

## Conclusion

For **aRigStudio**, the most promising idea is to make a correction easy to see and easy to keep. Start an original character in a well-lit scene, play a short turn, freeze it, let the user pull a wrist into place and instantly replay the surrounding movement. Give the user separate choices to save the picture, save that pose or keep the correction in the animation. Each choice should say exactly what will survive reopening the project.

The most revealing evaluation would use a three-second turn with loose clothing on an original character. Watch it from the front and side, pause where the hand crosses the coat, correct the wrist and replay. Then reopen the result in the intended production tool and try moving the wrist one more time. That final adjustment is the clearest way to tell whether the artist still controls the performance.
