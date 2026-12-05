Shader "Material Lab/Thin ground cover"
{
    Properties
    {
        _MainTex ("Surface colour", 2D) = "white" {}
        _Normal ("Surface detail", 2D) = "bump" {}
        _SplatMap ("Compaction", 2D) = "black" {}
        _Depth ("Display depth in metres", Float) = 0.03
        _Sand ("Damp sand", Float) = 0
        _Weather ("Loose snow, sand and wetness", 2D) = "black" {}
        _DriftSky ("Directional sky fill on snow relief", Float) = 0
        _SurfaceRect ("Local extent in metres", Vector) = (-4,-4,8,8)
        _Waterline ("Shore reach", Float) = -5
    }
    SubShader {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass {
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_Normal); SAMPLER(sampler_Normal);
            TEXTURE2D(_SplatMap); SAMPLER(sampler_SplatMap);
            TEXTURE2D(_Weather); SAMPLER(sampler_Weather);
            CBUFFER_START(UnityPerMaterial)
            float4 _SplatMap_TexelSize, _SurfaceRect;
            float _Depth, _Sand, _Waterline, _DriftSky;
            CBUFFER_END
            struct Input { float3 pos:POSITION; float2 uv:TEXCOORD0; float3 n:NORMAL; };
            struct Output { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float3 world:TEXCOORD1; float3 bedNormal:TEXCOORD2; float bedY:TEXCOORD3; };
            float depthAt(float2 uv) { return SAMPLE_TEXTURE2D_LOD(_SplatMap,sampler_SplatMap,uv,0).r; }
            float4 stateAt(float2 uv){return SAMPLE_TEXTURE2D_LOD(_Weather,sampler_Weather,uv,0);}
            float looseDepth(float4 state){return lerp(state.r,state.g,_Sand)*.1275;}
            float surfaceOffset(float2 uv){return looseDepth(stateAt(uv))*(1-depthAt(uv)*(_Depth/.03))-.03;}
            Output Vert(Input v) {
                Output o;
                o.bedY=v.pos.y;o.bedNormal=v.n;v.pos.y+=surfaceOffset(v.uv);
                o.world = TransformObjectToWorld(v.pos);
                o.pos = TransformWorldToHClip(o.world); o.uv=v.uv; return o;
            }
            half4 Frag(Output i):SV_Target {
                float2 stepUV = _SplatMap_TexelSize.xy;
                float d = depthAt(i.uv);
                float2 slope = -float2(surfaceOffset(i.uv+float2(stepUV.x,0))-surfaceOffset(i.uv-float2(stepUV.x,0)),
                                      surfaceOffset(i.uv+float2(0,stepUV.y))-surfaceOffset(i.uv-float2(0,stepUV.y)))/(2*_SurfaceRect.zw*stepUV);
                float2 local=_SurfaceRect.xy+i.uv*_SurfaceRect.zw;
                float2 uv = local * .58;
                half detail = dot(SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,uv).rgb,half3(.25,.55,.20));
                half2 grain = UnpackNormal(SAMPLE_TEXTURE2D(_Normal,sampler_Normal,uv)).xy;
                half3 normal = normalize(i.bedNormal+float3(slope.x,0,slope.y) + float3(grain.x,0,grain.y)*lerp(.20,.065,d));
                half3 loose = lerp(half3(.86,.92,.98),half3(.67,.52,.36),_Sand);
                half3 pressed = lerp(half3(.53,.67,.79),half3(.35,.25,.19),_Sand);
                half3 colour = lerp(loose,pressed,smoothstep(0,1,d)) * lerp(.83,1.08,detail);
                float4 state=stateAt(i.uv);
                float remaining=looseDepth(state);
                colour=lerp(half3(.31,.31,.29)*lerp(.72,1.12,detail),colour,smoothstep(.003,.026,remaining));
                float wet=state.b*_Sand;
                colour*=lerp(half3(1,1,1),half3(.51,.60,.68),wet);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world));
                half diffuse = saturate(dot(normal,sun.direction)) * sun.shadowAttenuation;
                half3 lit=colour*(half3(.56,.62,.69)+sun.color*diffuse*.58);
                // Directional skylight makes the measured slope legible even in the unlit paper world.
                half skySlope=clamp(dot(normalize(half3(slope.x,1,slope.y)),half3(.48,0,-.88)),-.43,.43);
                lit+=_DriftSky*colour*(half3(.10,.10,.08)+skySlope*half3(.87,.84,.75));
                half3 view=normalize(GetWorldSpaceViewDir(i.world));
                lit+=wet*.23*pow(saturate(dot(normal,normalize(view+sun.direction))),22);
                float shore=local.y+.095*sin(local.x*2.15)+.042*sin(local.x*5.1)+i.bedY*1.1;
                float water=(_Waterline-shore);
                float drift=local.x*3.4+sin(local.x*8.1+local.y*4.3)*.45;
                float ripple=sin(shore*45+drift+_Time.y*2.2)*.50+
                    sin(shore*71-local.x*9.2+_Time.y*2.9)*.25+sin(dot(local,float2(16,33))-_Time.y)*.25;
                half3 wash=lerp(lit*.87+half3(.055,.11,.12),half3(.21,.46,.50),smoothstep(0,.9,water));
                wash+=.022*ripple+.16*pow(1-saturate(dot(normal,view)),3);
                float foam=(1-smoothstep(.002,.026,abs(water-.011-ripple*.014))) * (.41+.24*sin(local.x*29+drift));
                return half4(lerp(lit,lerp(wash,half3(.92,.97,.95),foam),_Sand*step(-4.9999,_Waterline)*smoothstep(-.01,.008,water)),1);
            }
            ENDHLSL
        }
    }
}
