// What the anime look needs from the Universal Render Pipeline.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

#define ARIG_TO_WORLD(p) TransformObjectToWorld(p)
#define ARIG_NORMAL_TO_WORLD(n) TransformObjectToWorldNormal(n)
#define ARIG_TO_CLIP(p) TransformWorldToHClip(p)
#define ARIG_LIGHT_TO_DISPLAY(c) ARigToDisplay(c)
#define ARIG_FOG(z) ComputeFogFactor(z)
#define ARIG_MIX_FOG(color, fog) MixFog(color, fog)

void ARigMainLight(float3 world, out float3 direction, out float3 color, out float shadow)
{
    Light sun = GetMainLight(TransformWorldToShadowCoord(world));
    direction = sun.direction; color = sun.color; shadow = sun.shadowAttenuation;
}
#define ARIG_MAIN_LIGHT ARigMainLight

#include "aRigAnimeUnity.hlsl"
