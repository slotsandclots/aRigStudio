// aRigStudio's anime look for Unity. The colours come from aRigAnime.hlsl, a copy of the editor's
// own shading. Works in the Universal Render Pipeline and the Built-in one. The script in Editor
// sets everything up when a character's GLB is imported.
Shader "aRigStudio/Anime"
{
    Properties
    {
        [Header(Light)]
        [Toggle] _FollowSceneLight ("Light from the scene's sun", Float) = 1
        _SceneLightColor ("Take on the sun's colour", Range(0, 1)) = 0
        _ReceiveShadows ("Shadows from the scene, its own included", Range(0, 1)) = 0
        _Brightness ("Brightness", Vector) = (1, 1, 1, 1)
        _ShadowDepth ("How light the shaded side is", Range(0.4, 0.9)) = 0.76
        _RimStrength ("Bright edge", Range(0, 2)) = 1
        [Header(Style)]
        [Toggle] _Soft ("Soft painted look", Float) = 0
        _HairSheen ("Hair sheen", Range(0, 1)) = 0
        _SkinGlow ("Skin glow", Range(0, 1.2)) = 0
        _Bounce ("Bounced light", Range(0, 1.5)) = 0
        _Reflections ("Reflections", Range(0, 1.5)) = 0
        [Header(Outline)]
        [Toggle] _InkOn ("Outline", Float) = 1
        _InkWidth ("Width in pixels at 1080p", Range(0, 4)) = 1
        _InkMax ("Widest, in metres", Range(0, 0.02)) = 0.006
        [Header(From the exported file)]
        _InkColor ("Ink colour", Vector) = (0.1, 0.08, 0.13, 1)
        _KeyDir ("Editor light direction", Vector) = (-0.4, 0.56, 0.72, 0)
        _KeyColor ("Light colour", Vector) = (0.99, 0.98, 0.97, 1)
        _RimDir ("Edge light direction", Vector) = (0.65, 0.35, -0.67, 0)
        _RimColor ("Edge light colour", Vector) = (0.9, 0.96, 1.06, 1)
        _Ambient ("Shaded side colour", Vector) = (0.92, 0.91, 0.96, 1)
        _SkyColor ("Sky colour", Vector) = (0.88, 0.93, 1.04, 1)
        _BounceColor ("Ground colour", Vector) = (0.8, 0.74, 0.78, 1)
        _BaseMap ("Picture", 2D) = "white" {}
        _BaseFactor ("Picture tint", Vector) = (1, 1, 1, 1)
        [NoScaleOffset] _LookTable ("Look table", 2D) = "black" {}
        _Row ("Look table row", Float) = 0
        [Toggle] _HasRows ("Rows are on the mesh", Float) = 1
        _Cutoff ("Cut-out level", Range(0, 1)) = 0.5
        [HideInInspector] _UseCutoff ("", Float) = 0
        [HideInInspector] _Opaque ("", Float) = 1
        [HideInInspector] _Cull ("", Float) = 2
        [HideInInspector] _SrcBlend ("", Float) = 1
        [HideInInspector] _DstBlend ("", Float) = 0
        [HideInInspector] _ZWrite ("", Float) = 1
        [HideInInspector] _StencilRef ("", Float) = 0
    }

    SubShader
    {
        PackageRequirements { "com.unity.render-pipelines.universal" }
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Look"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull [_Cull]
            Blend [_SrcBlend] [_DstBlend], One OneMinusSrcAlpha
            ZWrite [_ZWrite]
            // Marks where hair is in front, for the pass that lets brows show through.
            Stencil { Ref [_StencilRef] WriteMask 8 Pass Replace }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ARigVert
            #pragma fragment ARigFrag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #include "aRigAnimeURP.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Front
            ZWrite [_ZWrite]
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ARigInkVert
            #pragma fragment ARigInkFrag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "aRigAnimeURP.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "ThroughHair"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            // Drawn a little nearer to the camera than it is, so only hair close in front lets it through.
            ZTest LEqual
            Stencil { Ref 8 ReadMask 8 Comp Equal }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ARigThroughHairVert
            #pragma fragment ARigThroughHairFrag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "aRigAnimeURP.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            Cull [_Cull]
            ColorMask 0
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowVert
            #pragma fragment ARigDepthFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "aRigAnimeURP.hlsl"
            float3 _LightDirection, _LightPosition;
            ARigPoint ShadowVert(ARigVertex v)
            {
                ARigPoint o = ARigVert(v);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 towards = normalize(_LightPosition - o.world);
                #else
                float3 towards = _LightDirection;
                #endif
                o.position = TransformWorldToHClip(ApplyShadowBias(o.world, o.normal, towards));
                #if UNITY_REVERSED_Z
                o.position.z = min(o.position.z, UNITY_NEAR_CLIP_VALUE * o.position.w);
                #else
                o.position.z = max(o.position.z, UNITY_NEAR_CLIP_VALUE * o.position.w);
                #endif
                return o;
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            Cull [_Cull]
            ColorMask R
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ARigVert
            #pragma fragment ARigDepthFrag
            #pragma multi_compile_instancing
            #include "aRigAnimeURP.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormalsOnly" }
            Cull [_Cull]
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ARigVert
            #pragma fragment ARigDepthNormalsFrag
            #pragma multi_compile_instancing
            #include "aRigAnimeURP.hlsl"
            ENDHLSL
        }
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Look"
            Tags { "LightMode" = "ForwardBase" }
            Cull [_Cull]
            Blend [_SrcBlend] [_DstBlend], One OneMinusSrcAlpha
            ZWrite [_ZWrite]
            // Marks where hair is in front, for the pass that lets brows show through.
            Stencil { Ref [_StencilRef] WriteMask 8 Pass Replace }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ARigVert
            #pragma fragment ARigFrag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "aRigAnimeBuiltIn.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "Always" }
            Cull Front
            ZWrite [_ZWrite]
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ARigInkVert
            #pragma fragment ARigInkFrag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "aRigAnimeBuiltIn.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "ThroughHair"
            Tags { "LightMode" = "ForwardBase" }
            Cull [_Cull]
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            // Drawn a little nearer to the camera than it is, so only hair close in front lets it through.
            ZTest LEqual
            Stencil { Ref 8 ReadMask 8 Comp Equal }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ARigThroughHairVert
            #pragma fragment ARigThroughHairFrag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "aRigAnimeBuiltIn.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            Cull [_Cull]
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowVert
            #pragma fragment ARigDepthFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_shadowcaster
            #include "aRigAnimeBuiltIn.hlsl"
            ARigPoint ShadowVert(ARigVertex v)
            {
                ARigPoint o = ARigVert(v);
                o.position = UnityApplyLinearShadowBias(UnityClipSpaceShadowCasterPos(v.position, v.normal));
                return o;
            }
            ENDHLSL
        }
    }
}
