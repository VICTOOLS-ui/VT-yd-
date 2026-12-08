// FlameEdge 1.0 火焰动态描边 Shader（URP Unlit / Transparent）
// 参考图效果：主体去色（黑白）+ 剪影外侧一圈实心黄边 + 向外参差舔舐的火舌。
// 原理：
//   1. 距离场：12 方向 × 6 圈采样主纹理 Alpha，计算当前像素到剪影轮廓的距离（UV 空间）。
//      主体外像素测到最近不透明像素的距离，主体内像素测到最近透明像素的距离。
//   2. 火舌：噪声纵向拉伸 + 向上滚动，噪声越大火焰伸得越远，形成参差火舌。
//   3. 合成：主体去色 + 对比度 + 边缘压暗，火焰为 HDR 黄色便于 Bloom。
Shader "Custom/FlameEdge_Transparent"
{
    Properties
    {
        _BaseMap ("Main Texture", 2D) = "white" {}
        _NoiseTex ("Noise Texture", 2D) = "white" {}
        [HDR] _FlameColor ("Flame Color", Color) = (1.8, 1.35, 0.02, 1)
        _FlameWidth ("Flame Width", Range(0.005, 0.5)) = 0.108
        _FlameTongue ("Flame Tongue", Range(0.0, 3.0)) = 0.26
        _InnerLick ("Inner Lick", Range(0.0, 0.3)) = 0.023
        _Glow ("Outer Glow", Range(0.0, 1.0)) = 0
        _FlameSpeed ("Flame Speed (X,Y)", Vector) = (-2.1, -6.95, 0, 0)
        _NoiseScale ("Noise Scale", Range(1.0, 80.0)) = 8.9
        _NoiseStretch ("Noise Stretch Y", Range(0.2, 8.0)) = 2.9
        _NoiseTexInfluence ("Noise Tex Influence", Range(0.0, 1.0)) = 0.511
        _Softness ("Edge Softness", Range(0.001, 0.2)) = 0.0617
        _AlphaThreshold ("Alpha Threshold", Range(0.0, 1.0)) = 0.904
        _Grayscale ("Grayscale Subject", Range(0, 1)) = 0
        _Contrast ("Subject Contrast", Range(0.5, 2.5)) = 1.733
        _Brightness ("Subject Brightness", Range(0.0, 2.0)) = 0.893
        _RimDarken ("Rim Darken", Range(0.0, 1.0)) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Unlit"
            "IgnoreProjector" = "True"
        }

        Blend SrcAlpha OneMinusSrcAlpha
        Cull Back
        ZWrite Off

        Pass
        {
            Name "FlameEdge"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM

            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            // SRP Batcher 兼容
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #define FLAME_DIRS 12
            #define FLAME_RINGS 6

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_NoiseTex);
            SAMPLER(sampler_NoiseTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _NoiseTex_ST;
                float4 _FlameColor;
                float4 _FlameSpeed;
                float _FlameWidth;
                float _FlameTongue;
                float _InnerLick;
                float _Glow;
                float _NoiseScale;
                float _NoiseStretch;
                float _NoiseTexInfluence;
                float _Softness;
                float _AlphaThreshold;
                float _Grayscale;
                float _Contrast;
                float _Brightness;
                float _RimDarken;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            // ---- 噪声工具 ----
            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 345.45));
                p += dot(p, p + 34.345);
                return frac(p.x * p.y);
            }

            float vnoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = hash21(i);
                float b = hash21(i + float2(1.0, 0.0));
                float c = hash21(i + float2(0.0, 1.0));
                float d = hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float fbm(float2 p)
            {
                float v = 0.0;
                float amp = 0.5;
                for (int i = 0; i < 3; i++)
                {
                    v += amp * vnoise(p);
                    p = p * 2.03 + 11.7;
                    amp *= 0.5;
                }
                return v / 0.875;
            }

            // 火焰可能的最大延伸距离（决定采样范围）
            float MaxReach()
            {
                return _FlameWidth * (0.30 + 1.30 * _FlameTongue) * 1.28;
            }

            // 采样环半径：靠近轮廓处更密（几何分布）
            float RingRadius(int j)
            {
                float t = (float)j / (float)(FLAME_RINGS - 1);
                return MaxReach() * (0.08 + 0.92 * pow(t, 1.6));
            }

            // 计算当前像素到“轮廓线”的距离（UV 空间）
            // 若像素在主体外：返回到最近不透明像素的距离
            // 若像素在主体内：返回到最近透明像素的距离
            float DistanceToEdge(float2 uv, bool selfOpaque)
            {
                float best = 1e5;
                // 逐像素旋转采样方向，消除 12 方向量化造成的台阶感
                float jitter = (hash21(floor(uv * 1024.0)) - 0.5) * (6.2831853 / float(FLAME_DIRS)) * 0.9;
                for (int k = 0; k < FLAME_DIRS; k++)
                {
                    float ang = (float(k) + 0.5) * 6.2831853 / float(FLAME_DIRS) + jitter;
                    float2 dir = float2(cos(ang), sin(ang));
                    float prevR = 0.0;
                    for (int j = 0; j < FLAME_RINGS; j++)
                    {
                        float r = RingRadius(j);
                        float a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv + dir * r).a;
                        bool cross = selfOpaque ? (a <= _AlphaThreshold) : (a > _AlphaThreshold);
                        if (cross)
                        {
                            float d = (j == 0) ? r * 0.5 : (prevR + r) * 0.5;
                            best = min(best, d);
                            break;
                        }
                        prevR = r;
                    }
                }
                return best;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                float2 uvMain = input.uv * _BaseMap_ST.xy + _BaseMap_ST.zw;
                float4 mainCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvMain);
                float selfA = mainCol.a;
                bool selfOpaque = selfA > _AlphaThreshold;

                // ---- 主体配色：去色 + 对比度/亮度 ----
                float gray = dot(mainCol.rgb, float3(0.299, 0.587, 0.114));
                float3 subjectColor = lerp(mainCol.rgb, float3(gray, gray, gray), _Grayscale);
                subjectColor = (subjectColor - 0.5) * _Contrast + 0.5;
                subjectColor *= _Brightness;

                // ---- 到轮廓的距离 ----
                float dist = DistanceToEdge(uvMain, selfOpaque);

                // ---- 火焰噪声：纵向拉伸 + 向上滚动，形成火舌 ----
                float2 nUV = input.uv * float2(_NoiseScale, _NoiseScale * _NoiseStretch);
                nUV += _Time.y * _FlameSpeed.xy * float2(0.35, 0.55);
                float tongue = fbm(nUV);
                float2 noiseUV = input.uv * _NoiseTex_ST.xy + _NoiseTex_ST.zw;
                noiseUV = noiseUV * (_NoiseScale * 0.08) + _Time.y * _FlameSpeed.xy * 0.05;
                float texNoise = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, noiseUV).r;
                float detail = fbm(nUV * 3.3 + 5.1);
                detail = saturate(detail + (texNoise - 0.5) * _NoiseTexInfluence);

                // 火舌长度：噪声越大，火焰伸得越远
                float reach = _FlameWidth * (0.30 + _FlameTongue * tongue * 1.30) * (0.72 + 0.56 * detail);

                // ---- 火焰遮罩 ----
                float soft = max(_Softness, 0.0005);
                float flameOut = 0.0;
                float flameIn = 0.0;

                if (!selfOpaque)
                {
                    // 主体外：到轮廓越近越“热”，配合噪声形成参差火舌
                    flameOut = saturate((reach - dist) / soft);
                }
                else
                {
                    // 主体内：少量向内舔舐（覆盖在角色上，如头顶火苗）
                    float innerReach = _InnerLick * (0.25 + 1.4 * tongue);
                    flameIn = saturate((innerReach - dist) / soft);
                }

                float flameMask = max(flameOut, flameIn);

                // 外侧余辉（很淡，只是让轮廓不生硬）
                float glow = _Glow * saturate((reach * 2.2 - dist) / max(reach, 1e-4)) * (1.0 - flameMask);

                // ---- 主体边缘压暗，让黄色更突出 ----
                float rim = saturate(1.0 - dist / max(_FlameWidth * 1.6, 1e-4));
                subjectColor *= lerp(1.0, 1.0 - _RimDarken, rim);

                // ---- 颜色合成 ----
                float3 flameRGB = _FlameColor.rgb * (0.85 + 0.35 * tongue);
                float3 finalRGB = lerp(subjectColor, flameRGB, flameMask);
                finalRGB += _FlameColor.rgb * glow * 0.35;

                float finalAlpha = max(selfA, max(flameMask, glow * 0.35));

                return half4(finalRGB, finalAlpha);
            }
            ENDHLSL
        }
    }
    CustomEditor "FlameEdge_TransparentGUI"
}
