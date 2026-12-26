// What the anime look needs from Unity's Built-in Render Pipeline.
#include "UnityCG.cginc"
#include "UnityLightingCommon.cginc"

#ifndef CBUFFER_START
#define CBUFFER_START(name) cbuffer name {
#define CBUFFER_END };
#endif

#define ARIG_TO_WORLD(p) mul(unity_ObjectToWorld, float4(p, 1.0)).xyz
#define ARIG_NORMAL_TO_WORLD(n) UnityObjectToWorldNormal(n)
#define ARIG_TO_CLIP(p) UnityWorldToClipPos(p)
#ifdef UNITY_COLORSPACE_GAMMA
#define ARIG_LIGHT_TO_DISPLAY(c) (c)
#else
#define ARIG_LIGHT_TO_DISPLAY(c) ARigToDisplay(c)
#endif

float ARigFog(float z)
{
    #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
    UNITY_CALC_FOG_FACTOR_RAW(UNITY_Z_0_FAR_FROM_CLIPSPACE(z));
    return saturate(unityFogFactor);
    #else
    return 1.0;
    #endif
}
#define ARIG_FOG(z) ARigFog(z)
#define ARIG_MIX_FOG(color, fog) lerp(unity_FogColor.rgb, color, fog)

// Shadows of other things are left out here; the Universal Render Pipeline has them.
void ARigMainLight(float3 world, out float3 direction, out float3 color, out float shadow)
{
    direction = _WorldSpaceLightPos0.w < 0.5 ? _WorldSpaceLightPos0.xyz : 0.0;
    color = _LightColor0.rgb; shadow = 1.0;
}
#define ARIG_MAIN_LIGHT ARigMainLight

#include "aRigAnimeUnity.hlsl"
