Shader "Nijirank/Alpha Output"
{
    Properties
    {
        [PerRendererData] _MainTex ("Stage", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "Queue"="Overlay" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Pass
        {
            // Overwrite the camera clear, including alpha. UI/Default blends against an opaque backbuffer.
            Cull Off ZWrite Off ZTest Always
            Blend Off
            ColorMask RGBA
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            struct Out { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            Out vert(appdata_base input)
            {
                Out o;
                o.pos = UnityObjectToClipPos(input.vertex);
                o.uv = input.texcoord.xy;
                return o;
            }
            half4 frag(Out i) : SV_Target
            {
                // Stage composition uses premultiplied linear light. OBS consumes straight alpha.
                float4 c = tex2D(_MainTex, i.uv);
                return c.a < (0.5 / 255.0) ? 0 : half4(saturate(c.rgb / c.a), c.a);
            }
            ENDCG
        }
    }
}
