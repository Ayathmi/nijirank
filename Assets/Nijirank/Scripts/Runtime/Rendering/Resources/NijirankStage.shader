Shader "Nijirank/Stage"
{
    Properties
    {
        _MainTex ("Atlas", 2D) = "white" {}
        _Tint ("Tint", Color) = (1,1,1,1)
        _Premul ("Premultiplied sRGB", Float) = 1
        _Threshold ("Mask threshold", Float) = 0.5
        _Masking ("Writing mask", Float) = 0
        _Src ("Source", Int) = 1
        _Dst ("Destination", Int) = 10
        _Test ("Stencil comparison", Int) = 8
        _Ref ("Stencil reference", Int) = 1
        _Op ("Stencil operation", Int) = 0
        _Channels ("Color write", Int) = 15
    }
    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            Blend [_Src] [_Dst], One OneMinusSrcAlpha
            ColorMask [_Channels]
            Stencil { Ref [_Ref] Comp [_Test] Pass [_Op] }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _NijiPose;
            float _NijiLight, _Premul, _Masking, _Threshold;
            half4 _Tint;
            struct Out {float4 pos : SV_POSITION; float2 uv : TEXCOORD0;};
            Out vert(appdata_base input)
            {
                Out o;
                o.pos = float4(input.vertex.xy * _NijiPose.xy + _NijiPose.zw, 0, 1);
                #if UNITY_UV_STARTS_AT_TOP
                o.pos.y *= -1;
                #endif
                o.uv = input.texcoord.xy;
                return o;
            }
            half4 frag(Out i) : SV_Target
            {
                half4 pixel = tex2D(_MainTex,i.uv);
                if (_Masking > 0.5 && pixel.a <= _Threshold) discard;
                half3 rgb = pixel.rgb;
                if (_Premul > .5)
                {
                    rgb = saturate(rgb / max(.001, pixel.a));
                    #ifndef UNITY_COLORSPACE_GAMMA
                    rgb = GammaToLinearSpace(rgb);
                    #endif
                }
                half a = pixel.a * _Tint.a;
                return half4(rgb * _Tint.rgb * _NijiLight * a, a);
            }
            ENDCG
        }
    }
}
