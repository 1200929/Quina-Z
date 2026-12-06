// Mostra uma imagem (o ícone da arma) com um contorno à volta da silhueta. Só para URP.
// Não usa a técnica "vertex extrusion" do artigo: essa serve para malhas 3D. Numa imagem plana
// extrudir os vértices só alargaria o retângulo, por isso aqui o contorno vem do canal alfa da própria imagem.
Shader "Custom/WallBuyOutline"
{
    Properties
    {
        _MainTex ("Weapon Image", 2D) = "white" {}
        _UVRect ("UV Rect (xy = offset, zw = size)", Vector) = (0, 0, 1, 1)
        _Color ("Image Tint", Color) = (1, 1, 1, 1)
        _OutlineColor ("Outline Color", Color) = (0.25, 0.75, 1, 1)
        _OutlineUV ("Outline Width (local UV)", Vector) = (0.03, 0.03, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "WallBuyOutline"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _UVRect;
                half4 _Color;
                half4 _OutlineColor;
                float4 _OutlineUV;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;   // 0..1 = a imagem; fora disso = margem para o contorno
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 SampleImage(float2 uv)
            {
                float inside = step(0.0, uv.x) * step(uv.x, 1.0) * step(0.0, uv.y) * step(uv.y, 1.0);
                float2 tuv = _UVRect.xy + saturate(uv) * _UVRect.zw;
                half4 c = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, tuv, 0);
                c.a *= inside;
                return c;
            }

            static const float2 Dirs[8] =
            {
                float2(1, 0), float2(0.7071, 0.7071), float2(0, 1), float2(-0.7071, 0.7071),
                float2(-1, 0), float2(-0.7071, -0.7071), float2(0, -1), float2(0.7071, -0.7071)
            };

            half4 frag(Varyings IN) : SV_Target
            {
                half4 img = SampleImage(IN.uv) * _Color;
                half imgA = img.a;

                // Contorno: o maior alfa dos vizinhos, em dois anéis (evita buracos)
                half o = 0;
                [unroll]
                for (int i = 0; i < 8; i++)
                {
                    float2 d = Dirs[i] * _OutlineUV.xy;
                    o = max(o, SampleImage(IN.uv + d).a);
                    o = max(o, SampleImage(IN.uv + d * 0.5).a);
                }
                half outlineA = o * _OutlineColor.a;

                // Imagem por cima do contorno
                half finalA = imgA + outlineA * (1.0 - imgA);
                half3 rgb = (img.rgb * imgA + _OutlineColor.rgb * outlineA * (1.0 - imgA)) / max(finalA, 0.0001);
                return half4(rgb, finalA);
            }
            ENDHLSL
        }
    }
}
