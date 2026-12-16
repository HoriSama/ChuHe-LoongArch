Shader "ChuHe/Printed Surface"
{
 Properties {
     _MainTex ("Print", 2D) = "white" {}
     _Gain ("Exposure", Float) = 1
 }
 SubShader {
    Tags { "RenderType"="Opaque" "Queue"="Geometry" }
    Pass {
        Cull Off
        ZWrite On
        Blend SrcAlpha OneMinusSrcAlpha
        CGPROGRAM
        #pragma vertex vert
        #pragma fragment frag
        #include "UnityCG.cginc"
        struct Input { float4 p:POSITION; float2 uv:TEXCOORD0; fixed4 col:COLOR; };
        struct Pixel { float4 p:SV_POSITION; float2 uv:TEXCOORD0; fixed4 col:COLOR; };
        sampler2D _MainTex;
        float _Gain;
        Pixel vert(Input v) {
            Pixel o; o.p=UnityObjectToClipPos(v.p);o.uv=v.uv;o.col=v.col;return o;
        }
        fixed4 frag(Pixel i) : SV_Target {
            fixed4 c=tex2D(_MainTex,i.uv)*i.col;
            c.rgb*=_Gain;
            return c;
        }
        ENDCG
    }
 }
}
