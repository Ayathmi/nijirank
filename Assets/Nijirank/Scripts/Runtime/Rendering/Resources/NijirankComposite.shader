Shader "Nijirank/Composite"
{
    Properties { _MainTex ("Image", 2D) = "white" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        float4 _NijiBackdrop, _NijiCover;
        float _NijiOpacity;
        half4 backdrop(v2f_img i) : SV_Target
        {
            float2 uv = (i.uv - 0.5) * _NijiCover.xy + 0.5;
            half4 p = tex2D(_MainTex, uv);
            return half4(lerp(_NijiBackdrop.rgb, p.rgb, p.a) * _NijiBackdrop.a, _NijiBackdrop.a);
        }
        half4 layer(v2f_img i) : SV_Target
        {
            return tex2D(_MainTex, i.uv) * _NijiOpacity;
        }
        ENDCG
        Pass
        {
            Blend Off
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment backdrop
            ENDCG
        }
        Pass
        {
            Blend One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment layer
            ENDCG
        }
    }
}
