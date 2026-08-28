// Screen-space outline for HexaGlide.
//
// Meant to be driven by URP's built-in "Full Screen Pass Renderer Feature" (Unity 6),
// so it needs no C# and nothing in the scene is duplicated - the outline is found by
// looking at the depth and normal buffers, not by drawing the model a second time.
//
// Renderer setup (Assets/Settings/*_Renderer.asset, in the Inspector):
//   Add Renderer Feature > Full Screen Pass Renderer Feature
//     Pass Material   = Assets/Art/Material/OutlineFullscreen.mat
//     Injection Point = Before Rendering Post Processing
//     Requirements    = Depth, Normal        <- both are required
//
// Edge detection is a Roberts cross over depth and normals. Depth catches silhouettes
// against whatever is behind them; normals catch creases where two faces meet at a
// similar depth. Either alone misses half the edges in this board.

Shader "HexaGlide/OutlineFullscreen"
{
    Properties
    {
        [HDR] _OutlineColor ("Outline Colour", Color) = (0.824, 0.816, 0.871, 1)
        _Thickness ("Thickness (pixels)", Range(0.5, 6)) = 1.2

        _DepthSensitivity ("Depth Sensitivity", Range(0, 200)) = 40
        _DepthBias ("Depth Bias", Range(0, 2)) = 0.6

        _NormalSensitivity ("Normal Sensitivity", Range(0, 8)) = 2.5
        _NormalBias ("Normal Bias", Range(0, 8)) = 3

        // Far-away pixels have huge depth deltas for the same real gap, which turns the
        // horizon into a solid slab of outline. This fades the depth term out with range.
        _MaxDistance ("Max Distance", Float) = 60
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
        }

        ZWrite Off
        ZTest Always
        Cull Off

        Pass
        {
            Name "HexOutline"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            // Core first: it pulls in GlobalSamplers.hlsl, which is where
            // sampler_LinearClamp and sampler_PointClamp actually come from.
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"
            // Blit.hlsl lives in CORE, not universal, and under Runtime/Utilities rather
            // than ShaderLibrary. It supplies Vert(), Attributes/Varyings and _BlitTexture.
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float4 _OutlineColor;
            float _Thickness;
            float _DepthSensitivity;
            float _DepthBias;
            float _NormalSensitivity;
            float _NormalBias;
            float _MaxDistance;

            // Eye-space depth at a UV, so comparisons are in world units rather than in
            // the very non-linear raw depth buffer.
            float EyeDepth(float2 uv)
            {
                return LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
            }

            half4 Frag(Varyings input) : SV_Target0
            {
                // Accounts for how XR platforms lay out texture arrays.
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord.xy;

                half4 sceneColor = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp,
                                                          uv, _BlitMipLevel);

                float2 texel = (1.0 / _ScreenParams.xy) * _Thickness;

                // Roberts cross: two diagonals rather than a full 3x3 Sobel. Half the
                // samples, and on a board of hard-edged tiles it reads the same.
                float2 uvTL = uv + float2(-texel.x,  texel.y);
                float2 uvTR = uv + float2( texel.x,  texel.y);
                float2 uvBL = uv + float2(-texel.x, -texel.y);
                float2 uvBR = uv + float2( texel.x, -texel.y);

                // ---- depth edges
                float dTL = EyeDepth(uvTL);
                float dTR = EyeDepth(uvTR);
                float dBL = EyeDepth(uvBL);
                float dBR = EyeDepth(uvBR);

                float depthDiff = length(float2(dBR - dTL, dBL - dTR));

                // Scale by depth so a 1cm step reads the same whether it is near or far,
                // then fade the whole term out beyond _MaxDistance.
                float centreDepth = EyeDepth(uv);
                depthDiff /= max(centreDepth, 1e-4);
                depthDiff *= _DepthSensitivity;
                depthDiff = pow(saturate(depthDiff), max(_DepthBias, 1e-4));
                depthDiff *= 1.0 - smoothstep(_MaxDistance * 0.75, _MaxDistance, centreDepth);

                // ---- normal edges
                float3 nTL = SampleSceneNormals(uvTL);
                float3 nTR = SampleSceneNormals(uvTR);
                float3 nBL = SampleSceneNormals(uvBL);
                float3 nBR = SampleSceneNormals(uvBR);

                float3 nd0 = nBR - nTL;
                float3 nd1 = nBL - nTR;
                float normalDiff = sqrt(dot(nd0, nd0) + dot(nd1, nd1));
                normalDiff *= _NormalSensitivity;
                normalDiff = pow(saturate(normalDiff), max(_NormalBias, 1e-4));

                float edge = saturate(max(depthDiff, normalDiff));

                return half4(lerp(sceneColor.rgb, _OutlineColor.rgb, edge * _OutlineColor.a),
                             sceneColor.a);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
