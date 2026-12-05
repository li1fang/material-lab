Shader "Material Lab/Snow on exposed faces"
{
    Properties { _MainTex ("Snow grain", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            struct Input { float3 pos:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; };
            struct Output { float4 pos:SV_POSITION; float3 ws:TEXCOORD0; float3 normal:TEXCOORD1; float2 uv:TEXCOORD2; };
            Output Vert(Input v)
            {
                Output o;
                o.ws=TransformObjectToWorld(v.pos); o.pos=TransformWorldToHClip(o.ws);
                o.normal=TransformObjectToWorldNormal(v.normal); o.uv=v.uv;
                return o;
            }
            half4 Frag(Output i):SV_Target
            {
                half detail=dot(SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv).rgb,half3(.25,.55,.20));
                Light sun=GetMainLight(TransformWorldToShadowCoord(i.ws));
                half diffuse=saturate(dot(normalize(i.normal),sun.direction))*sun.shadowAttenuation;
                half3 snow=half3(.86,.92,.98)*lerp(.85,1.07,detail);
                return half4(snow*(half3(.56,.62,.69)+sun.color*diffuse*.58),1);
            }
            ENDHLSL
        }
    }
}
