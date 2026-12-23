// The parts of the anime look that both of Unity's render pipelines share. The including pass
// has already loaded its pipeline's own files and defined ARIG_MAIN_LIGHT and the ARIG_ transforms.
#include "aRigAnime.hlsl"

// The same list in every pass, which Unity's SRP Batcher asks for.
CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST, _BaseFactor;
    float4 _KeyDir, _KeyColor, _RimDir, _RimColor, _Ambient, _SkyColor, _BounceColor, _InkColor, _Brightness;
    float _RimStrength, _ShadowDepth, _HairSheen, _SkinGlow, _Bounce, _Reflections, _Soft;
    float _FollowSceneLight, _SceneLightColor, _ReceiveShadows;
    float _Row, _HasRows, _Cutoff, _UseCutoff, _Opaque, _InkOn, _InkWidth, _InkMax;
    float _Cull, _SrcBlend, _DstBlend, _ZWrite, _StencilRef;
CBUFFER_END
Texture2D _BaseMap; SamplerState sampler_BaseMap;
Texture2D<float4> _LookTable;

struct ARigVertex
{
    float4 position : POSITION;
    float3 normal : NORMAL;
    float2 uv : TEXCOORD0;
    float2 row : TEXCOORD1;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct ARigPoint
{
    float4 position : SV_POSITION;
    float2 uv : TEXCOORD0;
    nointerpolation float row : TEXCOORD1;
    float3 normal : TEXCOORD2;
    float3 world : TEXCOORD3;
    float fog : TEXCOORD4;
    UNITY_VERTEX_OUTPUT_STEREO
};

ARigStyle ARigRow(float row)
{
    int y = (int)(row + 0.5);
    #define ARIG_CELL(x) _LookTable.Load(int3(x, y, 0))
    return ARigDecode(ARIG_CELL(0), ARIG_CELL(1), ARIG_CELL(2), ARIG_CELL(3), ARIG_CELL(4), ARIG_CELL(5), ARIG_CELL(6), ARIG_CELL(7), ARIG_CELL(8), ARIG_CELL(9));
}

ARigPoint ARigVert(ARigVertex v)
{
    ARigPoint o;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    o.world = ARIG_TO_WORLD(v.position.xyz);
    o.normal = ARIG_NORMAL_TO_WORLD(v.normal);
    o.position = ARIG_TO_CLIP(o.world);
    o.uv = v.uv;
    o.row = _HasRows > 0.5 ? v.row.x : _Row;
    o.fog = ARIG_FOG(o.position.z);
    return o;
}

// Brows show through hair that is at most this far in front of them, in metres, as in the editor.
static const float ARigHairReach = 0.095;

ARigPoint ARigThroughHairVert(ARigVertex v)
{
    ARigPoint o = ARigVert(v);
    float3 back = unity_OrthoParams.w > 0.5 ? float3(UNITY_MATRIX_V._m20, UNITY_MATRIX_V._m21, UNITY_MATRIX_V._m22) : normalize(_WorldSpaceCameraPos - o.world);
    o.position = ARIG_TO_CLIP(o.world + back * ARigHairReach);
    return o;
}

// The outline is a slightly larger copy of the character, seen from inside.
ARigPoint ARigInkVert(ARigVertex v)
{
    ARigPoint o = ARigVert(v);
    // Width is in pixels of a 1080-line picture, so the line stays as thin up close as far away,
    // up to a limit that keeps distant characters from turning into ink.
    float pixel = 2.0 * o.position.w / (abs(UNITY_MATRIX_P._m11) * 1080.0);
    o.world += normalize(o.normal) * min(_InkWidth * pixel, _InkMax);
    o.position = ARIG_TO_CLIP(o.world);
    return o;
}

// Surface colour as the eye sees it, with opacity.
float4 ARigSurface(float2 uv)
{
    float4 c = _BaseMap.Sample(sampler_BaseMap, uv);
    #ifdef UNITY_COLORSPACE_GAMMA
    c.rgb = ARigToLinear(c.rgb);
    #endif
    c *= _BaseFactor;
    if (_UseCutoff > 0.5) { clip(c.a - _Cutoff); }
    if (_Opaque > 0.5) c.a = 1.0;
    return float4(ARigToDisplay(c.rgb), c.a);
}

float4 ARigFinish(float3 display, float alpha, ARigStyle mat, float fog)
{
    display *= _Brightness.rgb;
    #ifdef UNITY_COLORSPACE_GAMMA
    return float4(ARIG_MIX_FOG(display, fog), _Opaque > 0.5 ? alpha : ARigOpacity(alpha, display, mat, false));
    #else
    return float4(ARIG_MIX_FOG(ARigToLinear(display), fog), _Opaque > 0.5 ? alpha : ARigOpacity(alpha, display, mat, true));
    #endif
}

float3 ARigToView(float3 world) { return normalize(mul((float3x3)UNITY_MATRIX_V, world)); }

float4 ARigLit(ARigPoint i, bool front, out ARigStyle mat, out float3 n)
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    float4 surface = ARigSurface(i.uv);
    mat = ARigRow(i.row);
    n = ARigToView(front ? i.normal : -i.normal);
    float3 view = unity_OrthoParams.w > 0.5 ? float3(0, 0, 1) : ARigToView(_WorldSpaceCameraPos - i.world);

    float3 sun, sunColor; float shadow;
    ARIG_MAIN_LIGHT(i.world, sun, sunColor, shadow);
    ARigLight l;
    // Without a sun in the scene its colour is black, and the editor's own light is used.
    bool follow = _FollowSceneLight > 0.5 && dot(sun, sun) > 0.01 && dot(sunColor, 1.0) > 0.0001;
    l.keyDir = follow ? ARigToView(sun) : normalize(_KeyDir.xyz);
    l.lit = follow ? lerp(1.0, shadow, _ReceiveShadows) : 1.0;
    float3 tint = follow ? lerp(1.0, saturate(ARIG_LIGHT_TO_DISPLAY(sunColor)), _SceneLightColor) : 1.0;
    l.keyColor = _KeyColor.rgb * tint; l.rimDir = normalize(_RimDir.xyz); l.rimColor = _RimColor.rgb * tint; l.rimStrength = _RimStrength;
    l.ambient = _Ambient.rgb * tint; l.shadowDepth = _ShadowDepth; l.skyColor = _SkyColor.rgb * tint; l.bounceColor = _BounceColor.rgb * tint;
    l.hairSheen = _HairSheen; l.sss = _SkinGlow; l.bounce = _Bounce; l.environment = _Reflections; l.soft = _Soft;
    float3 glow;
    // The hair's fine pattern was made for pictures whose top is 0; Unity's glTF importer turns them over.
    return float4(ARigShade(surface.rgb, n, view, float2(i.uv.x, 1.0 - i.uv.y), mat, l, glow), surface.a);
}

float4 ARigFrag(ARigPoint i, bool front : SV_IsFrontFace) : SV_Target
{
    ARigStyle mat; float3 n;
    float4 c = ARigLit(i, front, mat, n);
    return ARigFinish(c.rgb, c.a, mat, i.fog);
}

// Brows and lashes, drawn once more and fainter where hair covers them.
float4 ARigThroughHairFrag(ARigPoint i, bool front : SV_IsFrontFace) : SV_Target
{
    ARigStyle mat; float3 n;
    float4 c = ARigLit(i, front, mat, n);
    clip(min(mat.overHairAlpha - 0.01, n.z - 0.05));
    return ARigFinish(c.rgb, c.a * mat.overHairAlpha, mat, i.fog);
}

float4 ARigInkFrag(ARigPoint i) : SV_Target
{
    ARigStyle mat = ARigRow(i.row);
    clip(min(min(_InkOn, mat.outline), _Opaque) - 0.5);
    return ARigFinish(ARigInk(ARigSurface(i.uv).rgb, _InkColor.rgb, mat), 1.0, mat, i.fog);
}

float4 ARigDepthFrag(ARigPoint i) : SV_Target
{
    ARigSurface(i.uv);
    return 0;
}

float4 ARigDepthNormalsFrag(ARigPoint i, bool front : SV_IsFrontFace) : SV_Target
{
    ARigSurface(i.uv);
    return float4(normalize(front ? i.normal : -i.normal), 0);
}
