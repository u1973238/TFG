Shader "TFG/Aigua"
{
    // El mar: ones suaus que es mouen al vertex shader i cares planes, com la resta del món low poly.
    // El color va del blau de l'aigua al turquesa de les crestes, amb el reflex del sol, el color del cel
    // quan es mira de biaix i la boira de l'escena
    Properties
    {
        _DeepColor ("Color de l'aigua", Color) = (0.07, 0.34, 0.56, 1)
        _CrestColor ("Color de les crestes", Color) = (0.28, 0.70, 0.78, 1)
        _SkyColor ("Reflex del cel", Color) = (0.72, 0.84, 0.95, 1)
        _WaveHeight ("Alçada de les ones (m)", Range(0, 2)) = 0.4
        _WaveLength ("Llargada de les ones (m)", Range(2, 60)) = 22
        _WaveSpeed ("Velocitat de les ones", Range(0, 5)) = 1.1
        _Specular ("Brillantor del sol", Range(0, 2)) = 0.7
        _Shininess ("Mida del reflex (més alt, més petit)", Range(4, 256)) = 48
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _DeepColor;
            half4 _CrestColor;
            half4 _SkyColor;
            float _WaveHeight;
            float _WaveLength;
            float _WaveSpeed;
            float _Specular;
            float _Shininess;
        CBUFFER_END

        // Tres ones en direccions i mides diferents, perquè el mar no es repeteixi: d'entre -1 i 1
        float Waves(float2 xz)
        {
            float k = 6.2831853 / _WaveLength;
            float t = _Time.y * _WaveSpeed;
            return sin(dot(xz, float2(0.94, 0.33)) * k + t) * 0.5
                 + sin(dot(xz, float2(-0.51, 0.86)) * k * 1.37 + t * 1.21) * 0.3
                 + sin(dot(xz, float2(0.24, -0.97)) * k * 2.11 + t * 1.73) * 0.2;
        }

        // Puja o baixa cada vèrtex; «crest» val 1 a dalt de tot d'una ona i 0 a baix
        float3 Displace(float3 positionWS, out float crest)
        {
            float h = Waves(positionWS.xz);
            crest = h * 0.5 + 0.5;
            positionWS.y += h * _WaveHeight;
            return positionWS;
        }

        // La normal de cada cara (plana): surt de com canvia la posició d'un píxel al del costat
        float3 FlatNormal(float3 positionWS)
        {
            float3 normal = normalize(cross(ddy(positionWS), ddx(positionWS)));
            return normal.y < 0.0 ? -normal : normal;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float crest : TEXCOORD1;
                float fogFactor : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                float crest;
                float3 positionWS = Displace(TransformObjectToWorld(input.positionOS.xyz), crest);
                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.crest = crest;
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 normalWS = FlatNormal(input.positionWS);
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half shadow = mainLight.shadowAttenuation;
                float3 viewDirection = normalize(GetCameraPositionWS() - input.positionWS);

                // Color de l'aigua (més clar a les crestes), il·luminat suaument perquè no quedi mai negre
                half3 water = lerp(_DeepColor.rgb, _CrestColor.rgb, saturate(input.crest * input.crest));
                half direct = saturate(dot(normalWS, mainLight.direction)) * shadow;
                half3 color = water * (0.5 + 0.5 * direct) * mainLight.color + water * SampleSH(normalWS) * 0.35;

                // De biaix, l'aigua reflecteix el cel; de cara al sol, fa un reflex brillant
                half fresnel = pow(1.0 - saturate(dot(normalWS, viewDirection)), 4.0);
                color = lerp(color, _SkyColor.rgb, fresnel * 0.6);
                half3 halfway = normalize(mainLight.direction + viewDirection);
                color += mainLight.color * pow(saturate(dot(normalWS, halfway)), _Shininess) * _Specular * shadow;

                color = MixFog(color, input.fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }

        // Profunditat (per als efectes que la fan servir)
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex VertDepth
            #pragma fragment FragDepth
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings VertDepth(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                float crest;
                output.positionCS = TransformWorldToHClip(Displace(TransformObjectToWorld(input.positionOS.xyz), crest));
                return output;
            }

            half FragDepth(Varyings input) : SV_Target
            {
                return input.positionCS.z;
            }
            ENDHLSL
        }

        // Profunditat i normals (les fa servir l'oclusió ambiental, SSAO)
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex VertNormals
            #pragma fragment FragNormals
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            Varyings VertNormals(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                float crest;
                output.positionWS = Displace(TransformObjectToWorld(input.positionOS.xyz), crest);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                return output;
            }

            half4 FragNormals(Varyings input) : SV_Target
            {
                return half4(FlatNormal(input.positionWS), 0.0);
            }
            ENDHLSL
        }
    }
}
