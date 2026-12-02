// The glow around the globe: the back faces of a sphere a little larger than the globe, added on top, brightest where
// the line of sight grazes the globe's edge and fading out to the sphere's own edge. It is the web client's glow
// (WebClient/wwwroot/js/globe.js): the same falloff of the view-space normal, and the same colour on the screen, which
// the web client writes to its sRGB canvas without converting it.
Shader "Megaton/Atmosphere"
{
    Properties
    {
        _BaseColor ("Glow colour on the screen", Color) = (0.0137, 0.212, 1, 1)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }

        Pass
        {
            Blend One One
            ZWrite Off
            Cull Front

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS   = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // On a back face the view-space normal points away from the camera, down -z, as in three.js: z is -1 at
                // the middle of the disc behind the globe and 0 at this sphere's edge.
                float3 normalVS  = normalize(TransformWorldToViewDir(input.normalWS));
                float  intensity = saturate(pow(saturate(0.72 - normalVS.z), 3));
                // Unity hands the shader the colour converted to linear. The glow is the colour as the screen shows it,
                // times the intensity squared, converted back to linear for the sRGB target. Squared because the web
                // client's shader also writes the intensity as its alpha, and its additive blend multiplies by it.
                float3 shown = LinearToSRGB(_BaseColor.rgb) * intensity * intensity;
                return half4(SRGBToLinear(shown), 1);
            }
            ENDHLSL
        }
    }
}
