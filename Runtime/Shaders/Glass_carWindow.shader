// URP车窗玻璃Shader - 支持透明、菲涅尔反射、球形环境贴图
// Glass_carWindow 1.2 添加"Reflection Scale"参数，控制反射图的明显度
// Glass_carWindow 1.3 优化反射，添加反射贴图位移，添加GUI控制，Glass_carWindow添加Ramp渐变贴图，可用于模拟肥皂泡效果
// Glass_carWindow 1.4 添加顶点风动位移，可用于模拟树叶飘动、生物游动效果
// Glass_carWindow 1.5 修复三个菲涅尔参数失效：双面取 |dot(N,V)| 避免背面被钳成常数、
//                      高光真正应用菲涅尔增益、反射按菲涅尔混合
// Glass_carWindow 1.6 修复透明区域高光被"过渡"成透明：底色与高光分离，高光不再乘玻璃本体 alpha；同时减弱高光对菲涅尔的依赖（原 (fresnel+0.1) 在正对视角只剩 10%）
// Glass_carWindow 1.7 法线贴图游走：Offset.xy 作为游走方向（Offset 为 0 时静止），单次偏移采样实现整体平移

Shader "Custom/Glass_carWindow"
{
    Properties
    {
        [Header(Glass Properties)]
        // [Space(5)]
        [MainColor]_BaseColor ("Base Color", Color) = (0.8, 0.9, 1.0, 0.0)
        _Transparency ("Global Transparency", Range(0, 1)) = 1
        
        [Header(Specular)]
        // [Space(5)]
        _Smoothness ("Smoothness", Range(0.01, 1)) = 0.55
        _SpecularStrength ("Specular Strength", Range(0, 1)) = 0.5
        
        // [Header(Distortion)]
        // [Space(5)]
        [Toggle(_USENORMALMAP)] _UseNormalMap("Use Normal Map", Float) = 0
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0, 1)) = 0.5
        
        // [Header(Reflection)]
        // [Space(5)]
        [Toggle(_USEREFLECTION)] _UseReflection("Use Reflection Map", Float) = 1
        [NoScaleOffset]_SphericalReflectionMap ("Spherical Reflection Map", 2D) = "white" {}
        _ReflectionScale ("Reflection Scale", Range(0.1, 6.0)) = 1.2
        _ReflectionOffset ("Reflection Offset", Range(0, 1)) = 0.5
        _ReflectionBlur ("Max Reflection Blur", Range(0, 6)) = 5.0
        
        [Header(Fresnel)]
        _FresnelPower ("Fresnel Power", Range(0.1, 10)) = 2.5
        _FresnelBias ("Fresnel Bias", Range(0, 1)) = 0.12
        _FresnelScale ("Fresnel Scale", Range(0, 2)) = 1.0
        
        //         [Header(Fresnel Ramp)]
        // [Space(5)]
        [Toggle(_USEFRESNELRAMP)] _UseFresnelRamp("Use Fresnel Ramp", Float) = 0
        _FresnelRampTexture ("Fresnel Ramp Texture", 2D) = "white" {}
        _FresnelRampRow ("Fresnel Ramp Row", Range(0.01, 0.99)) = 0.99
        _FresnelRampIntensity ("Fresnel Ramp Intensity", Range(0, 2)) = 0.2

        // =============================================
        // 顶点风动位移（移植自 SyntyStudios/SciFiPlant）
        // 关闭 _USEVERTEXDISPLACEMENT 时整段代码被 shader_feature 剔除，零开销
        // =============================================
        // [Header(Vertex Wind Displacement)]
        [Toggle(_USEVERTEXDISPLACEMENT)] _UseVertexDisplacement("Use Vertex Wind Displacement", Float) = 0
        [NoScaleOffset] _Tree_NoiseTexture1 ("Wind Noise Texture (R, 可选)", 2D) = "white" {}
        _WindDirection ("Wind Direction (XYZ 方向, W 无效)", Vector) = (1, 0, 0, 0)
        _Big_WindAmount ("Big Wind Amount (振幅)", Float) = 0.1
        _Small_WindSpeed ("Small Wind Speed (时间速度)", Float) = 0.5
        _Small_Wave ("Small Wave (空间频率, 0=无变化)", Range(0.01, 10)) =  0.5

        // [Header(Render Settings)]
        // [Space(5)]
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull Mode", Float) = 2
        [Toggle] _ZWrite ("ZWrite", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }
        
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            
            // 使用预乘Alpha混合，让高光以叠加方式显示
            Blend One OneMinusSrcAlpha
            ZWrite [_ZWrite]
            Cull[_Cull]
            
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            
            #pragma shader_feature_local _USENORMALMAP
            #pragma shader_feature_local _USEREFLECTION
            #pragma shader_feature_local _USEFRESNELRAMP
            #pragma shader_feature_local _USEVERTEXDISPLACEMENT
            #pragma multi_compile_fog
            
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            // 纹理声明应该始终存在，不要放在条件编译中
            TEXTURE2D(_SphericalReflectionMap);
            SAMPLER(sampler_SphericalReflectionMap);
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);
            TEXTURE2D(_FresnelRampTexture);
            SAMPLER(sampler_FresnelRampTexture);
            // 顶点风动位移噪声贴图
            TEXTURE2D(_Tree_NoiseTexture1);
            SAMPLER(sampler_Tree_NoiseTexture1);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Transparency;
                half _Smoothness;
                half _SpecularStrength;
                half _FresnelPower;
                half _FresnelBias;
                half _FresnelScale;
                float4 _BumpMap_ST;
                half _BumpScale;
                half _ReflectionOffset;
                half _ReflectionScale;
                half _ReflectionBlur;
                float4 _FresnelRampTexture_ST;
                half _FresnelRampRow;
                half _FresnelRampIntensity;
                // 顶点风动位移参数
                half4 _WindDirection;
                half _Big_WindAmount;
                half _Small_WindSpeed;
                half _Small_Wave;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float3 viewDirWS : TEXCOORD3;
                half fogFactor : TEXCOORD4;
                
                #ifdef _USENORMALMAP
                float4 tangentWS : TEXCOORD5;
                #endif
            };

            // 快速球形UV映射（来自PBR_Mobile）
            #ifdef _USEREFLECTION
            float2 fastSphericalUV(float3 reflectionVector)
            {
                reflectionVector = normalize(reflectionVector);
                return float2(
                    reflectionVector.x / 4.01 + _ReflectionOffset,
                    reflectionVector.y / 4.01 + _ReflectionOffset
                );
            }
            // 采样球形反射贴图
            float3 SampleSphericalReflection(float3 reflectionVector, float blur)
            {
                float2 uv = fastSphericalUV(reflectionVector);
                float3 reflectionColor = SAMPLE_TEXTURE2D_LOD(_SphericalReflectionMap, sampler_SphericalReflectionMap, uv, blur).rgb;
                return reflectionColor;
            }
            #endif

            // 快速pow函数 - 使用exp2/log2避免梯度线
            half fastPow(half x, half n) {
                return exp2(n * log2(x));
            }

            // 计算菲涅尔效果
            float CalculateFresnel(float3 normalWS, float3 viewDirWS)
            {
                // 车窗是双面玻璃：从车内看时 dot(N,V) 为负，saturate 后恒为 0，
                // 会让 fresnel 变成 saturate(_FresnelBias + _FresnelScale)（通常=1），
                // 三个菲涅尔参数被完全钳死、滑动无效果。取绝对值后正反面都有正确梯度。
                float NdotV = abs(dot(normalWS, viewDirWS));
                float fresnel = _FresnelBias + _FresnelScale * fastPow(saturate(1.0 - NdotV), _FresnelPower);
                return saturate(fresnel);
            }
            #ifdef _USEFRESNELRAMP
            // 采样Fresnel Ramp纹理（使用固定的Fresnel计算）
            // normalWS: 世界空间法线
            // viewDirWS: 世界空间视角方向
            // rampRow: 0-1的行选择值，选择纹理的哪一行
            half3 SampleFresnelRamp(half3 normalWS, half3 viewDirWS, half rampRow)
            {
                // 使用固定的Fresnel计算（不受_FresnelPower等参数影响）
                // 标准Fresnel公式：fresnel = 1 - dot(N, V)
                half fresnelValue = saturate(dot(normalWS, viewDirWS));
                // half fresnelValue = 1.0 - rawFresnel; // 0=中心，1=边缘
                
                // 确保fresnelValue在[0,1]范围内，从左到右完整铺满
                fresnelValue = saturate(fastPow(fresnelValue,1.6));
                
                // 构建UV坐标
                // X轴：固定Fresnel值（从左到右：内到外，0-1完整范围）
                // Y轴：行选择（从下到上）
                half2 rampUV = half2(fresnelValue, rampRow);
                
                // 采样Ramp纹理
                half3 rampColor = SAMPLE_TEXTURE2D(_FresnelRampTexture, sampler_FresnelRampTexture, rampUV).rgb;
                
                return rampColor * _FresnelRampIntensity;
            }
            #endif

            // 玻璃高光 - 使用Phong反射模型（基于反射向量）
            // specular = lightColor * pow(saturate(dot(reflectDir, viewDir)), gloss)
            // 添加能量守恒：smoothness越高，高光越聚焦，能量越集中
            half3 FastSpecular(half3 normalWS, half3 lightDir, half3 viewDirWS, half3 lightColor, half shadowAttenuation, float fresnel)
            {
                // 计算光线的反射向量
                half3 reflectDir = reflect(-lightDir, normalWS);
                
                // 计算反射向量与视线方向的点积
                half RdotV = saturate(dot(reflectDir, viewDirWS));
                
                // 计算光泽度指数（smoothness³ * 512 + 2）
                half smoothnessCubed = _Smoothness * _Smoothness * _Smoothness;
                half gloss = smoothnessCubed * 256.0 + 1.0;
                
                // 使用fastPow计算高光
                half specular = fastPow(max(RdotV, 0.001), gloss);
                
                // 能量守恒归一化（调整后的公式，减少低smoothness时的衰减）
                // 使用 (gloss + 8) / 16 作为归一化因子，提供更平缓的过渡
                half normalization = (gloss + 8.0) / 16.0;
                specular *= normalization;
                
                // 高光受菲涅尔影响（边缘更亮）
                // 已弱化：原 lerp(0.5, 0.8) 在低菲涅尔（高透明）区域会把高光压到 0.5 倍，
                // 叠加外部的菲涅尔系数后高光几乎消失，现改为接近恒定的区间
                half fresnelBoost = lerp(0.7, 0.9, fresnel);
                
                // 玻璃材质的高光
                return lightColor * specular * shadowAttenuation * fresnelBoost;
            }

            Varyings vert(Attributes input)
            {
                Varyings output;

                #ifdef _USEVERTEXDISPLACEMENT
                // 顶点风动位移（沿 _WindDirection.xyz 方向风动，支持可选噪声贴图 + 程序化回退）
                // 公式: windU = vertexX · _Small_Wave + time · _Small_WindSpeed
                // 全部使用 float 精度，避免 half 哈希函数在部分 GPU 上产生 NaN/Inf
                float3 windDisplacedPos = input.positionOS.xyz;
                float3 windDir   = normalize(_WindDirection.xyz);
                float  windU     = dot(windDisplacedPos.xyz, windDir) * _Small_Wave
                                 + _Time.y * _Small_WindSpeed;
                float  windNoise = SAMPLE_TEXTURE2D_LOD(_Tree_NoiseTexture1, sampler_Tree_NoiseTexture1,
                                                        float2(windU, windU), 0).r;
                // 无分支程序化回退：贴图默认白色（R≈1）时启用
                float useHash   = step(0.999, windNoise);
                float p         = frac(windU * 0.1031);
                p               = p * p + 33.33;
                p               = p * p + p;
                float hashNoise = frac(p);
                windNoise       = lerp(windNoise, hashNoise, useHash);
                windDisplacedPos.xyz += windDir * _Big_WindAmount * windNoise;
                VertexPositionInputs vertexInput = GetVertexPositionInputs(windDisplacedPos);
                #else
                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
                #endif

                VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);

                output.positionCS = vertexInput.positionCS;
                output.positionWS = vertexInput.positionWS;
                output.uv = input.uv;
                output.normalWS = normalInput.normalWS;
                output.viewDirWS = GetCameraPositionWS() - vertexInput.positionWS;
                output.fogFactor = ComputeFogFactor(vertexInput.positionCS.z);

                #ifdef _USENORMALMAP
                output.tangentWS = float4(normalInput.tangentWS, input.tangentOS.w);
                #endif

                return output;
            }
            // ● 饱和度调整函数
            half3 AdjustSaturation(half3 color, half saturation) {
                // 计算亮度（使用标准亮度权重）
                half luminance = dot(color, half3(0.299, 0.587, 0.114));
                // 线性插值在原始颜色和灰度之间
                return lerp(half3(luminance, luminance, luminance), color, saturation);
            }
            half4 frag(Varyings input) : SV_Target
            {
                // 归一化向量
                float3 normalWS = normalize(input.normalWS);
                float3 viewDirWS = normalize(input.viewDirWS);
                
                // 法线贴图扰动
                #ifdef _USENORMALMAP
                    // 法线贴图游走：Offset.xy 作为游走方向（Offset 为 0 时静止，不做动画）
                    //   单次偏移采样，图案沿 Offset 方向整体平移，即正常的"游走"
                    //   注意：不可用"同一贴图 +d / -d 双向采样相加"来实现原地起伏——
                    //         两者相加得到的是驻波，振幅为 cos(k·d)，会随时间周期性归零并反相，
                    //         表现为整片波纹同时胀缩 / 翻转（看起来像来回蠕动），而非真正的流动。
                    float2 scrollDir = _BumpMap_ST.zw;
                    float2 bumpUV = input.uv * _BumpMap_ST.xy;
                    if (abs(scrollDir.x) > 0.0001 || abs(scrollDir.y) > 0.0001)
                        bumpUV += scrollDir * _Time.y;
                    half4 normalSample = SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, bumpUV);
                    half3 normalTS = UnpackNormal(normalSample);
                    normalTS.xy *= _BumpScale;
                    normalTS = normalize(normalTS);
                    
                    float3 tangentWS = normalize(input.tangentWS.xyz);
                    float3 bitangentWS = cross(normalWS, tangentWS) * input.tangentWS.w;
                    float3x3 TBN = float3x3(tangentWS, bitangentWS, normalWS);
                    normalWS = normalize(mul(normalTS, TBN));
                #endif
                
                // 计算菲涅尔效果
                float fresnel = CalculateFresnel(normalWS, viewDirWS);
                
                // 混合玻璃颜色和反射
                half3 glassColor = _BaseColor.rgb;
                half3 finalColor = glassColor;
                
                #ifdef _USEREFLECTION
                    // 计算反射向量
                    float3 reflectionVector = reflect(-viewDirWS, normalWS);
                    
                    // 采样球形反射贴图
                    float3 reflectionColor = SampleSphericalReflection(reflectionVector, lerp(_ReflectionBlur,0,_Smoothness));
                    reflectionColor *= _ReflectionScale;
                    
                    // 混合反射：菲涅尔越大（视线越掠射/边缘）反射越强，正对时保留玻璃本色
                    // 三个菲涅尔参数由此直接控制反射强度分布
                    finalColor = lerp(glassColor, reflectionColor * glassColor, saturate(fresnel));
                #endif
                
                // ============================================
                // Fresnel Ramp 渐变叠加
                // ============================================
                #ifdef _USEFRESNELRAMP
                    // 采样Fresnel Ramp纹理（使用固定的Fresnel计算）
                    float3 fresnelRampColor = SampleFresnelRamp(normalWS, viewDirWS, _FresnelRampRow);
                    
                    // 将Ramp颜色叠加到最终颜色上
                    // 使用加法混合，让Ramp颜色增强玻璃效果
                    finalColor += fresnelRampColor;
                #endif
                
                // 获取主光源
                Light mainLight = GetMainLight();
                half3 lightColor = mainLight.color * mainLight.distanceAttenuation;
                // 获取阴影（玻璃也应该受阴影影响）
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                half shadowAttenuation = mainLight.shadowAttenuation;
                
                // 计算高光（传入fresnel，让边缘高光更亮）
                // 减弱菲涅尔影响：原 (fresnel + 0.1) 在正对视角（fresnel≈0）时只保留 10%，
                // 而正对视角恰是玻璃最透明处，高光因此被压到几乎看不见。
                // 改为 lerp(0.65, 1.0, fresnel)：透明区保留 65% 亮度，仅边缘略微增强。
                half3 specular = FastSpecular(normalWS, mainLight.direction, viewDirWS, lightColor, shadowAttenuation, fresnel) * AdjustSaturation(glassColor,0.5) * lerp(0.65, 1.0, fresnel) * _SpecularStrength;
                
                // 确保高光可见（调试用）
                // return half4(specular * 10.0, 1.0); // 取消注释此行可以只看高光
                
                // ============================================
                // 玻璃底色 与 高光 分离处理
                // 原因：预乘 Alpha 时若把高光和底色一起乘 alpha，玻璃越透明
                //       高光就越暗（高光被"过渡"成透明），高光形状完全丢失。
                // 现在：底色仍按 alpha 衰减（背景正常透出），
                //       高光独立保留亮度，不再被玻璃本体不透明度压暗。
                // ============================================
                half3 glassCol = finalColor * lightColor;   // 玻璃底色（玻璃色 / 反射 / Ramp）
                half3 specCol  = specular;                   // 高光
                
                // 简单的环境光
                // half3 ambient = half3(0.05, 0.05, 0.05);
                // glassCol += ambient;
                
                // 应用雾效
                //   底色：与 URP 标准一致（混向雾色）
                //   高光：只做亮度衰减，不混向雾色（高光是叠加项，混雾色会被额外提亮）
                glassCol = MixFog(glassCol, input.fogFactor);
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                    specCol *= ComputeFogIntensity(input.fogFactor);
                #endif
                
                // 计算高光亮度（用于提升该处不透明度）
                half specularLuminance = dot(specular, half3(0.299, 0.587, 0.114));
                
                // 透明度计算：
                // 1. 基础透明度受菲涅尔影响（边缘更不透明）
                // 2. 高光处额外提升不透明度，让高光盖住背景、像"打在玻璃上"
                half baseAlpha = lerp(_BaseColor.a, 1, fresnel);
                // alphaFromBase：玻璃本体 + 高光贡献的不透明度（不含全局透明度）
                half alphaFromBase = saturate(baseAlpha + specularLuminance);
                half finalAlpha = alphaFromBase * _Transparency;
                
                // 高光不随玻璃本体的不透明度衰减：
                //   透明区（alpha 低）高光仍保留完整亮度，不再被"过渡"成透明
                //   仅受 _Transparency 整体开关控制（_Transparency=0 时高光完全关闭）
                half specWeight = _Transparency;
                
                // 预乘Alpha：
                //   底色乘 alpha（背景正常透出）
                //   高光单独加权后叠加（透明区域仍保留较高亮度）
                finalColor = glassCol * finalAlpha + specCol * specWeight;
                
                return half4(finalColor, finalAlpha);
            }
            ENDHLSL
        }
    }
    
    CustomEditor "Glass_carWindowGUI"
    // FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
