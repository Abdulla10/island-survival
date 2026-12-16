// Animated ocean: Gerstner-style vertex waves, depth-free shoreline foam by distance from the island,
// fresnel sky reflection and sun specular. Tuned for mobile (no extra render textures).
Shader "IslandSurvival/Ocean"
{
    Properties
    {
        _DeepColor ("Deep", Color) = (0.02,0.20,0.32,1)
        _ShallowColor ("Shallow", Color) = (0.10,0.55,0.60,1)
        _SkyColor ("Sky Reflection", Color) = (0.62,0.78,0.92,1)
        _WaveHeight ("Wave Height", Float) = 0.45
        _WaveSpeed ("Wave Speed", Float) = 0.9
        _IslandRadius ("Island Radius", Float) = 95
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent-10" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "OceanForward"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _DeepColor; half4 _ShallowColor; half4 _SkyColor;
                float _WaveHeight; float _WaveSpeed; float _IslandRadius;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; half fog : TEXCOORD2; };

            float3 Gerstner(float2 dir, float steep, float wl, float3 p, float t, inout float3 tangent, inout float3 binormal)
            {
                float k = 2 * PI / wl;
                float c = sqrt(9.8 / k);
                float2 d = normalize(dir);
                float f = k * (dot(d, p.xz) - c * t);
                float a = steep / k;
                tangent += float3(-d.x * d.x * (steep * sin(f)), d.x * (steep * cos(f)), -d.x * d.y * (steep * sin(f)));
                binormal += float3(-d.x * d.y * (steep * sin(f)), d.y * (steep * cos(f)), -d.y * d.y * (steep * sin(f)));
                return float3(d.x * (a * cos(f)), a * sin(f), d.y * (a * cos(f)));
            }

            Varyings vert (Attributes i)
            {
                Varyings o;
                float3 p = TransformObjectToWorld(i.positionOS.xyz);
                float t = _Time.y * _WaveSpeed;
                float3 tangent = float3(1,0,0), binormal = float3(0,0,1);
                float atten = saturate(length(p.xz) / _IslandRadius - 0.55); // calmer near the coast
                float3 off = Gerstner(float2(1,0.3), 0.18, 26, p, t, tangent, binormal)
                           + Gerstner(float2(-0.4,1), 0.14, 15, p, t, tangent, binormal)
                           + Gerstner(float2(0.7,-0.8), 0.10, 8, p, t, tangent, binormal);
                p += off * _WaveHeight * 2 * (0.35 + atten);
                o.positionWS = p;
                o.normalWS = normalize(cross(binormal, tangent));
                o.positionCS = TransformWorldToHClip(p);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                Light light = GetMainLight();
                float3 n = normalize(i.normalWS);
                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                float dist = length(i.positionWS.xz);
                float shore = saturate(1 - (dist - _IslandRadius * 0.62) / (_IslandRadius * 0.45));
                half3 water = lerp(_DeepColor.rgb, _ShallowColor.rgb, shore);
                float fresnel = pow(1 - saturate(dot(n, v)), 4);
                half3 col = lerp(water * (0.55 + 0.45 * saturate(dot(n, light.direction))), _SkyColor.rgb, fresnel * 0.6);
                float3 h = normalize(light.direction + v);
                col += light.color * pow(saturate(dot(n, h)), 180) * 1.4;
                float foamBand = saturate(1 - abs(dist - _IslandRadius * 0.66) / 2.5);
                float foam = foamBand * (0.6 + 0.4 * sin(_Time.y * 1.7 + dist * 0.9));
                col = lerp(col, half3(0.95,0.97,1), saturate(foam) * 0.65);
                col = MixFog(col, i.fog);
                return half4(col, lerp(0.86, 0.97, fresnel));
            }
            ENDHLSL
        }
    }
}
