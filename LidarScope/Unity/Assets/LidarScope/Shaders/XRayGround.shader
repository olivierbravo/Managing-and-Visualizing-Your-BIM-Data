// Mode rayons X : relief local (R8, 128 = neutre) → couleur et transparence.
// Fonctionne en Built-in et en URP (passe « SRPDefaultUnlit »).
Shader "LidarScope/XRayGround"
{
    Properties
    {
        _ReliefTex ("Relief local (R8)", 2D) = "gray" {}
        _Opacity ("Opacité", Range(0,1)) = 0.85
        _Radius ("Rayon (m)", Float) = 200
        _Gain ("Gain", Float) = 1.6
        _HollowColor ("Creux", Color) = (0.25, 0.55, 1.0, 1)
        _BumpColor ("Bosses", Color) = (1.0, 0.6, 0.15, 1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _ReliefTex; float4 _ReliefTex_TexelSize;
            float _Opacity, _Radius, _Gain;
            float4 _HollowColor, _BumpColor;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert (appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; return o; }

            fixed4 frag (v2f i) : SV_Target
            {
                float t = (tex2D(_ReliefTex, i.uv).r * 255.0 - 128.0) / 127.0 * _Gain; // -1 creux … +1 bosse
                // Ombrage « à la volée » à partir des voisins : souligne murets et talus
                float2 d = _ReliefTex_TexelSize.xy;
                float gx = tex2D(_ReliefTex, i.uv + float2(d.x, 0)).r - tex2D(_ReliefTex, i.uv - float2(d.x, 0)).r;
                float gy = tex2D(_ReliefTex, i.uv + float2(0, d.y)).r - tex2D(_ReliefTex, i.uv - float2(0, d.y)).r;
                float shade = saturate(0.75 + (-gx + gy) * 6.0);
                float3 col = lerp(float3(0.9, 0.9, 0.9), t < 0 ? _HollowColor.rgb : _BumpColor.rgb, saturate(abs(t)));
                float dist = length(i.uv - 0.5) * 2.0;           // 0 au centre, 1 au bord
                float fade = saturate((1.0 - dist) * 4.0);       // fondu sur les 25 % extérieurs
                float a = saturate(0.15 + abs(t) * 1.2) * fade * _Opacity;
                return fixed4(col * shade, a);
            }
            ENDCG
        }
    }
}
